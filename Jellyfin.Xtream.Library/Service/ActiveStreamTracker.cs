// Copyright (C) 2024  Roland Breitschaft

// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.

// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.LiveTv;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Session;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Xtream.Library.Service;

/// <summary>
/// Counts the streams playing through each provider and stops playback that would exceed the
/// provider's <see cref="ProviderConfig.MaxConnections"/> or the user's own
/// <see cref="PluginConfiguration.UserStreamLimits"/>.
/// <para>
/// The STRM files hold the provider's own URL, so playback never passes through the plugin and
/// the plugin cannot refuse the connection itself. It learns about playback from Jellyfin's
/// session events instead. When a start would exceed the limit it shows the configured message
/// on the client and stops that playback. The client has already begun to play for a moment by
/// then, and a client that never reports playback to Jellyfin is not counted.
/// </para>
/// </summary>
public sealed class ActiveStreamTracker : IHostedService, IDisposable
{
    private readonly ISessionManager _sessionManager;
    private readonly ILibraryManager _libraryManager;
    private readonly IEnumerable<ITunerHost> _tunerHosts;
    private readonly ILogger<ActiveStreamTracker> _logger;
    private static readonly TimeSpan MessageDelay = TimeSpan.FromSeconds(1.5);
    private bool _subscribed;

    /// <summary>
    /// Initializes a new instance of the <see cref="ActiveStreamTracker"/> class.
    /// </summary>
    /// <param name="sessionManager">Jellyfin's session manager.</param>
    /// <param name="libraryManager">Jellyfin's library manager, to look up what a session plays.</param>
    /// <param name="tunerHosts">The registered tuner hosts, to place live channels.</param>
    /// <param name="logger">The logger.</param>
    public ActiveStreamTracker(
        ISessionManager sessionManager,
        ILibraryManager libraryManager,
        IEnumerable<ITunerHost> tunerHosts,
        ILogger<ActiveStreamTracker> logger)
    {
        _sessionManager = sessionManager;
        _libraryManager = libraryManager;
        _tunerHosts = tunerHosts;
        _logger = logger;
    }

    /// <summary>Gets the streams currently playing.</summary>
    public StreamSlotRegistry Registry { get; } = new();

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_subscribed)
        {
            _sessionManager.PlaybackStart += OnPlaybackStart;
            _sessionManager.PlaybackStopped += OnPlaybackStopped;
            _sessionManager.SessionEnded += OnSessionEnded;
            _subscribed = true;
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        Unsubscribe();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose() => Unsubscribe();

    /// <summary>
    /// The provider a STRM URL points at, or -1. Matches the base URL and, for the Xtream
    /// routes, the account name, so two providers on one host stay apart. A Dispatcharr VOD
    /// proxy URL carries no account and matches on the Dispatcharr base URL alone.
    /// </summary>
    /// <param name="url">The URL read from a STRM file.</param>
    /// <param name="providers">The configured providers.</param>
    /// <returns>The provider's index, or -1 when none matches.</returns>
    internal static int ResolveProviderIndex(string url, IReadOnlyList<ProviderConfig> providers)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return -1;
        }

        url = url.Trim();
        for (int i = 0; i < providers.Count; i++)
        {
            var p = providers[i];
            string baseUrl = (p.BaseUrl ?? string.Empty).Trim().TrimEnd('/');
            if (baseUrl.Length > 0 && !string.IsNullOrEmpty(p.Username))
            {
                string prefixMovie = $"{baseUrl}/movie/{p.Username}/";
                string prefixSeries = $"{baseUrl}/series/{p.Username}/";
                if (url.StartsWith(prefixMovie, StringComparison.OrdinalIgnoreCase)
                    || url.StartsWith(prefixSeries, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            string dispatcharr = p.EffectiveDispatcharrBaseUrl;
            if (p.EnableDispatcharrMode
                && dispatcharr.Length > 0
                && url.StartsWith(dispatcharr + "/proxy/vod/", StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private void Unsubscribe()
    {
        if (_subscribed)
        {
            _sessionManager.PlaybackStart -= OnPlaybackStart;
            _sessionManager.PlaybackStopped -= OnPlaybackStopped;
            _sessionManager.SessionEnded -= OnSessionEnded;
            _subscribed = false;
        }
    }

    private void OnSessionEnded(object? sender, SessionEventArgs e)
    {
        if (e.SessionInfo?.Id is { } id)
        {
            Registry.Release(id);
        }
    }

    private void OnPlaybackStopped(object? sender, PlaybackStopEventArgs e)
    {
        string? key = KeyOf(e);
        if (key is not null)
        {
            string? itemId = e.Item?.Id.ToString("N", CultureInfo.InvariantCulture);
            var held = Registry.Snapshot().FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.Ordinal)
                && (itemId is null || string.Equals(s.ItemId, itemId, StringComparison.Ordinal)));
            if (Registry.Release(key, itemId) && held is not null)
            {
                PublishStream(WebhookEvents.StreamStopped, held);
            }
        }
    }

    private void PublishStream(string eventName, ActivePlayback stream, bool userLimit = false)
    {
        try
        {
            var providers = Plugin.Instance.Configuration.Providers;
            if (stream.ProviderIndex < 0 || stream.ProviderIndex >= providers.Count)
            {
                return;
            }

            var provider = providers[stream.ProviderIndex];
            int active = Registry.Count(stream.ProviderIndex);

            // A user's own limit says nothing about how full the provider is.
            if (eventName == WebhookEvents.StreamLimitReached && !userLimit)
            {
                active = Math.Max(active, provider.MaxConnections);
            }

            WebhookService.Publish(eventName, WebhookService.StreamData(stream, provider, active));
        }
        catch (Exception ex)
        {
            // A webhook problem never reaches playback.
            _logger.LogDebug(ex, "Could not publish the {Event} webhook", eventName);
        }
    }

    private void OnPlaybackStart(object? sender, PlaybackProgressEventArgs e)
    {
        try
        {
            HandlePlaybackStart(e);
        }
        catch (Exception ex)
        {
            // Never let a counting problem reach the playback path.
            _logger.LogWarning(ex, "Could not check the stream limit for {Item}", e.Item?.Name);
        }
    }

    private void HandlePlaybackStart(PlaybackProgressEventArgs e)
    {
        string? key = KeyOf(e);
        var item = e.Item;
        if (key is null || item is null)
        {
            return;
        }

        PluginConfiguration config;
        try
        {
            config = Plugin.Instance.Configuration;
        }
        catch (Exception)
        {
            return;
        }

        int providerIndex = ResolveProvider(item, config.Providers);
        if (providerIndex < 0 || providerIndex >= config.Providers.Count)
        {
            // Not ours. A slot this session held for an earlier item of ours is free now.
            Registry.Release(key);
            return;
        }

        var provider = config.Providers[providerIndex];
        var userId = e.Session?.UserId ?? Guid.Empty;
        if (userId == Guid.Empty && e.Users?.FirstOrDefault() is { } firstUser)
        {
            userId = firstUser.Id;
        }

        int userLimit = config.GetUserStreamLimit(userId);

        // Read before Refresh, which already lists what the session plays now: a start that was
        // reported before is a repeat, one that was not is a new stream.
        string newItemId = item.Id.ToString("N", CultureInfo.InvariantCulture);
        bool alreadyCounted = Registry.Snapshot().Any(s => string.Equals(s.Key, key, StringComparison.Ordinal)
            && string.Equals(s.ItemId, newItemId, StringComparison.Ordinal));

        // Count what is really playing, so a stream whose start was never seen is not missed.
        Refresh();
        var stream = new ActivePlayback(
            key,
            providerIndex,
            e.Session?.UserName ?? e.Users?.FirstOrDefault()?.Username ?? "?",
            e.DeviceName ?? e.Session?.DeviceName ?? string.Empty,
            e.ClientName ?? e.Session?.Client ?? string.Empty,
            item.Name ?? string.Empty,
            DateTime.UtcNow,
            item.Id.ToString("N", CultureInfo.InvariantCulture),
            userId);

        var result = Registry.TryAcquire(stream, provider.MaxConnections, userLimit);
        if (result == SlotResult.Acquired)
        {
            if (!alreadyCounted)
            {
                PublishStream(WebhookEvents.StreamStarted, stream);
            }

            return;
        }

        var refusal = DescribeRefusal(result, provider, config, userLimit);
        PublishStream(WebhookEvents.StreamLimitReached, stream, refusal.UserLimit);
        _logger.LogWarning(
            "{Reason}; stopping {User}'s playback of {Item}",
            refusal.Reason,
            stream.UserName,
            stream.ItemName);

        if (e.Session?.Id is { } sessionId)
        {
            _ = RefuseAsync(sessionId, refusal);
        }
    }

    /// <summary>
    /// Checks, before a client opens the stream, whether the provider behind an item is full or
    /// the user already plays as many streams as they may. A client only reports playback once
    /// the stream plays, and a provider that enforces the same limit never lets it start, so
    /// <see cref="OnPlaybackStart"/> would never run.
    /// </summary>
    /// <param name="item">The item the client wants to play.</param>
    /// <param name="sessionKey">The requesting session's id, whose own slot does not count.</param>
    /// <param name="userId">The requesting user's id; empty when unknown.</param>
    /// <returns>Why the playback is refused, or null when it may go ahead.</returns>
    internal StreamRefusal? FindRefusal(BaseItem item, string? sessionKey, Guid userId)
    {
        PluginConfiguration config;
        try
        {
            config = Plugin.Instance.Configuration;
        }
        catch (Exception)
        {
            return null;
        }

        int index = ResolveProvider(item, config.Providers);
        if (index < 0 || index >= config.Providers.Count)
        {
            return null;
        }

        var provider = config.Providers[index];
        int userLimit = config.GetUserStreamLimit(userId);
        if (provider.MaxConnections <= 0 && userLimit <= 0)
        {
            return null;
        }

        Refresh();
        var result = Registry.Check(index, userId, sessionKey, provider.MaxConnections, userLimit);
        return result == SlotResult.Acquired ? null : DescribeRefusal(result, provider, config, userLimit);
    }

    private static StreamRefusal DescribeRefusal(
        SlotResult result,
        ProviderConfig provider,
        PluginConfiguration config,
        int userLimit)
        => result == SlotResult.UserFull
            ? new StreamRefusal(
                provider.Name,
                config.EffectiveUserStreamLimitMessage,
                string.Create(CultureInfo.InvariantCulture, $"User is at their limit of {userLimit} streams"),
                provider,
                UserLimit: true)
            : new StreamRefusal(
                provider.Name,
                provider.EffectiveMaxConnectionsMessage,
                string.Create(CultureInfo.InvariantCulture, $"Provider {provider.Name} is at its limit of {provider.MaxConnections} streams"),
                provider,
                UserLimit: false);

    /// <summary>
    /// Rebuilds the list of playing streams from Jellyfin's sessions, which know what every
    /// client plays whether or not the plugin saw it start.
    /// </summary>
    internal void Refresh()
    {
        try
        {
            var config = Plugin.Instance.Configuration;
            var current = new List<ActivePlayback>();
            foreach (var session in _sessionManager.Sessions)
            {
                var playing = session.NowPlayingItem;
                if (playing is null)
                {
                    continue;
                }

                var item = _libraryManager.GetItemById(playing.Id);
                if (item is null)
                {
                    continue;
                }

                int index = ResolveProvider(item, config.Providers);
                if (index < 0 || index >= config.Providers.Count)
                {
                    continue;
                }

                current.Add(new ActivePlayback(
                    session.Id,
                    index,
                    session.UserName ?? "?",
                    session.DeviceName ?? string.Empty,
                    session.Client ?? string.Empty,
                    item.Name ?? string.Empty,
                    DateTime.UtcNow,
                    item.Id.ToString("N", CultureInfo.InvariantCulture),
                    session.UserId));
            }

            Registry.Reconcile(current);
        }
        catch (Exception ex)
        {
            // Keep the last known list rather than fail a playback request over a counting problem.
            _logger.LogWarning(ex, "Could not read the playing sessions");
        }
    }

    /// <summary>
    /// Shows the limit message on a client.
    /// </summary>
    /// <param name="sessionId">The client's session.</param>
    /// <param name="refusal">Why the playback was refused.</param>
    /// <returns>A task that completes when the message was sent or failed.</returns>
    internal Task NotifyAsync(string sessionId, StreamRefusal refusal)
        => SendMessageAsync(sessionId, refusal.Header, refusal.Message);

    /// <summary>
    /// Raises the webhook for a playback request that was refused because the provider is full
    /// or the user already plays as many streams as they may.
    /// </summary>
    /// <param name="item">What the user tried to play.</param>
    /// <param name="session">The user's session, when known.</param>
    /// <param name="refusal">Why the request was refused.</param>
    internal void PublishLimitReached(BaseItem item, SessionInfo? session, StreamRefusal refusal)
    {
        var config = Plugin.Instance.Configuration;
        int index = config.Providers.IndexOf(refusal.Provider);
        PublishStream(
            WebhookEvents.StreamLimitReached,
            new ActivePlayback(
                session?.Id ?? string.Empty,
                index,
                session?.UserName ?? "?",
                session?.DeviceName ?? string.Empty,
                session?.Client ?? string.Empty,
                item.Name ?? string.Empty,
                DateTime.UtcNow,
                item.Id.ToString("N", CultureInfo.InvariantCulture),
                session?.UserId ?? Guid.Empty),
            refusal.UserLimit);
    }

    private async Task SendMessageAsync(string sessionId, string providerName, string message)
    {
        try
        {
            // No TimeoutMs: Jellyfin Web shows a message that has one as a transient browser
            // notification (when permitted), and one without as a dialog the user must confirm.
            await _sessionManager.SendMessageCommand(
                sessionId,
                sessionId,
                new MessageCommand { Header = providerName, Text = message },
                CancellationToken.None).ConfigureAwait(false);
            _logger.LogInformation("Sent the stream limit message to session {Session}", sessionId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not show the stream limit message to session {Session}", sessionId);
        }
    }

    private int ResolveProvider(BaseItem item, IReadOnlyList<ProviderConfig> providers)
    {
        if (item is LiveTvChannel channel)
        {
            string? externalId = channel.ExternalId;
            if (!string.IsNullOrEmpty(externalId))
            {
                foreach (var host in _tunerHosts.OfType<XtreamTunerHost>())
                {
                    if (host.TryGetProviderIndex(externalId, out int index))
                    {
                        return index;
                    }
                }
            }

            return -1;
        }

        string? path = item.Path;
        if (string.IsNullOrEmpty(path) || !path.EndsWith(".strm", StringComparison.OrdinalIgnoreCase))
        {
            return -1;
        }

        try
        {
            using var reader = new StreamReader(path);
            return ResolveProviderIndex(reader.ReadLine() ?? string.Empty, providers);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Could not read STRM file {Path}", path);
            return -1;
        }
    }

    private async Task RefuseAsync(string sessionId, StreamRefusal refusal)
    {
        // Stop first, then show the message once the client has left the player. Sent before the
        // stop, the message is shown over a player that is torn down a moment later, and the
        // Android clients lose it with the player screen. Either command can fail on a client
        // that cannot be remote controlled; the limit is still counted correctly.
        try
        {
            await _sessionManager.SendPlaystateCommand(
                sessionId,
                sessionId,
                new PlaystateRequest { Command = PlaystateCommand.Stop },
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not stop playback of session {Session}", sessionId);
        }

        await Task.Delay(MessageDelay).ConfigureAwait(false);
        await SendMessageAsync(sessionId, refusal.Header, refusal.Message).ConfigureAwait(false);
    }

    private static string? KeyOf(PlaybackProgressEventArgs e)
        => e.Session?.Id ?? e.PlaySessionId ?? e.DeviceId;
}

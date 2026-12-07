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
using System.Linq;

namespace Jellyfin.Xtream.Library.Service;

/// <summary>
/// Keeps the streams playing per provider and hands out slots against a limit.
/// Thread safe; knows nothing about Jellyfin, so the counting rules can be tested alone.
/// </summary>
public sealed class StreamSlotRegistry
{
    private readonly object _lock = new();
    private readonly Dictionary<string, ActivePlayback> _streams = new(StringComparer.Ordinal);

    /// <summary>
    /// Registers a stream unless the provider is already at its limit.
    /// <para>
    /// A key that is already registered is replaced, never counted twice: a session that reports
    /// the start of playback again, or switches to the next episode, still holds one connection.
    /// The replaced entry is not counted against the limit for the same reason.
    /// </para>
    /// </summary>
    /// <param name="stream">The stream asking for a slot.</param>
    /// <param name="maxConnections">The provider's limit; 0 or less means no limit.</param>
    /// <returns>True when the stream was registered, false when the limit is reached.</returns>
    public bool TryAcquire(ActivePlayback stream, int maxConnections)
        => TryAcquire(stream, maxConnections, 0) == SlotResult.Acquired;

    /// <summary>
    /// Registers a stream unless its provider or its user is already at the limit.
    /// <para>
    /// The user's limit counts the user's streams through every provider, since it is about
    /// what the user may watch, not about what one provider account allows. A key that is
    /// already registered is replaced and not counted, as in <see cref="TryAcquire(ActivePlayback, int)"/>.
    /// </para>
    /// </summary>
    /// <param name="stream">The stream asking for a slot.</param>
    /// <param name="maxConnections">The provider's limit; 0 or less means no limit.</param>
    /// <param name="maxUserStreams">The user's limit; 0 or less, or an unknown user, means no limit.</param>
    /// <returns>Whether the stream was registered, and if not, which limit refused it.</returns>
    public SlotResult TryAcquire(ActivePlayback stream, int maxConnections, int maxUserStreams)
    {
        ArgumentNullException.ThrowIfNull(stream);

        lock (_lock)
        {
            var result = CheckLocked(stream.ProviderIndex, stream.UserId, stream.Key, maxConnections, maxUserStreams);
            if (result != SlotResult.Acquired)
            {
                // The same key may hold a slot from an earlier item; it is gone now.
                _streams.Remove(stream.Key);
                return result;
            }

            _streams[stream.Key] = stream;
            return SlotResult.Acquired;
        }
    }

    /// <summary>
    /// Tells whether a stream would get a slot, without registering it.
    /// </summary>
    /// <param name="providerIndex">The provider the stream would come from.</param>
    /// <param name="userId">The user who would watch it; empty when unknown.</param>
    /// <param name="key">The key the stream would have, whose own slot does not count; null for none.</param>
    /// <param name="maxConnections">The provider's limit; 0 or less means no limit.</param>
    /// <param name="maxUserStreams">The user's limit; 0 or less means no limit.</param>
    /// <returns><see cref="SlotResult.Acquired"/> when it would fit, otherwise the limit in the way.</returns>
    public SlotResult Check(int providerIndex, Guid userId, string? key, int maxConnections, int maxUserStreams)
    {
        lock (_lock)
        {
            return CheckLocked(providerIndex, userId, key, maxConnections, maxUserStreams);
        }
    }

    /// <summary>
    /// Counts the streams a user is playing, through any provider.
    /// </summary>
    /// <param name="userId">The user's id.</param>
    /// <returns>The number of registered streams.</returns>
    public int CountUser(Guid userId)
    {
        lock (_lock)
        {
            return userId == Guid.Empty ? 0 : _streams.Values.Count(s => s.UserId == userId);
        }
    }

    private SlotResult CheckLocked(int providerIndex, Guid userId, string? key, int maxConnections, int maxUserStreams)
    {
        var others = _streams.Values.Where(s => !string.Equals(s.Key, key, StringComparison.Ordinal)).ToList();

        // The user's own limit first: it is the one the user can do something about.
        if (maxUserStreams > 0
            && userId != Guid.Empty
            && others.Count(s => s.UserId == userId) >= maxUserStreams)
        {
            return SlotResult.UserFull;
        }

        if (maxConnections > 0
            && others.Count(s => s.ProviderIndex == providerIndex) >= maxConnections)
        {
            return SlotResult.ProviderFull;
        }

        return SlotResult.Acquired;
    }

    /// <summary>
    /// Frees the slot a key holds.
    /// </summary>
    /// <param name="key">The key given to <see cref="TryAcquire(ActivePlayback, int)"/>.</param>
    /// <param name="itemId">When given, the slot is only freed if it is held for this item. A
    /// client that reports the next episode before the stop of the previous one must not lose
    /// the slot it just got.</param>
    /// <returns>True when a slot was freed.</returns>
    public bool Release(string key, string? itemId = null)
    {
        lock (_lock)
        {
            if (itemId is not null
                && _streams.TryGetValue(key, out var held)
                && !string.Equals(held.ItemId, itemId, StringComparison.Ordinal))
            {
                return false;
            }

            return _streams.Remove(key);
        }
    }

    /// <summary>
    /// Replaces the registered streams with what is playing right now. The start and stop events
    /// Jellyfin raises are not enough on their own: a stream that began before the plugin loaded,
    /// or whose start was never reported, would not count, and one whose stop was lost would
    /// keep a slot for good. A stream that is registered again keeps the time it started.
    /// </summary>
    /// <param name="current">The streams playing, one per key.</param>
    public void Reconcile(IReadOnlyList<ActivePlayback> current)
    {
        ArgumentNullException.ThrowIfNull(current);

        lock (_lock)
        {
            var next = new Dictionary<string, ActivePlayback>(StringComparer.Ordinal);
            foreach (var stream in current)
            {
                next[stream.Key] = _streams.TryGetValue(stream.Key, out var old)
                    && old.ProviderIndex == stream.ProviderIndex
                    && string.Equals(old.ItemId, stream.ItemId, StringComparison.Ordinal)
                    ? stream with { StartedUtc = old.StartedUtc }
                    : stream;
            }

            _streams.Clear();
            foreach (var pair in next)
            {
                _streams[pair.Key] = pair.Value;
            }
        }
    }

    /// <summary>
    /// Counts the streams playing through a provider.
    /// </summary>
    /// <param name="providerIndex">The provider's index.</param>
    /// <returns>The number of registered streams.</returns>
    public int Count(int providerIndex)
    {
        lock (_lock)
        {
            return _streams.Values.Count(s => s.ProviderIndex == providerIndex);
        }
    }

    /// <summary>
    /// Copies the registered streams, oldest first.
    /// </summary>
    /// <returns>A snapshot that later changes do not touch.</returns>
    public IReadOnlyList<ActivePlayback> Snapshot()
    {
        lock (_lock)
        {
            return _streams.Values.OrderBy(s => s.StartedUtc).ToList();
        }
    }
}

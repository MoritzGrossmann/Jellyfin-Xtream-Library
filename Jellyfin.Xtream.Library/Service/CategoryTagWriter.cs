// Copyright (C) 2026  Roland Breitschaft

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
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Xtream.Library.Client;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Xtream.Library.Service;

/// <summary>
/// Adds the tags recorded on the Category Mapping tab to the movies and series in the Jellyfin
/// library. Tags are only ever added, so tags from other sources stay.
/// </summary>
public class CategoryTagWriter
{
    // The button and the post scan task must not edit the same items at once.
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private readonly IXtreamClient _client;
    private readonly SnapshotService _snapshotService;
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<CategoryTagWriter> _logger;

    private volatile CategoryTagProgress _progress = new(false, string.Empty, 0, 0, 0);

    /// <summary>
    /// Initializes a new instance of the <see cref="CategoryTagWriter"/> class.
    /// </summary>
    /// <param name="client">The Xtream API client.</param>
    /// <param name="snapshotService">Knows the folder each movie and series was synced to.</param>
    /// <param name="libraryManager">The Jellyfin library.</param>
    /// <param name="logger">The logger.</param>
    public CategoryTagWriter(
        IXtreamClient client,
        SnapshotService snapshotService,
        ILibraryManager libraryManager,
        ILogger<CategoryTagWriter> logger)
    {
        _client = client;
        _snapshotService = snapshotService;
        _libraryManager = libraryManager;
        _logger = logger;
    }

    /// <summary>
    /// Gets how far the current run has come.
    /// </summary>
    public CategoryTagProgress Progress => _progress;

    /// <summary>
    /// Writes the configured category tags into the library.
    /// </summary>
    /// <param name="providers">The configured providers, in configuration order.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>What was done.</returns>
    public async Task<CategoryTagResult> WriteAsync(IReadOnlyList<ProviderConfig> providers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(providers);

        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await WriteLockedAsync(providers, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _progress = new(false, string.Empty, 0, 0, 0);
            Gate.Release();
        }
    }

    private async Task<CategoryTagResult> WriteLockedAsync(IReadOnlyList<ProviderConfig> providers, CancellationToken cancellationToken)
    {
        var result = new CategoryTagResult();
        var movieTags = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var seriesTags = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        int categories = providers.Where(p => p.IsEnabled).Sum(p => p.CategoryMappings.Count(m => SplitTags(m.Tags).Length > 0));
        _progress = new(true, "Loading categories", 0, categories, 0);

        for (int index = 0; index < providers.Count; index++)
        {
            await CollectAsync(providers[index], index, movieTags, seriesTags, result, cancellationToken).ConfigureAwait(false);
        }

        // A movie item is its file, so its folder is the parent; a series item is the folder.
        await ApplyAsync(BaseItemKind.Movie, movieTags, item => Path.GetDirectoryName(item.Path), result, cancellationToken).ConfigureAwait(false);
        await ApplyAsync(BaseItemKind.Series, seriesTags, item => item.Path, result, cancellationToken).ConfigureAwait(false);

        _logger.LogInformation(
            "Category tags: {Updated} items updated, {Unchanged} already tagged, {Missing} folders not in the library, {Failed} categories failed",
            result.Updated,
            result.Unchanged,
            result.NotInLibrary,
            result.FailedCategories);
        return result;
    }

    /// <summary>
    /// Splits the comma separated tags of a mapping.
    /// </summary>
    /// <param name="tags">The text as typed.</param>
    /// <returns>The tags, trimmed and without empty ones.</returns>
    internal static string[] SplitTags(string? tags)
        => (tags ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static void Add(Dictionary<string, HashSet<string>> target, string folder, string[] tags)
    {
        if (!target.TryGetValue(folder, out var set))
        {
            set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            target[folder] = set;
        }

        set.UnionWith(tags);
    }

    // Fills folder path -> tags for one provider.
    private async Task CollectAsync(
        ProviderConfig provider,
        int providerIndex,
        Dictionary<string, HashSet<string>> movieTags,
        Dictionary<string, HashSet<string>> seriesTags,
        CategoryTagResult result,
        CancellationToken cancellationToken)
    {
        var mappings = provider.CategoryMappings.Where(m => SplitTags(m.Tags).Length > 0).ToList();
        if (!provider.IsEnabled || mappings.Count == 0)
        {
            return;
        }

        var snapshot = await _snapshotService.LoadLatestSnapshotAsync(
            SnapshotService.BuildProviderKey(providerIndex, provider.BaseUrl),
            cancellationToken).ConfigureAwait(false);
        if (snapshot is null)
        {
            result.ProvidersWithoutSnapshot++;
            return;
        }

        // Folders are matched by name below the library's Movies and Series directories, which
        // also covers the subfolders of the multiple folder mode.
        string movies = Path.Combine(provider.LibraryPath, "Movies");
        string series = Path.Combine(provider.LibraryPath, "Series");
        var connection = new ConnectionInfo(provider.BaseUrl, provider.Username, provider.Password ?? string.Empty);

        foreach (var mapping in mappings)
        {
            // Counted up front, so a category that fails still moves the bar.
            _progress = _progress with { Processed = _progress.Processed + 1 };
            var tags = SplitTags(mapping.Tags);
            bool isMovie = string.Equals(mapping.ContentType, CategoryMapping.MovieType, StringComparison.Ordinal);
            IEnumerable<string?> folders;
            try
            {
                if (isMovie)
                {
                    var streams = await _client.GetVodStreamsByCategoryAsync(connection, mapping.CategoryId, cancellationToken).ConfigureAwait(false);
                    folders = streams.Select(s => snapshot.Movies.TryGetValue(s.StreamId, out var m) ? m.FolderName : null);
                }
                else
                {
                    var list = await _client.GetSeriesByCategoryAsync(connection, mapping.CategoryId, cancellationToken).ConfigureAwait(false);
                    folders = list.Select(s => snapshot.Series.TryGetValue(s.SeriesId, out var entry) ? entry.FolderName : null);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Category tags: could not list category {CategoryId}", mapping.CategoryId);
                result.FailedCategories++;
                continue;
            }

            foreach (var folder in folders)
            {
                var name = Path.GetFileName(folder);
                if (!string.IsNullOrEmpty(name))
                {
                    Add(isMovie ? movieTags : seriesTags, Path.Combine(isMovie ? movies : series, name), tags);
                }
            }
        }
    }

    private async Task ApplyAsync(
        BaseItemKind kind,
        Dictionary<string, HashSet<string>> wanted,
        Func<BaseItem, string?> folderOf,
        CategoryTagResult result,
        CancellationToken cancellationToken)
    {
        if (wanted.Count == 0)
        {
            return;
        }

        // Keyed by (library root, folder name), so a subfolder between the two does not matter.
        var byKey = new Dictionary<string, (string Folder, HashSet<string> Tags)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (folder, tags) in wanted)
        {
            byKey[Normalize(folder)] = (folder, tags);
        }

        var roots = wanted.Keys.Select(k => Normalize(Path.GetDirectoryName(k)!)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string label = kind == BaseItemKind.Movie ? "movies" : "series";
        _progress = new(true, "Reading " + label + " from the library", 0, 0, result.Updated);
        var items = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [kind],
            Recursive = true,
            IsVirtualItem = false,
        });

        int processed = 0;
        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _progress = new(true, "Tagging " + label, ++processed, items.Count, result.Updated);
            var folder = string.IsNullOrEmpty(item.Path) ? null : folderOf(item);
            if (string.IsNullOrEmpty(folder))
            {
                continue;
            }

            var path = Normalize(folder);
            var name = path[(path.LastIndexOf('/') + 1)..];
            foreach (var root in roots)
            {
                var key = root + "/" + name;
                if (!path.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase) || !byKey.TryGetValue(key, out var match))
                {
                    continue;
                }

                found.Add(key);
                var existing = item.Tags ?? [];
                var merged = existing.Concat(match.Tags.Except(existing, StringComparer.OrdinalIgnoreCase)).ToArray();
                if (merged.Length == existing.Length)
                {
                    result.Unchanged++;
                }
                else
                {
                    item.Tags = merged;
                    await _libraryManager.UpdateItemAsync(item, item.GetParent(), ItemUpdateType.MetadataEdit, cancellationToken).ConfigureAwait(false);
                    result.Updated++;
                    _logger.LogInformation(
                        "Category tags: added {Tags} to {Kind} {Name}",
                        string.Join(", ", merged.Skip(existing.Length)),
                        kind,
                        item.Name);
                }
            }
        }

        result.NotInLibrary += byKey.Count - found.Count;

        static string Normalize(string path) => path.Replace('\\', '/').TrimEnd('/');
    }
}

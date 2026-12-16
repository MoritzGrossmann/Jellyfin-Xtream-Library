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
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Xtream.Library.Service;

/// <summary>
/// Writes the category tags after every library scan, which is when Jellyfin has items for newly
/// synced movies and series. Jellyfin finds this class in the plugin assembly by itself.
/// </summary>
public class CategoryTagPostScanTask : ILibraryPostScanTask
{
    private readonly CategoryTagWriter _writer;
    private readonly ILogger<CategoryTagPostScanTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="CategoryTagPostScanTask"/> class.
    /// </summary>
    /// <param name="writer">The tag writer.</param>
    /// <param name="logger">The logger.</param>
    public CategoryTagPostScanTask(CategoryTagWriter writer, ILogger<CategoryTagPostScanTask> logger)
    {
        _writer = writer;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task Run(IProgress<double> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);

        var plugin = Plugin.Instance;
        if (plugin is not null)
        {
            try
            {
                await _writer.WriteAsync(plugin.Configuration.Providers, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The scan itself succeeded; the next one tries again.
                _logger.LogError(ex, "Category tags: writing after the library scan failed");
            }
        }

        progress.Report(100);
    }
}

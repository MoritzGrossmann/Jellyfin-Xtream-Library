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

using System.Net.Mime;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Xtream.Library.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Xtream.Library.Api;

/// <summary>
/// Writes the tags of the Category Mapping tab into the library on request.
/// </summary>
[ApiController]
[Route("XtreamLibrary/CategoryTags")]
[Authorize(Policy = "RequiresElevation")]
[Produces(MediaTypeNames.Application.Json)]
public class CategoryTagController : ControllerBase
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private readonly CategoryTagWriter _writer;
    private readonly StrmSyncService _syncService;

    /// <summary>
    /// Initializes a new instance of the <see cref="CategoryTagController"/> class.
    /// </summary>
    /// <param name="writer">The tag writer.</param>
    /// <param name="syncService">Tells whether a sync is running.</param>
    public CategoryTagController(CategoryTagWriter writer, StrmSyncService syncService)
    {
        _writer = writer;
        _syncService = syncService;
    }

    /// <summary>
    /// Tells how far writing the tags has come.
    /// </summary>
    /// <returns>The progress.</returns>
    [HttpGet("Progress")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<CategoryTagProgress> GetProgress() => _writer.Progress;

    /// <summary>
    /// Adds the saved category tags to the movies and series of those categories.
    /// </summary>
    /// <returns>What was done.</returns>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CategoryTagResult>> Write()
    {
        var plugin = Plugin.Instance;
        if (plugin is null)
        {
            return BadRequest("Plugin not initialized.");
        }

        if (_syncService.IsSyncActive)
        {
            return Conflict("A sync is running. Try again when it has finished.");
        }

        if (!await Gate.WaitAsync(0).ConfigureAwait(false))
        {
            return Conflict("The tags are already being written.");
        }

        try
        {
            // Not tied to the request: closing the page must not stop it half way.
            return await _writer.WriteAsync(plugin.Configuration.Providers, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }
}

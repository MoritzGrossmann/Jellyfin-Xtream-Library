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
using System.IO;
using System.Net.Mime;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Xtream.Library.Service;
using MediaBrowser.Common.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Xtream.Library.Api;

/// <summary>
/// Stores and serves the icons of the streaming services listed on the Category Mapping tab.
/// </summary>
[ApiController]
[Route("XtreamLibrary/VodProviderIcon")]
public class VodProviderIconController : ControllerBase
{
    private static readonly string TooLargeMessage
        = "The icon is larger than " + (VodProviderIconStore.MaxIconBytes / 1024) + " KB.";

    private readonly VodProviderIconStore _store;

    /// <summary>
    /// Initializes a new instance of the <see cref="VodProviderIconController"/> class.
    /// </summary>
    /// <param name="applicationPaths">Jellyfin's folders.</param>
    public VodProviderIconController(IApplicationPaths applicationPaths)
    {
        ArgumentNullException.ThrowIfNull(applicationPaths);
        _store = new VodProviderIconStore(
            Path.Combine(applicationPaths.DataPath, "xtream-library", "vod-provider-icons"));
    }

    /// <summary>
    /// Serves an icon. Open to anyone, since an <c>img</c> tag cannot send the admin token. The ids
    /// are random and the files are logos, nothing private.
    /// </summary>
    /// <param name="id">The streaming service id.</param>
    /// <returns>The image, or 404 if the entry has none.</returns>
    [HttpGet("{id}")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public IActionResult Get([FromRoute] string id)
    {
        var icon = _store.Get(id);
        if (icon is null)
        {
            return NotFound();
        }

        // The id never changes but the picture can, and the page adds ?v=<version>, so the
        // browser may keep each version for good.
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "public, max-age=31536000, immutable";
        return PhysicalFile(icon.Value.Path, icon.Value.ContentType);
    }

    /// <summary>
    /// Stores the icon of a streaming service, replacing the old one. The body is the image itself.
    /// </summary>
    /// <param name="id">The streaming service id: 32 lowercase hex digits, made by the page.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The new icon version.</returns>
    [HttpPost("{id}")]
    [Authorize(Policy = "RequiresElevation")]
    [Produces(MediaTypeNames.Application.Json)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Upload([FromRoute] string id, CancellationToken cancellationToken)
    {
        if (!VodProviderIconStore.IsValidId(id))
        {
            return BadRequest(new IconUploadResult { Message = "Invalid id." });
        }

        if (Request.ContentLength > VodProviderIconStore.MaxIconBytes)
        {
            return BadRequest(new IconUploadResult { Message = TooLargeMessage });
        }

        // Read one byte more than allowed: a body without a Content-Length (chunked) is only
        // known to be too large once it has gone past the limit.
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await Request.Body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            if (buffer.Length > VodProviderIconStore.MaxIconBytes)
            {
                return BadRequest(new IconUploadResult { Message = TooLargeMessage });
            }
        }

        long? version = _store.Save(id, buffer.ToArray());
        if (version is null)
        {
            return BadRequest(new IconUploadResult { Message = "Use a PNG, JPEG, GIF or WebP image." });
        }

        return Ok(new IconUploadResult { Version = version.Value });
    }

    /// <summary>
    /// Removes the icon of a streaming service.
    /// </summary>
    /// <param name="id">The streaming service id.</param>
    /// <returns>204 whether or not there was an icon.</returns>
    [HttpDelete("{id}")]
    [Authorize(Policy = "RequiresElevation")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public IActionResult Remove([FromRoute] string id)
    {
        if (!VodProviderIconStore.IsValidId(id))
        {
            return BadRequest();
        }

        _store.Delete(id);
        return NoContent();
    }
}

/// <summary>
/// Outcome of an icon upload.
/// </summary>
public class IconUploadResult
{
    /// <summary>Gets or sets the version of the stored icon, or 0 if nothing was stored.</summary>
    public long Version { get; set; }

    /// <summary>Gets or sets why the upload was refused.</summary>
    public string Message { get; set; } = string.Empty;
}

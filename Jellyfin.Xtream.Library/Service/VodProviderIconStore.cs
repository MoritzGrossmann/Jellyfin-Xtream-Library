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
using System.Linq;
using System.Text.RegularExpressions;

namespace Jellyfin.Xtream.Library.Service;

/// <summary>
/// Keeps the icons uploaded for <see cref="VodProviderConfig"/> entries, one file per entry named
/// after its id. They live under Jellyfin's data folder rather than in the plugin configuration, so
/// the settings file stays small and a plugin update does not touch them.
/// <para>
/// What is stored is decided by the content, not by what the upload claims to be: the first bytes
/// must be a PNG, JPEG, GIF or WebP image. SVG is refused on purpose, since the icon is served from
/// the server's own origin and an SVG can carry script.
/// </para>
/// </summary>
public sealed partial class VodProviderIconStore
{
    /// <summary>
    /// The largest icon accepted, in bytes. A logo needs a few kilobytes; this leaves room for a
    /// large PNG without letting the endpoint take arbitrary bodies.
    /// </summary>
    public const int MaxIconBytes = 512 * 1024;

    private static readonly string[] Extensions = { "png", "jpg", "gif", "webp" };

    private readonly string _directory;

    /// <summary>
    /// Initializes a new instance of the <see cref="VodProviderIconStore"/> class.
    /// </summary>
    /// <param name="directory">The folder the icons are kept in. It is created on the first save.</param>
    public VodProviderIconStore(string directory)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        _directory = directory;
    }

    /// <summary>
    /// Returns whether the text is a valid entry id: 32 lowercase hex digits. Anything else is
    /// refused before it gets near a file path.
    /// </summary>
    /// <param name="id">The id to check.</param>
    /// <returns>True if the id may be used.</returns>
    public static bool IsValidId(string? id)
        => id is not null && IdPattern().IsMatch(id);

    /// <summary>
    /// Recognises an image by its first bytes.
    /// </summary>
    /// <param name="data">The start of the file.</param>
    /// <returns>The file extension (<c>png</c>, <c>jpg</c>, <c>gif</c> or <c>webp</c>), or null if it is none of them.</returns>
    public static string? DetectExtension(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
        {
            return "png";
        }

        if (data.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF }))
        {
            return "jpg";
        }

        if (data.StartsWith("GIF87a"u8) || data.StartsWith("GIF89a"u8))
        {
            return "gif";
        }

        // RIFF <4 bytes size> WEBP
        if (data.Length >= 12 && data[..4].SequenceEqual("RIFF"u8) && data.Slice(8, 4).SequenceEqual("WEBP"u8))
        {
            return "webp";
        }

        return null;
    }

    /// <summary>
    /// Gets the media type served for a stored extension.
    /// </summary>
    /// <param name="extension">The extension, without the dot.</param>
    /// <returns>The media type.</returns>
    public static string GetContentType(string extension) => extension switch
    {
        "png" => "image/png",
        "jpg" => "image/jpeg",
        "gif" => "image/gif",
        "webp" => "image/webp",
        _ => "application/octet-stream",
    };

    /// <summary>
    /// Stores an icon, replacing the one the entry had.
    /// </summary>
    /// <param name="id">The entry id, see <see cref="IsValidId"/>.</param>
    /// <param name="data">The image.</param>
    /// <returns>The new icon version, or null if the id is not valid, the image is empty or too large, or it is not a supported format.</returns>
    public long? Save(string id, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (!IsValidId(id) || data.Length == 0 || data.Length > MaxIconBytes)
        {
            return null;
        }

        string? extension = DetectExtension(data);
        if (extension is null)
        {
            return null;
        }

        Directory.CreateDirectory(_directory);

        // Write beside the target and move into place, so a reader never sees half a file. The
        // old file is removed only afterwards, and only when its extension differs; a PNG replaced
        // by a JPEG would otherwise leave two files and Get could return the stale one.
        string target = Path.Combine(_directory, id + "." + extension);
        string temp = target + ".tmp";
        File.WriteAllBytes(temp, data);
        File.Move(temp, target, overwrite: true);

        foreach (var other in FilesFor(id).Where(f => !string.Equals(f, target, StringComparison.Ordinal)))
        {
            File.Delete(other);
        }

        // Milliseconds, not ticks: the page reads this as a JSON number, and a tick count is
        // too large for a JavaScript number to hold exactly.
        return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    /// <summary>
    /// Finds the stored icon of an entry.
    /// </summary>
    /// <param name="id">The entry id.</param>
    /// <returns>The path and media type, or null if there is no icon.</returns>
    public (string Path, string ContentType)? Get(string id)
    {
        if (!IsValidId(id))
        {
            return null;
        }

        var file = FilesFor(id).FirstOrDefault();
        if (file is null)
        {
            return null;
        }

        string extension = Path.GetExtension(file).TrimStart('.');
        return (file, GetContentType(extension));
    }

    /// <summary>
    /// Removes the icon of an entry. Does nothing if there is none.
    /// </summary>
    /// <param name="id">The entry id.</param>
    /// <returns>True if a file was removed.</returns>
    public bool Delete(string id)
    {
        if (!IsValidId(id))
        {
            return false;
        }

        bool removed = false;
        foreach (var file in FilesFor(id))
        {
            File.Delete(file);
            removed = true;
        }

        return removed;
    }

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex IdPattern();

    private string[] FilesFor(string id)
    {
        if (!Directory.Exists(_directory))
        {
            return Array.Empty<string>();
        }

        // The id is validated by every caller, so the pattern cannot contain a wildcard or a
        // separator. ".tmp" leftovers of an interrupted save never match: the extension must be
        // one of the four that DetectExtension returns.
        return Extensions
            .Select(ext => Path.Combine(_directory, id + "." + ext))
            .Where(File.Exists)
            .ToArray();
    }
}

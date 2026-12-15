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

namespace Jellyfin.Xtream.Library;

/// <summary>
/// A streaming service a category can be assigned to on the Category Mapping tab, such as
/// "Netflix" or "Joyn". Not to be confused with <see cref="ProviderConfig"/>, which is an Xtream
/// account: one Xtream account carries categories from many streaming services, and the same
/// service can appear on several accounts, so this list is shared by all of them.
/// </summary>
public class VodProviderConfig
{
    /// <summary>
    /// Gets or sets the stable id, 32 lowercase hex digits. Categories refer to it, so renaming the
    /// entry does not detach them, and it names the icon file on disk.
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the display name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the version of the uploaded icon, or 0 when there is none. It is the time of the
    /// upload, and goes into the icon URL so a browser fetches the new picture after a replacement.
    /// </summary>
    public long IconVersion { get; set; }
}

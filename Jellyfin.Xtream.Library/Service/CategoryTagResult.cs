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

namespace Jellyfin.Xtream.Library.Service;

/// <summary>
/// What a run of <see cref="CategoryTagWriter"/> did.
/// </summary>
public class CategoryTagResult
{
    /// <summary>
    /// Gets or sets the number of movies and series that got at least one new tag.
    /// </summary>
    public int Updated { get; set; }

    /// <summary>
    /// Gets or sets the number of movies and series that already had all their tags.
    /// </summary>
    public int Unchanged { get; set; }

    /// <summary>
    /// Gets or sets the number of synced folders Jellyfin has no item for yet.
    /// </summary>
    public int NotInLibrary { get; set; }

    /// <summary>
    /// Gets or sets the number of categories the provider did not list.
    /// </summary>
    public int FailedCategories { get; set; }

    /// <summary>
    /// Gets or sets the number of providers with tags but no record of a sync.
    /// </summary>
    public int ProvidersWithoutSnapshot { get; set; }
}

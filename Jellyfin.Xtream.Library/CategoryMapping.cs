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
/// The notes kept for one category of one Xtream provider on the Category Mapping tab. Nothing in
/// the sync reads these yet; they are stored so they can later be written into the metadata of the
/// movies and series that come from the category.
/// </summary>
public class CategoryMapping
{
    /// <summary>
    /// The <see cref="ContentType"/> of a movie (VOD) category.
    /// </summary>
    public const string MovieType = "Movie";

    /// <summary>
    /// The <see cref="ContentType"/> of a series category.
    /// </summary>
    public const string SeriesType = "Series";

    /// <summary>
    /// Gets or sets which list the category belongs to, <see cref="MovieType"/> or
    /// <see cref="SeriesType"/>. A movie and a series category can share an id.
    /// </summary>
    public string ContentType { get; set; } = MovieType;

    /// <summary>
    /// Gets or sets the provider's category id.
    /// </summary>
    public int CategoryId { get; set; }

    /// <summary>
    /// Gets or sets the id of the <see cref="VodProviderConfig"/> the category comes from, or empty
    /// for none.
    /// </summary>
    public string VodProviderId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the country the content is aimed at, free text.
    /// </summary>
    public string Country { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the language of the content, free text.
    /// </summary>
    public string Language { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets comma-separated tags.
    /// </summary>
    public string Tags { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a free note.
    /// </summary>
    public string Notes { get; set; } = string.Empty;
}

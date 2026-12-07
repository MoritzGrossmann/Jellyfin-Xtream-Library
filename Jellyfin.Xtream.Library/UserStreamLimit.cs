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

namespace Jellyfin.Xtream.Library;

/// <summary>
/// How many Xtream streams one Jellyfin user may play at the same time, across all providers.
/// <para>
/// Only playback of items that come from a configured provider counts. It does not touch the
/// number of sessions or logins Jellyfin allows the user, which stays a Jellyfin user setting.
/// </para>
/// </summary>
public class UserStreamLimit
{
    /// <summary>
    /// The message shown when a user is refused a stream because they already play as many
    /// as their limit allows, unless <see cref="PluginConfiguration.UserStreamLimitMessage"/> says otherwise.
    /// </summary>
    public const string DefaultMessage =
        "You are already watching as many streams as you are allowed. Stop one of them and try again.";

    /// <summary>
    /// Gets or sets the Jellyfin user's id.
    /// </summary>
    public string UserId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the number of streams the user may play at once. 0 means no limit.
    /// </summary>
    public int MaxStreams { get; set; }
}

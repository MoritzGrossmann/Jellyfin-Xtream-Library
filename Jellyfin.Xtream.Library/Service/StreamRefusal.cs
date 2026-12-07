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

namespace Jellyfin.Xtream.Library.Service;

/// <summary>
/// Why a stream was refused, and what to tell the user.
/// </summary>
/// <param name="Header">The heading of the message shown on the client.</param>
/// <param name="Message">The text shown on the client.</param>
/// <param name="Reason">What the log says.</param>
/// <param name="Provider">The provider the stream would have come from.</param>
/// <param name="UserLimit">True when the user's own limit refused it, false when the provider's did.</param>
public sealed record StreamRefusal(
    string Header,
    string Message,
    string Reason,
    ProviderConfig Provider,
    bool UserLimit);

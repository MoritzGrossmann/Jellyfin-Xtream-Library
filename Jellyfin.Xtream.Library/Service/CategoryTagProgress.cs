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
/// How far writing the category tags has come.
/// </summary>
/// <param name="IsRunning">Whether tags are being written right now.</param>
/// <param name="Phase">What is being worked on.</param>
/// <param name="Processed">Steps of the phase that are done.</param>
/// <param name="Total">Steps of the phase, 0 while that is not known.</param>
/// <param name="Updated">Items that got new tags so far.</param>
public sealed record CategoryTagProgress(bool IsRunning, string Phase, int Processed, int Total, int Updated);

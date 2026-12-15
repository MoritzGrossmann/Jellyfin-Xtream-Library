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
using System.Text;
using FluentAssertions;
using Jellyfin.Xtream.Library.Service;
using Xunit;

namespace Jellyfin.Xtream.Library.Tests.Service;

/// <summary>
/// Tests for <see cref="VodProviderIconStore"/>: what it accepts as an icon, and that nothing
/// outside its folder can be reached through an id.
/// </summary>
public sealed class VodProviderIconStoreTests : IDisposable
{
    private const string Id = "0123456789abcdef0123456789abcdef";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "claude", "icon-store-" + Guid.NewGuid().ToString("N"));
    private readonly VodProviderIconStore _store;

    /// <summary>
    /// Initializes a new instance of the <see cref="VodProviderIconStoreTests"/> class.
    /// </summary>
    public VodProviderIconStoreTests()
    {
        _store = new VodProviderIconStore(_directory);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void DetectExtension_RecognisesTheFourFormats()
    {
        VodProviderIconStore.DetectExtension(Png()).Should().Be("png");
        VodProviderIconStore.DetectExtension(Jpeg()).Should().Be("jpg");
        VodProviderIconStore.DetectExtension(Gif()).Should().Be("gif");
        VodProviderIconStore.DetectExtension(WebP()).Should().Be("webp");
    }

    [Theory]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>")]
    [InlineData("<html><body>not an image</body></html>")]
    [InlineData("MZ")]
    [InlineData("")]
    public void DetectExtension_RefusesAnythingElse(string content)
    {
        VodProviderIconStore.DetectExtension(Encoding.UTF8.GetBytes(content)).Should().BeNull();
    }

    [Fact]
    public void DetectExtension_RefusesARiffThatIsNotWebP()
    {
        var wave = Encoding.ASCII.GetBytes("RIFF\0\0\0\0WAVEfmt ");
        VodProviderIconStore.DetectExtension(wave).Should().BeNull();
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef", true)]
    [InlineData("0123456789ABCDEF0123456789ABCDEF", false)]
    [InlineData("0123456789abcdef0123456789abcde", false)]
    [InlineData("0123456789abcdef0123456789abcdef0", false)]
    [InlineData("../0123456789abcdef0123456789abc", false)]
    [InlineData("0123456789abcdef0123456789abcde\n", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsValidId_AcceptsOnlyThirtyTwoLowercaseHexDigits(string? id, bool expected)
    {
        VodProviderIconStore.IsValidId(id).Should().Be(expected);
    }

    [Fact]
    public void Save_StoresTheIconAndGetFindsIt()
    {
        var version = _store.Save(Id, Png());

        version.Should().BeGreaterThan(0);
        var icon = _store.Get(Id);
        icon.Should().NotBeNull();
        icon!.Value.ContentType.Should().Be("image/png");
        File.ReadAllBytes(icon.Value.Path).Should().Equal(Png());
    }

    [Fact]
    public void Save_DecidesByContentNotByWhatTheUploadClaims()
    {
        // A JPEG is stored as a JPEG whatever name or media type it arrived under.
        _store.Save(Id, Jpeg());

        _store.Get(Id)!.Value.ContentType.Should().Be("image/jpeg");
    }

    [Fact]
    public void Save_ReplacingWithAnotherFormatLeavesOneFile()
    {
        _store.Save(Id, Png());
        _store.Save(Id, Jpeg());

        Directory.GetFiles(_directory).Select(Path.GetFileName).Should().Equal(Id + ".jpg");
        _store.Get(Id)!.Value.ContentType.Should().Be("image/jpeg");
    }

    [Fact]
    public void Save_RefusesWhatIsNotAnImage()
    {
        _store.Save(Id, Encoding.UTF8.GetBytes("<svg onload=\"alert(1)\"/>")).Should().BeNull();

        _store.Get(Id).Should().BeNull();
    }

    [Fact]
    public void Save_RefusesAnEmptyOrOversizedBody()
    {
        _store.Save(Id, Array.Empty<byte>()).Should().BeNull();

        var tooLarge = new byte[VodProviderIconStore.MaxIconBytes + 1];
        Png().CopyTo(tooLarge, 0);
        _store.Save(Id, tooLarge).Should().BeNull();

        var exactlyMax = new byte[VodProviderIconStore.MaxIconBytes];
        Png().CopyTo(exactlyMax, 0);
        _store.Save(Id, exactlyMax).Should().NotBeNull();
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("..\\evil")]
    [InlineData("0123456789ABCDEF0123456789ABCDEF")]
    public void Save_RefusesAnInvalidIdAndWritesNothing(string id)
    {
        _store.Save(id, Png()).Should().BeNull();

        Directory.Exists(_directory).Should().BeFalse();
        _store.Get(id).Should().BeNull();
    }

    [Fact]
    public void Get_OfAnEntryWithoutIconIsNull()
    {
        _store.Get(Id).Should().BeNull();

        _store.Save("fedcba9876543210fedcba9876543210", Png());
        _store.Get(Id).Should().BeNull();
    }

    [Fact]
    public void Delete_RemovesTheIconOnce()
    {
        _store.Save(Id, Png());

        _store.Delete(Id).Should().BeTrue();
        _store.Get(Id).Should().BeNull();
        _store.Delete(Id).Should().BeFalse();
    }

    [Fact]
    public void Delete_LeavesOtherEntriesAlone()
    {
        const string Other = "fedcba9876543210fedcba9876543210";
        _store.Save(Id, Png());
        _store.Save(Other, Gif());

        _store.Delete(Id);

        _store.Get(Other).Should().NotBeNull();
    }

    private static byte[] Png() => new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D };

    private static byte[] Jpeg() => new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46 };

    private static byte[] Gif() => Encoding.ASCII.GetBytes("GIF89a\x01\0\x01\0");

    private static byte[] WebP() => Encoding.ASCII.GetBytes("RIFF\x24\0\0\0WEBPVP8 ");
}

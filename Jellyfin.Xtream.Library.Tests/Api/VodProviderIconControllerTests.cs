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
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using Jellyfin.Xtream.Library.Api;
using Jellyfin.Xtream.Library.Service;
using MediaBrowser.Common.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Xunit;

namespace Jellyfin.Xtream.Library.Tests.Api;

/// <summary>
/// Tests for <see cref="VodProviderIconController"/>: what the endpoints accept, and who may call them.
/// </summary>
public sealed class VodProviderIconControllerTests : IDisposable
{
    private const string Id = "0123456789abcdef0123456789abcdef";

    private static readonly byte[] PngBytes = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00 };

    private readonly string _dataPath = Path.Combine(Path.GetTempPath(), "claude", "icon-controller-" + Guid.NewGuid().ToString("N"));

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_dataPath))
        {
            Directory.Delete(_dataPath, recursive: true);
        }
    }

    [Fact]
    public async Task Upload_StoresTheImageAndGetServesIt()
    {
        var controller = CreateController(PngBytes);

        var uploaded = await controller.Upload(Id, default);

        var ok = uploaded.Should().BeOfType<OkObjectResult>().Subject;
        ok.Value.Should().BeOfType<IconUploadResult>().Which.Version.Should().BeGreaterThan(0);

        var served = CreateController(Array.Empty<byte>()).Get(Id);
        var file = served.Should().BeOfType<PhysicalFileResult>().Subject;
        file.ContentType.Should().Be("image/png");
    }

    [Fact]
    public async Task Get_SendsNoSniffAndLongCaching()
    {
        await CreateController(PngBytes).Upload(Id, default);
        var controller = CreateController(Array.Empty<byte>());

        controller.Get(Id);

        controller.Response.Headers["X-Content-Type-Options"].ToString().Should().Be("nosniff");
        controller.Response.Headers["Cache-Control"].ToString().Should().Contain("immutable");
    }

    [Fact]
    public async Task Upload_RefusesSvg()
    {
        var svg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>");

        var result = await CreateController(svg).Upload(Id, default);

        result.Should().BeOfType<BadRequestObjectResult>();
        CreateController(Array.Empty<byte>()).Get(Id).Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task Upload_RefusesABodyOverTheLimitEvenWithoutContentLength()
    {
        var body = new byte[VodProviderIconStore.MaxIconBytes + 1];
        PngBytes.CopyTo(body, 0);

        var result = await CreateController(body, declareLength: false).Upload(Id, default);

        result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task Upload_RefusesADeclaredLengthOverTheLimitWithoutReadingIt()
    {
        var body = new byte[VodProviderIconStore.MaxIconBytes + 1];
        PngBytes.CopyTo(body, 0);

        var result = await CreateController(body, declareLength: true).Upload(Id, default);

        result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Theory]
    [InlineData("not-an-id")]
    [InlineData("0123456789ABCDEF0123456789ABCDEF")]
    [InlineData("..")]
    public async Task Upload_RefusesAnInvalidId(string id)
    {
        var result = await CreateController(PngBytes).Upload(id, default);

        result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task Remove_DeletesTheIcon()
    {
        await CreateController(PngBytes).Upload(Id, default);

        var result = CreateController(Array.Empty<byte>()).Remove(Id);

        result.Should().BeOfType<NoContentResult>();
        CreateController(Array.Empty<byte>()).Get(Id).Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public void Remove_RefusesAnInvalidId()
    {
        CreateController(Array.Empty<byte>()).Remove("../x").Should().BeOfType<BadRequestResult>();
    }

    [Fact]
    public void Get_OfAnUnknownEntryIsNotFound()
    {
        CreateController(Array.Empty<byte>()).Get(Id).Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public void OnlyGetIsOpenToAnonymousCallers()
    {
        // The image tag cannot send the admin token, so Get has to be open. Changing the icon
        // must not be: that is the line to guard.
        IsAnonymous(nameof(VodProviderIconController.Get)).Should().BeTrue();
        IsAnonymous(nameof(VodProviderIconController.Upload)).Should().BeFalse();
        IsAnonymous(nameof(VodProviderIconController.Remove)).Should().BeFalse();

        RequiresElevation(nameof(VodProviderIconController.Upload)).Should().BeTrue();
        RequiresElevation(nameof(VodProviderIconController.Remove)).Should().BeTrue();
    }

    private static bool IsAnonymous(string method)
        => typeof(VodProviderIconController).GetMethod(method)!.GetCustomAttribute<AllowAnonymousAttribute>() is not null;

    private static bool RequiresElevation(string method)
        => typeof(VodProviderIconController).GetMethod(method)!.GetCustomAttribute<AuthorizeAttribute>()?.Policy == "RequiresElevation";

    private VodProviderIconController CreateController(byte[] body, bool declareLength = true)
    {
        var appPaths = new Mock<IApplicationPaths>();
        appPaths.Setup(p => p.DataPath).Returns(_dataPath);

        var http = new DefaultHttpContext();
        http.Request.Body = new MemoryStream(body);
        if (declareLength)
        {
            http.Request.ContentLength = body.Length;
        }

        return new VodProviderIconController(appPaths.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = http },
        };
    }
}

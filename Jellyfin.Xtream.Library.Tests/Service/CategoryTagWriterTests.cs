// Copyright (C) 2026  Roland Breitschaft
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Jellyfin.Data.Enums;
using Jellyfin.Xtream.Library.Client;
using Jellyfin.Xtream.Library.Client.Models;
using Jellyfin.Xtream.Library.Service;
using Jellyfin.Xtream.Library.Service.Models;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Xtream.Library.Tests.Service;

public sealed class CategoryTagWriterTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "xtream-tags-" + Guid.NewGuid().ToString("N"));
    private readonly Mock<IXtreamClient> _client = new();
    private readonly Mock<ILibraryManager> _library = new();
    private readonly SnapshotService _snapshots;
    private readonly ProviderConfig _provider = new()
    {
        BaseUrl = "http://provider",
        Username = "u",
        Password = "p",
        LibraryPath = "/config/lib",
    };

    public CategoryTagWriterTests()
    {
        var paths = new Mock<IServerApplicationPaths>();
        paths.Setup(p => p.DataPath).Returns(_data);
        _snapshots = new SnapshotService(paths.Object, NullLogger<SnapshotService>.Instance);
    }

    public void Dispose()
    {
        _snapshots.Dispose();
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, true);
        }
    }

    [Fact]
    public async Task AddsTheTagsToTheItemsOfTheCategory_AndKeepsExistingOnes()
    {
        await SaveSnapshotAsync();
        _provider.CategoryMappings.Add(new CategoryMapping { ContentType = CategoryMapping.MovieType, CategoryId = 1, Tags = "netflix, hd" });
        _provider.CategoryMappings.Add(new CategoryMapping { ContentType = CategoryMapping.SeriesType, CategoryId = 2, Tags = "joyn" });
        _client.Setup(c => c.GetVodStreamsByCategoryAsync(It.IsAny<ConnectionInfo>(), 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new StreamInfo { StreamId = 10 }, new StreamInfo { StreamId = 11 }]);
        _client.Setup(c => c.GetSeriesByCategoryAsync(It.IsAny<ConnectionInfo>(), 2, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new Jellyfin.Xtream.Library.Client.Models.Series { SeriesId = 20 }]);

        var movie = new Movie { Path = "/config/lib/Movies/Action/Film (2020)/Film (2020).strm", Tags = ["HD"] };
        var other = new Movie { Path = "/elsewhere/Movies/Film (2020)/Film (2020).mkv" };
        var series = new MediaBrowser.Controller.Entities.TV.Series { Path = "/config/lib/Series/Show" };
        Items(BaseItemKind.Movie, movie, other);
        Items(BaseItemKind.Series, series);

        var result = await WriteAsync();

        movie.Tags.Should().Equal("HD", "netflix");
        other.Tags.Should().BeEmpty();
        series.Tags.Should().Equal("joyn");
        result.Updated.Should().Be(2);
        result.NotInLibrary.Should().Be(1, "stream 11 was synced but Jellyfin has no item for it");
        _library.Verify(
            l => l.UpdateItemAsync(It.IsAny<BaseItem>(), It.IsAny<BaseItem>(), ItemUpdateType.MetadataEdit, It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    [Fact]
    public async Task AnItemThatAlreadyHasItsTagsIsNotWritten()
    {
        await SaveSnapshotAsync();
        _provider.CategoryMappings.Add(new CategoryMapping { ContentType = CategoryMapping.MovieType, CategoryId = 1, Tags = "netflix" });
        _client.Setup(c => c.GetVodStreamsByCategoryAsync(It.IsAny<ConnectionInfo>(), 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new StreamInfo { StreamId = 10 }]);
        Items(BaseItemKind.Movie, new Movie { Path = "/config/lib/Movies/Film (2020)/Film (2020).strm", Tags = ["Netflix"] });

        var result = await WriteAsync();

        result.Updated.Should().Be(0);
        result.Unchanged.Should().Be(1);
        _library.Verify(
            l => l.UpdateItemAsync(It.IsAny<BaseItem>(), It.IsAny<BaseItem>(), It.IsAny<ItemUpdateType>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task WithoutASnapshotNothingIsWrittenAndItIsReported()
    {
        _provider.CategoryMappings.Add(new CategoryMapping { CategoryId = 1, Tags = "netflix" });

        var result = await WriteAsync();

        result.ProvidersWithoutSnapshot.Should().Be(1);
        _library.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ReportsProgressWhileWriting_AndResetsItAfterwards()
    {
        await SaveSnapshotAsync();
        _provider.CategoryMappings.Add(new CategoryMapping { ContentType = CategoryMapping.MovieType, CategoryId = 1, Tags = "netflix" });
        _client.Setup(c => c.GetVodStreamsByCategoryAsync(It.IsAny<ConnectionInfo>(), 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new StreamInfo { StreamId = 10 }]);
        Items(BaseItemKind.Movie, new Movie { Path = "/config/lib/Movies/Film (2020)/Film (2020).strm" }, new Movie { Path = "/x/y.mkv" });
        var writer = Writer();
        CategoryTagProgress? during = null;
        _library.Setup(l => l.UpdateItemAsync(It.IsAny<BaseItem>(), It.IsAny<BaseItem>(), It.IsAny<ItemUpdateType>(), It.IsAny<CancellationToken>()))
            .Callback(() => during = writer.Progress)
            .Returns(Task.CompletedTask);

        await writer.WriteAsync([_provider], CancellationToken.None);

        during.Should().Be(new CategoryTagProgress(true, "Tagging movies", 1, 2, 0));
        writer.Progress.IsRunning.Should().BeFalse();
    }

    private CategoryTagWriter Writer()
        => new(_client.Object, _snapshots, _library.Object, NullLogger<CategoryTagWriter>.Instance);

    private Task<CategoryTagResult> WriteAsync()
        => Writer().WriteAsync([_provider], CancellationToken.None);

    private Task SaveSnapshotAsync()
    {
        var snapshot = new ContentSnapshot();
        snapshot.Movies[10] = new MovieSnapshot { StreamId = 10, FolderName = "Film (2020)" };
        snapshot.Movies[11] = new MovieSnapshot { StreamId = 11, FolderName = "Not scanned (2021)" };
        snapshot.Series[20] = new SeriesSnapshot { SeriesId = 20, FolderName = "Show" };
        return _snapshots.SaveSnapshotAsync(snapshot, SnapshotService.BuildProviderKey(0, _provider.BaseUrl));
    }

    private void Items(BaseItemKind kind, params BaseItem[] items)
        => _library.Setup(l => l.GetItemList(It.Is<InternalItemsQuery>(q => q.IncludeItemTypes.Contains(kind))))
            .Returns(new List<BaseItem>(items));
}

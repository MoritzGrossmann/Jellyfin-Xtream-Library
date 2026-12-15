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

using System.IO;
using System.Linq;
using System.Xml.Serialization;
using FluentAssertions;
using Xunit;

namespace Jellyfin.Xtream.Library.Tests;

/// <summary>
/// The Category Mapping settings go through Jellyfin's XML configuration file. These pin that they
/// survive it, and that a config written before they existed still loads.
/// </summary>
public class CategoryMappingConfigTests
{
    [Fact]
    public void VodProvidersAndCategoryMappings_SurviveXmlSerialization()
    {
        var config = new PluginConfiguration();
        config.VodProviders.Add(new VodProviderConfig { Id = new string('a', 32), Name = "Netflix", IconVersion = 1_760_000_000_000 });
        config.VodProviders.Add(new VodProviderConfig { Id = new string('b', 32), Name = "Joyn" });
        var provider = new ProviderConfig();
        provider.CategoryMappings.Add(new CategoryMapping
        {
            ContentType = CategoryMapping.SeriesType,
            CategoryId = 2380,
            VodProviderId = new string('b', 32),
            Country = "DE",
            Language = "de",
            Tags = "reality, docu",
            Notes = "from the Joyn bundle",
        });
        config.Providers.Add(provider);

        var serializer = new XmlSerializer(typeof(PluginConfiguration));
        using var writer = new StringWriter();
        serializer.Serialize(writer, config);
        using var reader = new StringReader(writer.ToString());
        var loaded = (PluginConfiguration)serializer.Deserialize(reader)!;

        loaded.VodProviders.Select(v => (v.Id, v.Name, v.IconVersion)).Should().Equal(
            (new string('a', 32), "Netflix", 1_760_000_000_000),
            (new string('b', 32), "Joyn", 0L));
        var mapping = loaded.Providers.Single().CategoryMappings.Single();
        mapping.ContentType.Should().Be("Series");
        mapping.CategoryId.Should().Be(2380);
        mapping.VodProviderId.Should().Be(new string('b', 32));
        mapping.Tags.Should().Be("reality, docu");
        mapping.Notes.Should().Be("from the Joyn bundle");
    }

    [Fact]
    public void AConfigWrittenBeforeCategoryMappingLoadsWithEmptyLists()
    {
        const string Xml = "<?xml version=\"1.0\" encoding=\"utf-8\"?><PluginConfiguration><Providers><ProviderConfig><Name>Old</Name></ProviderConfig></Providers></PluginConfiguration>";
        var serializer = new XmlSerializer(typeof(PluginConfiguration));

        using var reader = new StringReader(Xml);
        var loaded = (PluginConfiguration)serializer.Deserialize(reader)!;

        loaded.VodProviders.Should().BeEmpty();
        loaded.Providers.Single().CategoryMappings.Should().BeEmpty();
    }
}

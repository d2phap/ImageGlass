/*
ImageGlass - A Fast, Seamless Photo Viewer
Copyright (C) 2010 - 2027 DUONG DIEU PHAP
Project homepage: https://imageglass.org

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU General Public License as published by
the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU General Public License for more details.

You should have received a copy of the GNU General Public License
along with this program.  If not, see <https://www.gnu.org/licenses/>.
*/
using ImageGlass.Common;
using ImageGlass.Common.Types.JsonTypeConverters;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Types.JsonTypeConverters;


public sealed class JsonStringCollectionConverterTests
{
    private static readonly JsonTypeInfo<HashSet<string>> _array = ConverterJsonContext.For(new JsonHashSetToArrayConverter());
    private static readonly JsonTypeInfo<HashSet<string>> _delimited = ConverterJsonContext.For(new JsonHashSetToStringConverter());
    private static readonly JsonTypeInfo<ObservableCollection<string>> _ordered = ConverterJsonContext.For(new JsonObservableCollectionToStringConverter());


    /// <summary>
    /// The array format keeps separators inside values and compares trimmed items without case.
    /// </summary>
    [Fact]
    public void ArraySet_RoundTripsDistinctNonBlankItems()
    {
        const string json = """[" PNG ",null,"png","  ","A;B","a;b","画像"]""";
        var items = JsonSerializer.Deserialize(json, _array)!;

        Assert.Equal(3, items.Count);
        Assert.False(items.Add("PnG"));
        var saved = JsonSerializer.SerializeToElement(items, _array);
        var values = saved.EnumerateArray().Select(item => item.GetString()).Order(StringComparer.Ordinal);
        Assert.Equal(new[] { "A;B", "PNG", "画像" }, values);
    }


    /// <summary>
    /// Unsupported entries must not leak nested strings into the set.
    /// </summary>
    [Fact]
    public void ArraySet_SkipsNonStringEntries()
    {
        const string json = """[1,true,["gif"],{"name":"tiff"},"png"]""";

        Assert.Equal("png", Assert.Single(JsonSerializer.Deserialize(json, _array)!));
    }


    /// <summary>
    /// Wrong-shaped values yield an empty case-insensitive set.
    /// </summary>
    [Theory]
    [InlineData("\"png;jpg\"")]
    [InlineData("""{"name":"png"}""")]
    public void ArraySet_IgnoresUnexpectedShape(string json)
    {
        var items = JsonSerializer.Deserialize(json, _array)!;

        Assert.Empty(items);
        Assert.True(items.Add("gif"));
        Assert.False(items.Add("GIF"));
    }


    /// <summary>
    /// The delimited set keeps the first spelling of each file format.
    /// </summary>
    [Fact]
    public void DelimitedSet_TrimsAndDeduplicates()
    {
        var items = JsonSerializer.Deserialize("\" png; PNG ;; JPG; jpg; \"", _delimited)!;

        Assert.Equal(2, items.Count);
        Assert.False(items.Add("PnG"));
        var saved = JsonSerializer.SerializeToElement(items, _delimited);
        Assert.Equal(new[] { "JPG", "png" }, saved.GetString()!.Split(';').Order(StringComparer.Ordinal));
    }


    /// <summary>
    /// Ordered lists preserve duplicates and casing while dropping blank fields.
    /// </summary>
    [Fact]
    public void ObservableCollection_RoundTripsOrderedItems()
    {
        var items = JsonSerializer.Deserialize("\" B; a ;;A; B;  \"", _ordered)!;

        Assert.Equal(new[] { "B", "a", "A", "B" }, items);
        items.Add("C");
        Assert.Equal("\"B;a;A;B;C\"", JsonSerializer.Serialize(items, _ordered));
    }


    /// <summary>
    /// File formats and info tags use different duplicate rules in the same settings file.
    /// </summary>
    [Fact]
    public void Config_RoundTripsFileFormatsAndImageInfoTags()
    {
        const string json = """{"FileFormats":"PNG;png","ImageInfoTags":"Width;Height;Width"}""";
        var type = new ConfigJsonContext(BHelper.CreateJsonOptions()).Config;
        var config = JsonSerializer.Deserialize(json, type)!;

        Assert.Equal("PNG", Assert.Single(config.FileFormats));
        Assert.False(config.FileFormats.Add("pNg"));
        Assert.Equal(new[] { "Width", "Height", "Width" }, config.ImageInfoTags);
        var saved = JsonSerializer.SerializeToElement(config, type);
        Assert.Equal("PNG", saved.GetProperty(nameof(Config.FileFormats)).GetString());
        Assert.Equal("Width;Height;Width", saved.GetProperty(nameof(Config.ImageInfoTags)).GetString());
    }


    /// <summary>
    /// Empty collections retain their original wire format.
    /// </summary>
    [Fact]
    public void EmptyCollections_RoundTrip()
    {
        Assert.Equal("[]", JsonSerializer.Serialize([], _array));
        Assert.Equal("\"\"", JsonSerializer.Serialize([], _delimited));
        Assert.Equal("\"\"", JsonSerializer.Serialize([], _ordered));
        Assert.Empty(JsonSerializer.Deserialize("[]", _array)!);
        Assert.Empty(JsonSerializer.Deserialize("\"\"", _delimited)!);
        Assert.Empty(JsonSerializer.Deserialize("\"\"", _ordered)!);
    }
}

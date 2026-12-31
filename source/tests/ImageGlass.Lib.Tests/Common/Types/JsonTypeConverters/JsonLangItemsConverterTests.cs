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
using ImageGlass.Common.Localization;
using ImageGlass.Common.Types.JsonTypeConverters;
using System.Collections.Generic;
using System.Text.Json;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Types.JsonTypeConverters;


public sealed class JsonLangItemsConverterTests
{
    private static readonly LangJsonContext _context = new(BHelper.CreateJsonOptions());


    /// <summary>
    /// Unknown or composite keys must never overwrite a valid translation.
    /// </summary>
    [Theory]
    [InlineData("RemovedLabel")]
    [InlineData("0")]
    [InlineData("999999")]
    [InlineData("_OK, _Cancel")]
    public void Read_IgnoresNonMemberNames(string key)
    {
        var json = $$$"""{"Items":{"_OK":"OK","_Cancel":"Annuler","{{{key}}}":"Wrong"}}""";
        var items = JsonSerializer.Deserialize(json, _context.Lang)!.Items;

        Assert.Equal(2, items.Count);
        Assert.Equal("OK", items[LangId._OK]);
        Assert.Equal("Annuler", items[LangId._Cancel]);
    }


    /// <summary>
    /// Nested values and non-text entries are skipped as a unit.
    /// </summary>
    [Fact]
    public void Read_SkipsUnsupportedValuesAndContinues()
    {
        const string json = """
            {"Items":{
                "_OK":"OK", "_Save":null, "_Yes":1, "_No":false,
                "_Close":{"_OK":"Wrong"}, "_Apply":["Apply"], "_Cancel":"Cancel"
            }}
            """;
        var items = JsonSerializer.Deserialize(json, _context.Lang)!.Items;

        Assert.Equal(2, items.Count);
        Assert.Equal("OK", items[LangId._OK]);
        Assert.Equal("Cancel", items[LangId._Cancel]);
    }


    /// <summary>
    /// Case variants share one entry and the final text keeps its whitespace and placeholders.
    /// </summary>
    [Fact]
    public void Write_UsesCanonicalNamesAndPreservesText()
    {
        const string json = """{"Items":{"_save":"old","_SAVE":"  保存 {0}\n\"A\"  ","_OK":""}}""";
        var lang = JsonSerializer.Deserialize(json, _context.Lang)!;
        var saved = JsonSerializer.SerializeToElement(lang, _context.Lang).GetProperty(nameof(Lang.Items));

        Assert.Equal(2, lang.Items.Count);
        Assert.Equal("  保存 {0}\n\"A\"  ", saved.GetProperty("_Save").GetString());
        Assert.Equal("", saved.GetProperty("_OK").GetString());
    }


    /// <summary>
    /// A language pack must provide a JSON object for its translation table.
    /// </summary>
    [Theory]
    [InlineData("""{"Items":[]}""")]
    [InlineData("""{"Items":"text"}""")]
    [InlineData("""{"Items":{"_OK":"OK" """)]
    public void Read_RejectsMalformedTables(string json)
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(json, _context.Lang));
    }


    /// <summary>
    /// An unfinished input buffer must not produce a partial translation table.
    /// </summary>
    [Fact]
    public void Read_RequiresClosingBrace()
    {
        Assert.Throws<JsonException>(() =>
        {
            var reader = new Utf8JsonReader("{\"_OK\":\"OK\""u8, isFinalBlock: false, state: default);
            Assert.True(reader.Read());
            new JsonLangItemsConverter().Read(ref reader, typeof(IDictionary<LangId, string>), _context.Options);
        });
    }
}

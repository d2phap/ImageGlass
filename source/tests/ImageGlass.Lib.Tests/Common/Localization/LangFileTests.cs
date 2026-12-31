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
using ImageGlass.Common.Localization;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Localization;


public sealed class LangFileTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ig-lang-file-");
    private string PackPath => Path.Combine(_root.FullName, "Tiếng Việt.iglang.json");


    /// <summary>
    /// Remove only files created by this test.
    /// </summary>
    public void Dispose() => _root.Delete(recursive: true);


    /// <summary>
    /// A missing file still has a display path and falls back to English.
    /// </summary>
    [Fact]
    public async Task LoadAsync_MissingPackKeepsItsFileIdentity()
    {
        var lang = new Lang(PackPath);
        await lang.LoadAsync();

        Assert.False(lang.IsBuiltIn);
        Assert.Equal(PackPath, lang.FilePath);
        Assert.Equal(PackPath, lang.DisplayFilePath);
        Assert.Equal("Tiếng Việt.iglang.json", lang.FileName);
        Assert.Equal(new LangMetadata(), lang.Metadata);
        Assert.Empty(lang.Items);
        Assert.Equal("Save", lang[LangId._Save]);
        Assert.False(File.Exists(PackPath));
    }


    /// <summary>
    /// Version checks and loading must accept the same commented, partial pack.
    /// </summary>
    [Fact]
    public async Task LoadAsync_ReadsCompatiblePackAndSkipsObsoleteKeys()
    {
        File.WriteAllText(PackPath, """
            {
              "_Metadata": {
                "Code": "vi-VN", "EnglishName": "Vietnamese", "LocalName": "Tiếng Việt",
                "Author": "Nguyễn", "MinVersion": "10.5",
              },
              "Items": {
                "_ok": "Đồng ý", /* translated */
                "OldKey": "removed", "0": "wrong", "_Save": false,
                "Print_PageOf": "{0} trên {1}",
              },
            }
            """);
        var lang = new Lang(PackPath);
        Assert.True(Lang.IsPackFileCompatible(PackPath));

        await lang.LoadAsync();

        Assert.Equal(new LangMetadata
        {
            Code = "vi-VN",
            EnglishName = "Vietnamese",
            LocalName = "Tiếng Việt",
            Author = "Nguyễn",
            MinVersion = 10.5f,
        }, lang.Metadata);
        Assert.Equal(2, lang.Items.Count);
        Assert.True(lang.Items.IsReadOnly);
        Assert.Equal("Đồng ý", lang[LangId._OK]);
        Assert.Equal("2 trên 3", lang[LangId.Print_PageOf, 2, 3]);
        Assert.Equal("Save", lang[LangId._Save]);
    }


    /// <summary>
    /// Failed reloads must leave metadata and translations from the same successful read.
    /// </summary>
    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("""{"_Metadata":null,"Items":{"_OK":"wrong"}}""")]
    [InlineData("""{"_Metadata":{"Code":"de"},"Items":null}""")]
    [InlineData("""{"_Metadata":{"Code":"de"},"Items":[]}""")]
    public async Task LoadAsync_InvalidReloadPreservesPreviousPack(string json)
    {
        var lang = new Lang(PackPath);
        File.WriteAllText(PackPath, """{"_Metadata":{"Code":"fr"},"Items":{"_OK":"Valider"}}""");
        await lang.LoadAsync();
        File.WriteAllText(PackPath, json);

        await lang.LoadAsync();

        Assert.Equal("fr", lang.Metadata.Code);
        Assert.Equal("Valider", lang[LangId._OK]);
    }


    /// <summary>
    /// Removed translations no longer override the English text after a successful reload.
    /// </summary>
    [Fact]
    public async Task LoadAsync_ReplacesThePreviousTable()
    {
        var lang = new Lang(PackPath);
        File.WriteAllText(PackPath, """{"Items":{"_OK":"Valider"}}""");
        await lang.LoadAsync();
        Assert.Equal("Valider", lang[LangId._OK]);

        File.WriteAllText(PackPath, """{"Items":{"_Save":"Enregistrer"}}""");
        await lang.LoadAsync();

        Assert.Equal("OK", lang[LangId._OK]);
        Assert.Equal("Enregistrer", lang[LangId._Save]);
    }


    /// <summary>
    /// The English template needs every default, with placeholders confined to the exported copy.
    /// </summary>
    [Fact]
    public async Task SaveAsFileAsync_EnglishTemplatePreservesSourceMetadata()
    {
        var english = new Lang { Items = Lang.DefaultLangMap };

        await english.SaveAsFileAsync(PackPath);

        Assert.Equal(new LangMetadata(), english.Metadata);
        Assert.True(Lang.IsPackFileCompatible(PackPath));
        var template = new Lang(PackPath);
        await template.LoadAsync();
        Assert.Equal(new LangMetadata
        {
            EnglishName = "<Your_language_name_in_English>",
            LocalName = "<Local_name_of_your_language>",
            Author = "<Your_name_here>",
        }, template.Metadata);
        Assert.Equal(Lang.DefaultLangMap.Count, template.Items.Count);
        Assert.All(Lang.DefaultLangMap, pair => Assert.Equal(pair.Value, template.Items[pair.Key]));
    }


    /// <summary>
    /// A translation export must preserve the on-disk schema without adding English fallbacks.
    /// </summary>
    [Fact]
    public async Task SaveAsFileAsync_RoundTripsOnlyTranslatedItemsAndMetadata()
    {
        var original = new Lang(Path.Combine(_root.FullName, "input.iglang.json"))
        {
            Metadata = new()
            {
                Code = "vi-VN",
                EnglishName = "Vietnamese",
                LocalName = "Tiếng Việt",
                Author = "Nguyễn",
                MinVersion = 10.5f,
            },
            Items = new Dictionary<LangId, string> { [LangId._Save] = "Lưu\n\"{0}\"" },
        };

        await original.SaveAsFileAsync(PackPath);

        using var doc = JsonDocument.Parse(File.ReadAllText(PackPath));
        var root = doc.RootElement;
        Assert.Equal(2, root.GetPropertyCount());
        Assert.Equal(10.5f, root.GetProperty("_Metadata").GetProperty("MinVersion").GetSingle());
        Assert.Equal("Lưu\n\"{0}\"", root.GetProperty("Items").GetProperty("_Save").GetString());
        var copy = new Lang(PackPath);
        await copy.LoadAsync();
        Assert.Equal(original.Metadata, copy.Metadata);
        Assert.Single(copy.Items);
        Assert.Equal("Lưu\n\"A\"", copy[LangId._Save, "A"]);
        Assert.Equal("Cancel", copy[LangId._Cancel]);
    }
}

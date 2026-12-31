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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Localization;


public sealed class LangTests
{
    private static string BundledFolder => Path.Combine(AppContext.BaseDirectory, "TestData", "_lang");
    public static TheoryData<string> BundledPacks => new(Directory.EnumerateFiles(BundledFolder, "*.iglang.json")
        .Select(path => Path.GetFileName(path)));


    /// <summary>
    /// An empty selection uses English without a translation table.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("English")]
    public void Constructor_UsesBuiltInEnglish(string path)
    {
        var lang = new Lang(path);

        Assert.True(lang.IsBuiltIn);
        Assert.Equal("English", lang.FilePath);
        Assert.Equal("English", lang.FileName);
        Assert.Equal("en-US", lang.Metadata.Code);
        Assert.Equal("English", lang.Metadata.EnglishName);
        Assert.Equal("English", lang.Metadata.LocalName);
        Assert.Equal("Duong Dieu Phap", lang.Metadata.Author);
        Assert.Equal(10, Lang.SPEC_VERSION);
        Assert.Equal(Lang.SPEC_VERSION, lang.Metadata.MinVersion);
        Assert.Empty(lang.Items);
        Assert.Equal("OK", lang[LangId._OK]);
    }


    /// <summary>
    /// Every key needs a unique persisted name and a usable English format string.
    /// </summary>
    [Fact]
    public void English_AllRegisteredKeysRoundTripAndHaveDefaults()
    {
        var lang = new Lang();
        var keys = Enum.GetValues<LangId>();
        Assert.Equal(keys.Length, Lang.KeysMap.Count);
        Assert.Equal(keys.Length, Lang.DefaultLangMap.Count);

        Assert.All(keys, key =>
        {
            var name = Lang.KeysMap[key];
            Assert.Equal(Enum.GetName(key), name);
            Assert.Equal(key, Lang.GetKey(name));
            var text = Lang.DefaultLangMap[key];
            Assert.False(string.IsNullOrWhiteSpace(text), name);
            Assert.Equal(text, lang.Get(name));
            Assert.Equal(text, lang.Get(key));
            _ = CompositeFormat.Parse(text);
        });
    }


    /// <summary>
    /// Translations may reorder arguments but must retain every value supplied by the app.
    /// </summary>
    [Theory]
    [MemberData(nameof(BundledPacks))]
    public async Task BundledPack_LoadsAndPreservesFormatArguments(string fileName)
    {
        var lang = new Lang(Path.Combine(BundledFolder, fileName));
        Assert.True(Lang.IsPackFileCompatible(lang.FilePath));
        await lang.LoadAsync();
        Assert.NotEmpty(lang.Items);

        Assert.All(lang.Items, item =>
        {
            var english = CompositeFormat.Parse(Lang.DefaultLangMap[item.Key]);
            var translation = CompositeFormat.Parse(item.Value);
            Assert.Equal(english.MinimumArgumentCount, translation.MinimumArgumentCount);
            if (english.MinimumArgumentCount == 0) return;

            var args = Enumerable.Range(0, english.MinimumArgumentCount).Select(i => $"<arg{i}>").ToArray();
            var text = lang[item.Key, args];
            Assert.All(args, arg => Assert.Contains(arg, text));
        });
    }


    /// <summary>
    /// Arbitrary labels must not resolve to actions by enum number or bitwise combination.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("_ok")]
    [InlineData(" _OK ")]
    [InlineData("removed_{0}")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("_OK, _Cancel")]
    public void Get_UnknownNamesPreserveTheOriginalLabel(string? label)
    {
        var lang = new Lang();

        Assert.Null(Lang.GetKey(label));
        Assert.Equal(label ?? "", lang.Get(label));
        Assert.Equal(label ?? "", lang[label, 5]);
    }


    /// <summary>
    /// Missing typed keys have no label to display.
    /// </summary>
    [Fact]
    public void Get_MissingIdsReturnEmptyText()
    {
        var lang = new Lang();

        Assert.Empty(lang.Get((LangId?)null));
        Assert.Empty(lang[(LangId?)null, 1]);
        Assert.Empty(lang.Get((LangId)(-1)));
        Assert.Empty(lang[(LangId)int.MaxValue, 1]);
    }


    /// <summary>
    /// Only absent translations fall back to English, including when accessed by name.
    /// </summary>
    [Fact]
    public void Get_PrefersPackValuesAndPreservesIntentionalBlanks()
    {
        var lang = new Lang
        {
            Items = new Dictionary<LangId, string>
            {
                [LangId._Save] = "  保存  ",
                [LangId._OK] = "",
                [LangId.Print_PageOf] = "{1} ページ中 {0} ページ",
            },
        };

        Assert.Equal("  保存  ", lang.Get("_Save"));
        Assert.Equal("", lang[LangId._OK]);
        Assert.Equal("Cancel", lang["_Cancel"]);
        Assert.Equal("{1} ページ中 {0} ページ", lang.Get(LangId.Print_PageOf));
        Assert.Equal("5 ページ中 2 ページ", lang["Print_PageOf", 2, 5]);
        Assert.Equal("5 ページ中 2 ページ", lang[LangId.Print_PageOf, 2, 5]);
        Assert.Equal("Step 2 of 5", lang.Get(LangId.QuickSetup_StepInfo, 2, 5));
    }


    /// <summary>
    /// Formatting uses the caller's culture and preserves literal braces and line breaks.
    /// </summary>
    [Fact]
    public void Get_FormatsNumericAndNullableArguments()
    {
        var lang = new Lang
        {
            Items = new Dictionary<LangId, string> { [LangId.Print_Summary] = "{{{0:F1}}}\r\n{1}" },
        };

        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.Equal("{1,5}\r\n", lang.Get("Print_Summary", 1.5, null));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }


    /// <summary>
    /// A translator's invalid placeholder must not prevent the caller from displaying a message.
    /// </summary>
    [Theory]
    [InlineData("Seite {0")]
    [InlineData("{0} von {2}")]
    public void Get_BrokenTranslationFormatsTheEnglishFallback(string translation)
    {
        var lang = new Lang
        {
            Items = new Dictionary<LangId, string> { [LangId.Print_PageOf] = translation },
        };

        Assert.Equal("2 of 5", lang[LangId.Print_PageOf, 2, 5]);
        Assert.Equal(translation, lang.Get(LangId.Print_PageOf));
    }
}

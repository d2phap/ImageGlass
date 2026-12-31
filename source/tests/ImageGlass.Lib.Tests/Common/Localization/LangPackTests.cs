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
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Localization;


public sealed class LangPackTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ig-lang-packs-");
    private ConfigFolders Folders => new(Path.Combine(_root.FullName, "app"), Path.Combine(_root.FullName, "user"));


    /// <summary>
    /// Remove the temporary app, profile and downloads together.
    /// </summary>
    public void Dispose() => _root.Delete(recursive: true);


    /// <summary>
    /// Keep the file name independent of the display name for sorting and shadowing tests.
    /// </summary>
    private static string WritePack(string directory, string fileName, string localName, int version = 10)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, fileName);
        File.WriteAllText(path, $$$"""
            {"_Metadata":{"LocalName":"{{{localName}}}","MinVersion":{{{version}}}},"Items":{"_OK":"{{{localName}}}"}}
            """);
        return path;
    }


    /// <summary>
    /// Absolute paths and empty selections bypass the configured roots.
    /// </summary>
    [Fact]
    public void ResolveFilePath_ReturnsExplicitSelectionsUnchanged()
    {
        var path = Path.Combine(_root.FullName, "external.iglang.json");
        Assert.Equal(path, Lang.ResolveFilePath(path));
        Assert.Empty(Lang.ResolveFilePath(""));
    }


    /// <summary>
    /// The same stored name works before installation, with an app pack and with a user override.
    /// </summary>
    [Fact]
    public void ResolveFilePath_PrefersAnInstalledUserCopy()
    {
        const string file = "example.iglang.json";
        var bundled = Path.Combine(Folders.App, "_lang", file);
        Assert.Equal(bundled, Lang.ResolveFilePath(Folders, file));
        WritePack(Folders.BuiltInLanguages, file, "Bundled");
        Assert.Equal(bundled, Lang.ResolveFilePath(Folders, file));
        WritePack(Folders.UserLanguages, file, "User");
        Assert.Equal(Path.Combine(Folders.User, "_lang", file), Lang.ResolveFilePath(Folders, file));
    }


    /// <summary>
    /// Built-in English requires no file declaring a version.
    /// </summary>
    [Fact]
    public void IsPackFileCompatible_NoFileAllowsEnglishFallback()
    {
        Assert.True(Lang.IsPackFileCompatible(null));
        Assert.True(Lang.IsPackFileCompatible(""));
        Assert.True(Lang.IsPackFileCompatible(Path.Combine(_root.FullName, "missing.iglang.json")));
    }


    /// <summary>
    /// Only a finite version from the raw metadata can pass the pack version gate.
    /// </summary>
    [Theory]
    [InlineData("10", true)]
    [InlineData("10.5", true)]
    [InlineData("\"10.5\"", true)]
    [InlineData("9.99", false)]
    [InlineData("\"9.3\"", false)]
    [InlineData("\"10,5\"", false)]
    [InlineData("null", false)]
    [InlineData("true", false)]
    [InlineData("\"unknown\"", false)]
    [InlineData("\"NaN\"", false)]
    [InlineData("\"Infinity\"", false)]
    [InlineData("1e500", false)]
    public void IsPackFileCompatible_ReadsInvariantNumberOrString(string version, bool expected)
    {
        var path = Path.Combine(_root.FullName, "version.iglang.json");
        File.WriteAllText(path, $$$"""{"_Metadata":{"MinVersion":{{{version}}}}}""");
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.Equal(expected, Lang.IsPackFileCompatible(path));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }


    /// <summary>
    /// A malformed pack must not inherit the default version of English metadata.
    /// </summary>
    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"Metadata":{"MinVersion":10}}""")]
    [InlineData("""{"_Metadata":null}""")]
    [InlineData("""{"_Metadata":{}}""")]
    [InlineData("""{"_Metadata":{"MinVersion":10,"minVersion":9}}""")]
    [InlineData("""{"_Metadata":{"MinVersion":10},"Items":[]}""")]
    [InlineData("""{"_Metadata":{"MinVersion":10,"Code":42}}""")]
    public void IsPackFileCompatible_RejectsInvalidPack(string json)
    {
        var path = Path.Combine(_root.FullName, "broken.iglang.json");
        File.WriteAllText(path, json);
        Assert.False(Lang.IsPackFileCompatible(path));
    }


    /// <summary>
    /// Discover only top-level packs, sorted by local name after resolving duplicates.
    /// </summary>
    [Fact]
    public async Task LoadAllLanguagePacksAsync_UserCopiesShadowBundledNamesIgnoringCase()
    {
        Assert.Empty(await Lang.LoadAllLanguagePacksAsync(Folders));
        WritePack(Folders.BuiltInLanguages, "A.iglang.json", "Original");
        WritePack(Folders.BuiltInLanguages, "B.iglang.json", "Zebra");
        WritePack(Folders.UserLanguages, "a.iglang.json", "middle");
        WritePack(Folders.UserLanguages, "Z.iglang.json", "Alpha");
        WritePack(Folders.UserLanguages, "wrong.json", "Wrong");
        WritePack(Path.Combine(Folders.UserLanguages, "nested"), "nested.iglang.json", "Nested");
        WritePack(Folders.UserLanguages, "legacy.iglang.json", "Old", 9);
        File.WriteAllText(Path.Combine(Folders.UserLanguages, "bad.iglang.json"), "{");

        var packs = await Lang.LoadAllLanguagePacksAsync(Folders);

        Assert.Equal(new[] { "Alpha", "middle", "Zebra" }, packs.Select(p => p.Metadata.LocalName));
        Assert.All(packs, pack => Assert.True(pack.Items.IsReadOnly));
        Assert.Equal("middle", packs[1][LangId._OK]);
        Assert.Equal(Lang.ResolveFilePath(Folders, packs[1].FileName), packs[1].FilePath);
    }


    /// <summary>
    /// A rejected user pack cannot hide the usable copy offered in the language list.
    /// </summary>
    [Fact]
    public async Task ResolveFilePath_SkipsAnIncompatibleUserOverride()
    {
        const string file = "same.iglang.json";
        var bundled = WritePack(Folders.BuiltInLanguages, file, "Bundled");
        WritePack(Folders.UserLanguages, file, "Old", 9);

        var listed = Assert.Single(await Lang.LoadAllLanguagePacksAsync(Folders));

        Assert.Equal(bundled, listed.FilePath);
        Assert.Equal(listed.FilePath, Lang.ResolveFilePath(Folders, file));
    }


    /// <summary>
    /// Portable mode uses a single language directory for both roots.
    /// </summary>
    [Fact]
    public async Task LoadAllLanguagePacksAsync_PortableModeListsEachPackOnce()
    {
        var portable = new ConfigFolders(_root.FullName, _root.FullName);
        var path = WritePack(portable.UserLanguages, "portable.iglang.json", "Portable");

        var pack = Assert.Single(await Lang.LoadAllLanguagePacksAsync(portable));

        Assert.Equal(path, pack.FilePath);
        Assert.Equal("Portable", pack[LangId._OK]);
    }


    /// <summary>
    /// The first install creates the profile language folder and leaves the download intact.
    /// </summary>
    [Fact]
    public async Task InstallLanguagePacksAsync_CreatesTheUserFolder()
    {
        const string file = "new.iglang.json";
        var path = WritePack(_root.FullName, file, "New");
        Assert.False(Directory.Exists(Folders.User));

        var result = await Lang.InstallLanguagePacksAsync(Folders, [path]);

        Assert.Equal(1, result.InstalledCount);
        Assert.Empty(result.IncompatiblePackNames);
        var installed = Lang.ResolveFilePath(Folders, file);
        Assert.Equal(Path.Combine(Folders.User, "_lang", file), installed);
        Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(installed));
    }


    /// <summary>
    /// A mixed batch updates compatible packs and reports rejected names in input order.
    /// </summary>
    [Fact]
    public async Task InstallLanguagePacksAsync_ReportsOnlyExistingRejectedFiles()
    {
        var source = WritePack(_root.FullName, "vi.iglang.json", "Tiếng Việt");
        var old = WritePack(_root.FullName, "v9.legacy.IGLANG.JSON", "Old", 9);
        var invalid = Path.Combine(_root.FullName, "invalid.json");
        File.WriteAllText(invalid, "not json");
        var existing = WritePack(Folders.UserLanguages, "vi.iglang.json", "Previous");
        var missing = Path.Combine(_root.FullName, "missing.iglang.json");

        var result = await Lang.InstallLanguagePacksAsync(Folders, [old, missing, source, invalid]);

        Assert.Equal(1, result.InstalledCount);
        Assert.Equal(new[] { "v9.legacy", "invalid.json" }, result.IncompatiblePackNames);
        Assert.Equal(existing, Assert.Single(Directory.GetFiles(Folders.UserLanguages)));
        Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(existing));
        Assert.Equal("Tiếng Việt", Assert.Single(await Lang.LoadAllLanguagePacksAsync(Folders))[LangId._OK]);
    }


    /// <summary>
    /// A bad download must not replace a working translation even if the version looks current.
    /// </summary>
    [Theory]
    [InlineData("""{"_Metadata":{"MinVersion":"NaN"}}""")]
    [InlineData("""{"_Metadata":{"MinVersion":10},"Items":null}""")]
    [InlineData("""{"_Metadata":{"MinVersion":10,"LocalName":false}}""")]
    public async Task InstallLanguagePacksAsync_RejectsUnreadableReplacements(string json)
    {
        const string file = "fr.iglang.json";
        var existing = WritePack(Folders.UserLanguages, file, "Français");
        var before = File.ReadAllBytes(existing);
        var source = Path.Combine(_root.FullName, file);
        File.WriteAllText(source, json);

        var result = await Lang.InstallLanguagePacksAsync(Folders, [source]);

        Assert.Equal(0, result.InstalledCount);
        Assert.Equal(new[] { "fr" }, result.IncompatiblePackNames);
        Assert.Equal(before, File.ReadAllBytes(existing));
    }


    /// <summary>
    /// A failed copy must not count as installed or stop the rest of the batch.
    /// </summary>
    [Fact]
    public async Task InstallLanguagePacksAsync_ContinuesAfterCopyFailure()
    {
        var blocked = WritePack(_root.FullName, "blocked.iglang.json", "Blocked");
        Directory.CreateDirectory(Path.Combine(Folders.UserLanguages, Path.GetFileName(blocked)));
        var valid = WritePack(_root.FullName, "valid.iglang.json", "Valid");

        var result = await Lang.InstallLanguagePacksAsync(Folders, [blocked, valid]);

        Assert.Equal(1, result.InstalledCount);
        Assert.Empty(result.IncompatiblePackNames);
        Assert.True(File.Exists(Path.Combine(Folders.UserLanguages, "valid.iglang.json")));
    }
}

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
using ImageGlass.Common.AppThemes;
using ImageGlass.Common.Localization;
using ImageGlass.Common.Types;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Settings;


public sealed class ConfigResourceTests : SettingsTestBase
{
    /// <summary>
    /// Write the minimal theme fields used by discovery and background selection.
    /// </summary>
    private static string WriteTheme(string root, string folder, string name, string background)
    {
        var path = Directory.CreateDirectory(Path.Combine(root, folder)).FullName;
        File.WriteAllText(Path.Combine(path, IgTheme.CONFIG_FILE), $$$"""
            {"Info":{"Name":"{{{name}}}"},"Colors":{"BgColor":"{{{background}}}"}}
            """);
        return path;
    }


    /// <summary>
    /// Missing, invalid and shadowed packs stay out of the sorted list.
    /// </summary>
    [Fact]
    public async Task LoadAllThemePacksAsync_PrefersUserCopiesAndSortsByDisplayName()
    {
        Assert.Empty(await Config.LoadAllThemePacksAsync(Folders));
        WriteTheme(Folders.BuiltInThemes, "A", "Original", "#010203");
        WriteTheme(Folders.BuiltInThemes, "B", "Zebra", "#030405");
        var user = WriteTheme(Folders.UserThemes, "a", "Custom", "#040506");
        var invalid = Directory.CreateDirectory(Path.Combine(Folders.UserThemes, "bad"));
        File.WriteAllText(Path.Combine(invalid.FullName, IgTheme.CONFIG_FILE), "{");

        var packs = await Config.LoadAllThemePacksAsync(Folders);

        Assert.Equal(new[] { "Custom", "Zebra" }, packs.Select(p => p.Info.Name));
        Assert.Equal(user, packs[0].FolderPath);
    }


    /// <summary>
    /// Theme switches follow a previous theme color but respect a user-selected background.
    /// </summary>
    [Theory]
    [InlineData(null, false, "#102030")]
    [InlineData("  ", false, "#102030")]
    [InlineData("#ffffff", false, "#102030")]
    [InlineData("#ff0000", false, "#ff0000")]
    [InlineData("#ff0000", true, "#102030")]
    public async Task LoadCurrentThemeAsync_HonorsStoredBackground(string? stored, bool force, string expected)
    {
        Core.SetTheme(new IgTheme());
        var config = new Config { DarkTheme = "Night", LightTheme = "Day" };
        WriteTheme(Folders.BuiltInThemes, "Day", "Day", "#ffffff");
        WriteTheme(Folders.BuiltInThemes, "Night", "Base", "#010101");
        var custom = WriteTheme(Folders.UserThemes, "Night", "Custom", "#102030");
        if (stored is not null) config.BackgroundColor = stored;

        Assert.True(await config.LoadCurrentThemeAsync(Folders, true, true, true, force));
        Assert.Equal(custom, Core.Theme.FolderPath);
        Assert.Equal(expected, config.BackgroundColor);
        Assert.False(await config.LoadCurrentThemeAsync(Folders, true, true, true, force));
    }


    /// <summary>
    /// An empty theme name selects the bundled default without consulting other user packs.
    /// </summary>
    [Fact]
    public async Task LoadCurrentThemeAsync_EmptyNameUsesTheDefault()
    {
        Core.SetTheme(new IgTheme());
        WriteTheme(Folders.BuiltInThemes, Const.DEFAULT_THEME, "Default", "#000000");
        var config = new Config { DarkTheme = "" };
        Assert.True(await config.LoadCurrentThemeAsync(Folders, true, false, true, false));
        Assert.Equal(Const.DEFAULT_THEME, config.DarkTheme);
        Assert.True(Core.Theme.IsValid);
    }


    /// <summary>
    /// Switching OS modes follows the active pack even if its saved folder no longer exists.
    /// </summary>
    [Fact]
    public async Task LoadCurrentThemeAsync_FollowsTheActivePackAcrossModes()
    {
        Core.SetTheme(new IgTheme());
        WriteTheme(Folders.BuiltInThemes, "Day", "Day", "#eeeeee");
        WriteTheme(Folders.BuiltInThemes, "Night", "Night", "#111111");
        var config = new Config { LightTheme = "Day", DarkTheme = "Night" };

        Assert.True(await config.LoadCurrentThemeAsync(Folders, false, false, true, false));
        Assert.Equal("#eeeeee", config.BackgroundColor);
        config.LightTheme = "Missing";
        Assert.True(await config.LoadCurrentThemeAsync(Folders, true, false, true, false));
        Assert.Equal("#111111", config.BackgroundColor);
    }


    /// <summary>
    /// A strict lookup reports the requested pack, while fallback records the pack actually loaded.
    /// </summary>
    [Fact]
    public async Task LoadCurrentThemeAsync_HandlesUnavailablePacks()
    {
        Core.SetTheme(new IgTheme());
        var config = new Config { LightTheme = "Missing" };
        WriteTheme(Folders.BuiltInThemes, Const.DEFAULT_THEME, "Fallback", "#102030");
        var error = await Assert.ThrowsAsync<ArgumentException>(() =>
            config.LoadCurrentThemeAsync(Folders, false, false, true, false));
        Assert.Contains("Missing", error.Message);
        Assert.Equal("Missing", config.LightTheme);

        Assert.True(await config.LoadCurrentThemeAsync(Folders, false, true, true, false));
        Assert.Equal(Const.DEFAULT_THEME, config.LightTheme);
        Assert.Equal("Fallback", Core.Theme.Info.Name);
        Assert.True(Core.Theme.IsValid);
    }


    /// <summary>
    /// Removing a user pack affects only that folder, and built-in packs are recognized separately.
    /// </summary>
    [Fact]
    public async Task UninstallThemePack_RemovesOnlyTheSelectedUserPack()
    {
        var builtIn = new IgTheme { FolderPath = BHelper.BaseDir(Dir.Themes, Const.DEFAULT_THEME) };
        Assert.True(Config.IsBuiltInThemePack(builtIn));
        Assert.False(Config.UninstallThemePack(new IgTheme()));

        var path = WriteTheme(Folders.UserThemes, "Night", "Night", "#000000");
        var other = WriteTheme(Folders.UserThemes, "Day", "Day", "#ffffff");
        var theme = await new IgTheme().LoadAsync(path);
        Assert.False(Config.IsBuiltInThemePack(theme));
        Assert.True(Config.UninstallThemePack(theme));
        Assert.False(Directory.Exists(path));
        Assert.True(Directory.Exists(other));
        Assert.False(Config.UninstallThemePack(theme));
    }


    /// <summary>
    /// An incompatible or broken translation falls back to the built-in English strings.
    /// </summary>
    [Theory]
    [InlineData("9.0", false)]
    [InlineData("10", true)]
    [InlineData("\"10.0\"", true)]
    [InlineData("null", false)]
    public async Task LoadCurrentLanguageAsync_NormalizesTheSelectedPack(string minVersion, bool compatible)
    {
        const string file = "sample.iglang.json";
        var path = Path.Combine(Folders.User, file);
        File.WriteAllText(path, $$$"""
            {"_Metadata":{"Code":"fr","MinVersion":{{{minVersion}}}},"Items":{"_OK":"Valider"}}
            """);
        Core.Config.Language = path;

        await Core.Config.LoadCurrentLanguageAsync();

        Assert.Equal(compatible ? file : "English", Core.Config.Language);
        Assert.Equal(Core.Lang.FileName, Core.Config.Language);
        Assert.Equal(compatible ? "Valider" : "OK", Core.Lang[LangId._OK]);
    }


    /// <summary>
    /// A vertical toolbar is unsupported, but either gallery orientation is valid.
    /// </summary>
    [Theory]
    [InlineData(LayoutPosition.Top, LayoutPosition.Top)]
    [InlineData(LayoutPosition.Bottom, LayoutPosition.Bottom)]
    [InlineData(LayoutPosition.Left, LayoutPosition.Top)]
    [InlineData(LayoutPosition.Right, LayoutPosition.Top)]
    public void GetControlLayout_UsesSupportedPositions(LayoutPosition requested, LayoutPosition toolbar)
    {
        Assert.Equal(LayoutPosition.Top, Config.GetControlLayout(LayoutControl.Toolbar));
        Assert.Equal(LayoutPosition.Bottom, Config.GetControlLayout(LayoutControl.Gallery));
        Core.Config.Layout = new() { [LayoutControl.Toolbar] = requested, [LayoutControl.Gallery] = requested };
        Assert.Equal(toolbar, Config.GetControlLayout(LayoutControl.Toolbar));
        Assert.Equal(requested, Config.GetControlLayout(LayoutControl.Gallery));
        Assert.Equal(requested, Core.Config.Layout[LayoutControl.Toolbar]);
    }
}

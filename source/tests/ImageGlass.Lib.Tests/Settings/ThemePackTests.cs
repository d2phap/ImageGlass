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
using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Settings;


public sealed class ThemePackTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ig-themes-");


    /// <summary>
    /// Removes the test profile and its archives.
    /// </summary>
    public void Dispose() => _root.Delete(recursive: true);


    /// <summary>
    /// Creates a minimal pack at the archive root or inside one folder.
    /// </summary>
    private string CreatePack(string name, string prefix = "", string manifest = "{}")
    {
        var path = Path.Combine(_root.FullName, name + ".igtheme.zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using var writer = new StreamWriter(archive.CreateEntry(prefix + "igtheme.json").Open());
        writer.Write(manifest);
        return path;
    }


    /// <summary>
    /// Mixed batches skip missing files, report invalid packs by name and keep valid installs.
    /// </summary>
    [Fact]
    public async Task InstallThemePacksAsync_ReportsFailuresWithoutStoppingTheBatch()
    {
        var root = Path.Combine(_root.FullName, "_themes");
        var result = await Config.InstallThemePacksAsync([
            CreatePack("Old", manifest: """{"_Metadata":{"Version":9}}"""),
            Path.Combine(_root.FullName, "missing.igtheme.zip"),
            CreatePack("Day"), CreatePack("Broken", manifest: "{"),
            CreatePack("Nested", "first/second/"), CreatePack("Night", "Dark/"),
        ], root);

        Assert.Equal(2, result.InstalledCount);
        Assert.Equal(new[] { "Old", "Broken", "Nested" }, result.IncompatiblePackNames);
        Assert.True(File.Exists(Path.Combine(root, "Day", "igtheme.json")));
        Assert.True(File.Exists(Path.Combine(root, "Dark", "igtheme.json")));
        Assert.Equal(2, Directory.GetFileSystemEntries(root).Length);
    }


    /// <summary>
    /// Removing the package suffix must never select the profile or the themes directory.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("...")]
    [InlineData(".. ")]
    [InlineData("Kobe.")]
    [InlineData("Kobe ")]
    public void InstallOneThemePack_RejectsUnsafeNames(string name)
    {
        var profile = _root.CreateSubdirectory("profile");
        var themes = profile.CreateSubdirectory("_themes");
        var config = Path.Combine(profile.FullName, "igconfig.json");
        var admin = Path.Combine(profile.FullName, "igconfig.admin.json");
        var plugin = Path.Combine(profile.CreateSubdirectory("_plugins").FullName, "igplugin.json");
        var existing = Path.Combine(themes.CreateSubdirectory("Kobe").FullName, "igtheme.json");
        File.WriteAllText(config, "settings");
        File.WriteAllText(admin, "policy");
        File.WriteAllText(plugin, "plugin");
        File.WriteAllText(existing, "original");

        Assert.False(Config.InstallOneThemePack(CreatePack(name), themes.FullName));
        Assert.Equal("settings", File.ReadAllText(config));
        Assert.Equal("policy", File.ReadAllText(admin));
        Assert.Equal("plugin", File.ReadAllText(plugin));
        Assert.Equal("original", File.ReadAllText(existing));
        Assert.Single(themes.EnumerateDirectories());
    }


    /// <summary>
    /// An invalid archive must not disturb the existing pack or leave a staged theme.
    /// </summary>
    [Fact]
    public void InstallOneThemePack_RejectsArchiveTraversal()
    {
        var themes = _root.CreateSubdirectory("_themes");
        var existing = Path.Combine(themes.CreateSubdirectory("Night").FullName, "igtheme.json");
        File.WriteAllText(existing, "original");

        Assert.False(Config.InstallOneThemePack(CreatePack("Night", "../"), themes.FullName));

        Assert.Equal("original", File.ReadAllText(existing));
        Assert.Single(themes.EnumerateFileSystemInfos());
    }


    /// <summary>
    /// Root and wrapped packs replace just the matching theme.
    /// </summary>
    [Theory]
    [InlineData("Night Sky", "")]
    [InlineData("Downloaded", "Night Sky/")]
    public void InstallOneThemePack_ReplacesOneFolder(string name, string prefix)
    {
        var themes = _root.CreateSubdirectory("_themes");
        var existing = themes.CreateSubdirectory("Night Sky");
        var other = themes.CreateSubdirectory("Night");
        var old = Path.Combine(existing.FullName, "old.svg");
        File.WriteAllText(old, "old");

        Assert.True(Config.InstallOneThemePack(CreatePack(name, prefix), themes.FullName + Path.DirectorySeparatorChar));
        Assert.True(Directory.Exists(other.FullName));
        Assert.False(File.Exists(old));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(existing.FullName, "igtheme.json")));
        Assert.Empty(themes.EnumerateDirectories(".ig_theme_*"));
    }
}

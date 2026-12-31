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
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Settings;


[CollectionDefinition(DisableParallelization = true)]
public sealed class ConfigPersistenceCollection;


[Collection<ConfigPersistenceCollection>]
public sealed class ConfigPersistenceTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("ig-config-");
    private string ConfigPath => Path.Combine(_dir.FullName, Config.CONFIG_USER);

    public void Dispose() => _dir.Delete(recursive: true);


    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StartupCliOverrideDoesNotPersist(bool original)
    {
        File.WriteAllText(ConfigPath, $$"""{"ShowToolbar":{{original.ToString().ToLowerInvariant()}},"ShowGallery":true}""");
        var config = Config.Load(ConfigPath, [$"-p:showtoolbar={(!original).ToString().ToLowerInvariant()}"]);

        Assert.Equal(!original, config.ShowToolbar);
        config.ShowGallery = false;

        Assert.True(await config.SaveAsync(ConfigPath), Config.SavingException?.ToString());
        Assert.Equal(!original, config.ShowToolbar);

        var reloaded = Config.Load(ConfigPath);
        Assert.Equal(original, reloaded.ShowToolbar);
        Assert.False(reloaded.ShowGallery);
    }


    [Fact]
    public async Task StartupCliOverrideDoesNotPersistWhenSettingIsAbsent()
    {
        File.WriteAllText(ConfigPath, "{}");
        var config = Config.Load(ConfigPath, ["-p:ShowToolbar=false"]);
        Assert.False(config.ShowToolbar);

        Assert.True(await config.SaveAsync(ConfigPath), Config.SavingException?.ToString());
        Assert.True(Config.Load(ConfigPath).ShowToolbar);
    }


    [Fact]
    public async Task ForwardedCliOverridesRememberTheOriginalSetting()
    {
        File.WriteAllText(ConfigPath, """{"ShowToolbar":true,"ThumbnailSize":120}""");
        var config = Config.Load(ConfigPath);
        Config.ApplyCliOverrides(config, ["-p:ShowToolbar=false", "-p:ThumbnailSize=160"]);
        Assert.False(config.ShowToolbar);
        Assert.Equal(160u, config.ThumbnailSize);

        Config.ApplyCliOverrides(config, ["-p:thumbnailSize=200"]);
        Assert.Equal(200u, config.ThumbnailSize);
        config.ShowGallery = false;

        Assert.True(await config.SaveAsync(ConfigPath), Config.SavingException?.ToString());
        var reloaded = Config.Load(ConfigPath);
        Assert.True(reloaded.ShowToolbar);
        Assert.Equal(120u, reloaded.ThumbnailSize);
        Assert.False(reloaded.ShowGallery);
    }


    [Fact]
    public async Task OrdinarySettingsStillPersist()
    {
        var config = Config.Load(ConfigPath);
        config.ShowToolbar = false;
        config.ThumbnailSize = 160;

        Assert.True(await config.SaveAsync(ConfigPath), Config.SavingException?.ToString());
        var reloaded = Config.Load(ConfigPath);
        Assert.False(reloaded.ShowToolbar);
        Assert.Equal(160u, reloaded.ThumbnailSize);
    }
}

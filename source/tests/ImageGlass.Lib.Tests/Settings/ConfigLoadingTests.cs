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
using ImageGlass.Common.Types;
using ImageGlass.Tools;
using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Settings;


public sealed class ConfigLoadingTests : SettingsTestBase
{
    /// <summary>
    /// Without a profile the app seeds its tools but does not create a user file until save.
    /// </summary>
    [Fact]
    public void Load_MissingProfileUsesDefaults()
    {
        var config = Load();

        Assert.Null(Config.LoadingException);
        Assert.Null(Config.IncompatibleUserConfigPath);
        Assert.False(File.Exists(UserFile));
        Assert.True(config.ShowToolbar);
        Assert.Empty(Config.AdminLockedConfigs);
        Assert.Empty(Config.LockedFeatures);
        Assert.Contains(config.Tools, t => t.ToolId == PredefinedExternalTools.EXIFGLASS_ID);
    }


    /// <summary>
    /// Each layer wins per key, and the winning dictionary replaces the whole previous dictionary.
    /// </summary>
    [Fact]
    public void Load_MergesLayersByPriorityAndIgnoresCase()
    {
        Core.AppLicense = new();
        File.WriteAllText(DefaultFile, """
            {"ShowToolbar":false,"Language":"default","Layout":{"Toolbar":"Bottom","Gallery":"Right"},
             "panSpeed":10,"ThumbnailSize":20}
            """);
        File.WriteAllText(UserFile, """
            { /* user settings */ "LANGUAGE":"user","layout":{"Gallery":"Left"},
              "PanSpeed":20,"ThumbnailSize":40, }
            """);
        File.WriteAllText(AdminFile, """{"thumbnailsize":80}""");

        var config = Load("-p:PANSPEED=30", "-p:ThumbnailSize=60");

        Assert.Null(Config.LoadingException);
        Assert.False(config.ShowToolbar);
        Assert.Equal("user", config.Language);
        Assert.Equal(LayoutPosition.Left, Assert.Single(config.Layout).Value);
        Assert.Equal(30d, config.PanSpeed);
        Assert.Equal(80u, config.ThumbnailSize);
        Assert.True(config.ShowGallery);
        Assert.Equal(ConfigId.ThumbnailSize, Assert.Single(Config.AdminLockedConfigs));
    }


    /// <summary>
    /// Deployment templates are resolved independently and never combined with their profile copies.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Load_PrefersInstallationTemplatesAndFallsBackToProfile(bool installed)
    {
        Core.AppLicense = new();
        File.WriteAllText(Path.Combine(Folders.User, Config.CONFIG_DEFAULT), """{"ShowAppIcon":false}""");
        File.WriteAllText(Path.Combine(Folders.User, Config.CONFIG_ADMIN), """{"ShowToolbar":false}""");
        if (installed)
        {
            File.WriteAllText(DefaultFile, """{"Language":"template"}""");
            File.WriteAllText(AdminFile, """{"ShowGallery":false}""");
        }

        var config = Load();

        Assert.Equal(installed ? "template" : "English", config.Language);
        Assert.Equal(installed, config.ShowAppIcon);
        Assert.Equal(installed, config.ShowToolbar);
        Assert.Equal(!installed, config.ShowGallery);
        Assert.Equal(installed ? ConfigId.ShowGallery : ConfigId.ShowToolbar, Assert.Single(Config.AdminLockedConfigs));
    }


    /// <summary>
    /// Losing access to templates must clear previous locks without disabling user or CLI settings.
    /// </summary>
    [Fact]
    public void Load_ClassicIgnoresTemplatesAndClearsPreviousPolicies()
    {
        File.WriteAllText(DefaultFile, """{"ShowToolbar":false}""");
        File.WriteAllText(UserFile, """{"Language":"Dutch","PanSpeed":45}""");
        File.WriteAllText(AdminFile, """{"PanSpeed":12,"LockedFeatures":["OpenFile"]}""");
        Core.AppLicense = new();
        Assert.Equal(12d, Load().PanSpeed);
        Assert.True(Config.IsConfigLocked(ConfigId.PanSpeed));

        Core.AppLicense = null;
        var config = Load("-p:PanSpeed=80");

        Assert.True(config.ShowToolbar);
        Assert.Equal("Dutch", config.Language);
        Assert.Equal(80d, config.PanSpeed);
        Assert.Empty(Config.AdminLockedConfigs);
        Assert.Empty(Config.LockedFeatures);
    }


    /// <summary>
    /// An unreadable profile must not disable independent administrative locks.
    /// </summary>
    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("""{"ThumbnailSize":-2}""")]
    public void Load_InvalidProfilePreservesPoliciesAndRecoversOnRetry(string invalid)
    {
        Core.AppLicense = new();
        File.WriteAllText(AdminFile, """
            {"_Metadata":{"Version":10},"ShowToolbar":false,"unknown":1,"999999":false,"ShowToolbar,ShowGallery":false,
             "lockedfeatures":["  Print ","PRINT","",null,42,"Copy"]}
            """);
        File.WriteAllText(UserFile, invalid);

        var fallback = Load();

        Assert.NotNull(Config.LoadingException);
        Assert.Equal(invalid, File.ReadAllText(UserFile));
        Assert.Equal(ConfigId.ShowToolbar, Assert.Single(Config.AdminLockedConfigs));
        Assert.True(Config.LockedFeatures.SetEquals(["print", "copy"]));
        Assert.Equal("English", fallback.Language);

        File.WriteAllText(UserFile, """{"Language":"restored"}""");
        Assert.Equal("restored", Load().Language);
        Assert.Null(Config.LoadingException);
    }


    /// <summary>
    /// A broken administrative file cannot carry its previous locks into the next load.
    /// </summary>
    [Fact]
    public void Load_BrokenAdminTemplateClearsBothLockSets()
    {
        Core.AppLicense = new();
        File.WriteAllText(AdminFile, """{"ShowGallery":false,"LockedFeatures":["Print"]}""");
        Assert.False(Load().ShowGallery);

        File.WriteAllText(AdminFile, "{");
        _ = Load();
        Assert.NotNull(Config.LoadingException);
        Assert.Empty(Config.AdminLockedConfigs);
        Assert.Empty(Config.LockedFeatures);
    }


    /// <summary>
    /// Old layers are ignored individually. Only an old user file warrants a reset warning.
    /// </summary>
    [Fact]
    public void Load_IncompatibleLayersAreSkippedWithoutOverwritingTheOriginal()
    {
        Core.AppLicense = new();
        const string old = """{"_metadata":{"vErSiOn":9},"ShowGallery":false,"LockedFeatures":["Print"]}""";
        File.WriteAllText(DefaultFile, old);
        File.WriteAllText(UserFile, old);
        File.WriteAllText(AdminFile, old);

        var config = Load("-p:Language=French");

        Assert.True(config.ShowGallery);
        Assert.Equal("French", config.Language);
        Assert.Equal(UserFile, Config.IncompatibleUserConfigPath);
        Assert.Equal(old, File.ReadAllText(UserFile));
        Assert.Empty(Config.AdminLockedConfigs);
        Assert.Empty(Config.LockedFeatures);
        File.WriteAllText(UserFile, """{"Language":"Italian"}""");
        Assert.Equal("Italian", Load().Language);
        Assert.Null(Config.IncompatibleUserConfigPath);
    }


    /// <summary>
    /// Hand-written and newer profiles keep their settings and use the current spec when saved.
    /// </summary>
    [Theory]
    [InlineData("{}")]
    [InlineData("""{"Version":10}""")]
    [InlineData("""{"Version":11}""")]
    [InlineData("""{"Version":"unknown"}""")]
    [InlineData("null")]
    public void Load_HandlesMissingOrUnreadableVersion(string metadata)
    {
        File.WriteAllText(UserFile, $$"""{"_Metadata":{{metadata}},"Language":"French"}""");

        var config = Load();

        Assert.Null(Config.LoadingException);
        Assert.Null(Config.IncompatibleUserConfigPath);
        Assert.Equal("French", config.Language);
        Assert.Equal(Config.SPEC_VERSION, config._Metadata.Version);
    }


    /// <summary>
    /// Loading restores tone mapping before the tool opens and preserves customized predefined tools.
    /// </summary>
    [Fact]
    public void Load_RestoresToolStateWithoutDuplicatingDefinitions()
    {
        File.WriteAllText(UserFile, """
            {"Tools":[{"ToolId":"tool_exifglass","Executable":"custom-editor"}],
             "ToolSettings":{"Tool_HdrToneMapper":{"Exposure":1.25,"ReferenceWhiteNits":320}}}
            """);
        var config = Load();

        Assert.Equal("custom-editor", Assert.Single(config.Tools).Executable);
        Assert.Equal(1.25, Core.HdrToneMappingConfig.Exposure);
        Assert.Equal(320, Core.HdrToneMappingConfig.ReferenceWhiteNits);
    }


    /// <summary>
    /// An explicit empty admin list must stay empty even when predefined tools are available.
    /// </summary>
    [Fact]
    public void Load_LockedToolsAreNeverSeeded()
    {
        Core.AppLicense = new();
        File.WriteAllText(AdminFile, """{"Tools":[]}""");
        var config = Load();

        Assert.True(Config.IsConfigLocked(ConfigId.Tools));
        Assert.Empty(config.Tools);
    }


    /// <summary>
    /// Save the effective profile without changing templates or persisting transient slideshow state.
    /// </summary>
    [Fact]
    public async Task SaveAsync_RoundTripsOnlyThroughTheUserFile()
    {
        Core.AppLicense = new();
        const string template = """{"ShowToolbar":false}""";
        const string policy = """{"ShowGallery":false}""";
        File.WriteAllText(DefaultFile, template);
        File.WriteAllText(AdminFile, policy);
        File.WriteAllText(UserFile, """{"Language":"old","ObsoleteSetting":42}""");
        var config = Load();
        config.Language = "日本語";
        config.EnableSlideshow = true;
        config.ZoomLevels = [0.125, 1, 2.5];
        config.MainWindowBounds = new(-12.5, 20, 850, 600);
        config.FileFormats = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".abc" };
        config.ToolSettings = new() { ["tool"] = JsonElement.Parse("[1,2]") };

        Assert.True(await config.SaveAsync(Folders));
        Assert.Null(Config.SavingException);
        Assert.Equal(template, File.ReadAllText(DefaultFile));
        Assert.Equal(policy, File.ReadAllText(AdminFile));
        Assert.Equal(UserFile, Assert.Single(Directory.GetFiles(Folders.User)));
        using var doc = JsonDocument.Parse(File.ReadAllText(UserFile));
        var root = doc.RootElement;
        Assert.False(root.TryGetProperty("EnableSlideshow", out _));
        Assert.False(root.TryGetProperty("ObsoleteSetting", out _));
        Assert.Equal(Config.SPEC_VERSION, root.GetProperty("_Metadata").GetProperty("Version").GetSingle());
        Assert.False(root.GetProperty("ShowToolbar").GetBoolean());
        Assert.False(root.GetProperty("ShowGallery").GetBoolean());

        var restored = Load();
        Assert.Null(Config.LoadingException);
        Assert.False(restored.EnableSlideshow);
        Assert.Equal(config.Language, restored.Language);
        Assert.Equal(config.MainWindowBounds, restored.MainWindowBounds);
        Assert.Equal(config.ZoomLevels, restored.ZoomLevels);
        Assert.Contains(".ABC", restored.FileFormats);
        Assert.Equal(2, restored.ToolSettings["tool"][1].GetInt32());
        Assert.Single(restored.Tools, t => t.ToolId == PredefinedExternalTools.EXIFGLASS_ID);
    }


    /// <summary>
    /// In portable mode the template and user paths share a directory but keep distinct filenames.
    /// </summary>
    [Fact]
    public async Task Load_PortableProfileLeavesTemplatesIntact()
    {
        Core.AppLicense = new();
        var portable = new ConfigFolders(Folders.App, Folders.App);
        File.WriteAllText(DefaultFile, """{"Language":"French"}""");
        File.WriteAllText(AdminFile, """{"ShowToolbar":false}""");
        var config = Config.Load(portable, Config.CONFIG_USER);
        Assert.Equal("French", config.Language);
        Assert.False(config.ShowToolbar);
        config.Language = "Portuguese";

        Assert.True(await config.SaveAsync(portable));
        Assert.False(File.Exists(UserFile));
        Assert.Equal("Portuguese", Config.Load(portable, Config.CONFIG_USER).Language);
        Assert.Equal("""{"Language":"French"}""", File.ReadAllText(DefaultFile));
        Assert.Equal("""{"ShowToolbar":false}""", File.ReadAllText(AdminFile));
    }


    /// <summary>
    /// A tool with an unserializable value must not damage an existing settings file.
    /// </summary>
    [Fact]
    public async Task SaveAsync_SerializationFailurePreservesTheOriginalProfile()
    {
        const string original = """{"Language":"French"}""";
        File.WriteAllText(UserFile, original);
        var config = Load();
        config.ToolSettings = new() { ["missing"] = default };

        Assert.False(await config.SaveAsync(Folders));
        Assert.NotNull(Config.SavingException);
        Assert.Equal(original, File.ReadAllText(UserFile));
        config.ToolSettings = new();
        Assert.True(await config.SaveAsync(Folders));
        Assert.Null(Config.SavingException);
    }


    /// <summary>
    /// A failed write must be reported and the next successful save must clear the diagnostic.
    /// </summary>
    [Fact]
    public async Task SaveAsync_ReportsFailureAndAllowsRetry()
    {
        Directory.CreateDirectory(UserFile);
        var config = new Config { Language = "French" };
        Assert.False(await config.SaveAsync(Folders));
        Assert.NotNull(Config.SavingException);
        Assert.True(Directory.Exists(UserFile));

        Directory.Delete(UserFile);
        Assert.True(await config.SaveAsync(Folders));
        Assert.Null(Config.SavingException);
        Assert.Equal("French", Load().Language);
    }
}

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
using Avalonia;
using ImageGlass.Common;
using ImageGlass.Common.Types;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Xunit;

namespace ImageGlass.Lib.Tests.Settings;


public sealed class ConfigOverrideTests : SettingsTestBase
{
    /// <summary>
    /// Forwarded arguments use the first equals sign, ignore malformed switches and prefer the final value.
    /// </summary>
    [Fact]
    public void ApplyCliOverrides_ParsesStringsAndTypedValues()
    {
        var config = new Config();
        Config.ApplyCliOverrides(config, [
            "photo.png", "-p:", "-p:=false", "-p: =bad", "-p:ShowGallery", "--Language=wrong",
            "-p:Language=first", "-P: LANGUAGE = A=B ", "-p:ShowToolbar=false", "-p:PanSpeed=12.5",
            "-p:Layout={\"Gallery\":\"Right\"}", "-p:ImageInfoTags=Name;Zoom", "-p:ZoomLevels=12.5;50",
            "-p:ImageLoadingOrderType=Desc", "-p:ColorProfile=\"custom profile\"",
        ]);

        Assert.Equal("A=B", config.Language);
        Assert.True(config.ShowGallery);
        Assert.False(config.ShowToolbar);
        Assert.Equal(12.5, config.PanSpeed);
        Assert.Equal(LayoutPosition.Right, config.Layout[LayoutControl.Gallery]);
        Assert.Equal(new[] { "Name", "Zoom" }, config.ImageInfoTags);
        Assert.Equal(new[] { 0.125, 0.5 }, config.ZoomLevels);
        Assert.Equal(ImageOrderType.Desc, config.ImageLoadingOrderType);
        Assert.Equal("custom profile", config.ColorProfile);
    }


    /// <summary>
    /// Forwarding one switch must not replace unrelated live collections or materialize defaults.
    /// </summary>
    [Fact]
    public void ApplyCliOverrides_UpdatesOnlyNamedSettings()
    {
        var config = new Config { ImageInfoTags = ["Name"], Language = "English" };
        var tags = config.ImageInfoTags;
        var changed = new List<string?>();
        config.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Config.ApplyCliOverrides(config, null);
        Config.ApplyCliOverrides(config, ["-p:Missing=42"]);
        Config.ApplyCliOverrides(config, ["-p:Language=French"]);

        Assert.Equal("French", config.Language);
        Assert.Same(tags, config.ImageInfoTags);
        Assert.False(config.HasValue(ConfigId.AutoUpdate));
        Assert.Equal("Language", Assert.Single(changed));
    }


    /// <summary>
    /// A bad forwarded value must leave all settings untouched.
    /// </summary>
    [Fact]
    public void ApplyCliOverrides_DoesNotPartiallyCommitInvalidBatch()
    {
        var config = new Config { Language = "English" };
        Config.ApplyCliOverrides(config, ["-p:Language=French", "-p:ThumbnailSize=-1"]);
        Assert.Equal("English", config.Language);
        Assert.False(config.HasValue(ConfigId.ThumbnailSize));
    }


    /// <summary>
    /// Tool commands, plugin trust and external SVG access can only be configured on disk.
    /// </summary>
    [Fact]
    public void Overrides_RespectFileOnlyKeysAtStartupAndRuntime()
    {
        File.WriteAllText(UserFile, """
            {"Tools":[{"ToolId":"custom","Executable":"existing"}],
             "PluginTrust":{"codec":{"Enabled":true,"Hash":"original"}},"EnableSvgExternalResources":true}
            """);
        string[] args = ["-p:tOOLS=[]", "-p:PLUGINtrust={}", "-p:EnableSvgExternalResources=false", "-p:PanSpeed=77"];
        var config = Load(args);
        Assert.Equal(77d, config.PanSpeed);
        Assert.Contains(config.Tools, t => t.ToolId == "custom" && t.Executable == "existing");
        Assert.Equal("original", config.PluginTrust["codec"].Hash);
        Assert.True(config.EnableSvgExternalResources);

        Config.ApplyCliOverrides(config, args);
        var ids = Config.ApplyJsonOverrides(config, """
            {"TOOLS":[],"plugintrust":{},"enableSvgExternalResources":false,"ShowToolbar":false}
            """);
        Assert.Equal(ConfigId.ShowToolbar, Assert.Single(ids));
        Assert.False(config.ShowToolbar);
        Assert.Contains(config.Tools, t => t.ToolId == "custom");
        Assert.True(config.PluginTrust["codec"].Enabled);
        Assert.True(config.EnableSvgExternalResources);
    }


    /// <summary>
    /// File-based locks outrank both forwarded arguments and runtime actions.
    /// </summary>
    [Fact]
    public void Overrides_RespectAdminLocksAndApplyOtherKeys()
    {
        Core.AppLicense = new();
        File.WriteAllText(AdminFile, """{"language":"locked","ShowToolbar":false}""");
        var config = Load("-p:ShowToolbar=true");
        Assert.False(config.ShowToolbar);
        Config.ApplyCliOverrides(config, ["-p:LANGUAGE=other", "-p:ShowGallery=false"]);
        Assert.Equal("locked", config.Language);
        Assert.False(config.ShowGallery);

        var ids = Config.ApplyJsonOverrides(config, """{"Language":"other","ShowToolbar":true,"ShowGallery":true}""");
        Assert.Equal(ConfigId.ShowGallery, Assert.Single(ids));
        Assert.True(config.ShowGallery);
        Assert.False(config.ShowToolbar);
        Assert.Equal("locked", config.Language);
    }


    /// <summary>
    /// Edition restrictions apply to the runtime editor independently of admin locks.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ApplyJsonOverrides_RespectsEdition(bool pro)
    {
        Core.AppLicense = pro ? new() : null;
        var config = new Config();
        var ids = Config.ApplyJsonOverrides(config, """
            {"EnableFreePan":true,"PanMargin":8,"EnableFileWatcher":false,"EnableAutoOpenNewAddedImage":true,
             "MouseClickActions":{"RightClick":{"Executable":"IG_Refresh"}},"EnableAutoInstallUpdate":true,
             "ShowAppIcon":false}
            """);

        Assert.False(config.ShowAppIcon);
        Assert.False(Config.IsConfigProGated(ConfigId.ShowAppIcon));
        Assert.Equal(pro ? 7 : 1, ids.Count);
        Assert.Equal(pro, config.EnableFreePan);
        Assert.Equal(pro ? 8d : 0d, config.PanMargin);
        Assert.Equal(!pro, config.EnableFileWatcher);
        Assert.Equal(pro, config.EnableAutoOpenNewAddedImage);
        Assert.Equal(pro, config.EnableAutoInstallUpdate);
        Assert.Equal(pro, config.MouseClickActions.ContainsKey(MouseClickEvent.RightClick));
        Assert.All(Config.ProGatedConfigs, id => Assert.Equal(!pro, Config.IsConfigProGated(id)));
    }


    /// <summary>
    /// A batch replaces only named values, preserving order and using each setting's JSON converter.
    /// </summary>
    [Fact]
    public void ApplyJsonOverrides_UsesConvertersAndPreservesUntouchedValues()
    {
        var config = new Config { FileFormats = [".custom"], Layout = new() { [LayoutControl.Gallery] = LayoutPosition.Right } };
        var formats = config.FileFormats;
        var changes = Config.ApplyJsonOverrides(config, """
            {"_metadata":{"Version":1},"MainWindowBounds":"1.5;2;300;400","zoomlevels":"25;125",
             "Layout":{"Toolbar":"Bottom"},"ImageLoadingOrderType":"Desc","Language":"French"}
            """);

        Assert.Equal(new[] { ConfigId.MainWindowBounds, ConfigId.ZoomLevels, ConfigId.Layout,
            ConfigId.ImageLoadingOrderType, ConfigId.Language }, changes);
        Assert.Equal(new Rect(1.5, 2, 300, 400), config.MainWindowBounds);
        Assert.Equal(new[] { 0.25, 1.25 }, config.ZoomLevels);
        Assert.Equal(LayoutControl.Toolbar, Assert.Single(config.Layout).Key);
        Assert.Equal(ImageOrderType.Desc, config.ImageLoadingOrderType);
        Assert.Equal("French", config.Language);
        Assert.Same(formats, config.FileFormats);
        Assert.Equal(Config.SPEC_VERSION, config._Metadata.Version);
    }


    /// <summary>
    /// Repeated keys must not run a setting's apply action more than once.
    /// </summary>
    [Fact]
    public void ApplyJsonOverrides_LastValueWinsOnce()
    {
        var config = new Config();
        var changes = Config.ApplyJsonOverrides(config, """{"Language":"French","LANGUAGE":"Dutch"}""");
        Assert.Equal("Dutch", config.Language);
        Assert.Equal(ConfigId.Language, Assert.Single(changes));
    }


    /// <summary>
    /// Bad JSON and invalid values must fail before any setting is applied.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("[]")]
    [InlineData("""{"Language":"French","PanSpeed":{}}""")]
    public void ApplyJsonOverrides_RejectsInvalidPayloads(string? json)
    {
        var config = new Config();
        Assert.Throws<JsonException>(() => Config.ApplyJsonOverrides(config, json));
        Assert.False(config.HasValue(ConfigId.Language));
    }


    /// <summary>
    /// A key that looks like an enum combination is not a single setting name.
    /// </summary>
    [Theory]
    [InlineData("ShowToolbar,ShowGallery")]
    [InlineData("999999")]
    public void ApplyJsonOverrides_RejectsInvalidSettingIds(string name)
    {
        var config = new Config();
        Assert.Throws<ArgumentException>(() =>
            Config.ApplyJsonOverrides(config, $$"""{"Language":"French","{{name}}":false}"""));
        Assert.False(config.HasValue(ConfigId.Language));
        Assert.False(config.HasValue(ConfigId.ShowGallery));
    }


    /// <summary>
    /// Unknown names are reported together without applying the valid parts of a batch.
    /// </summary>
    [Fact]
    public void ApplyJsonOverrides_ReportsAllUnknownNames()
    {
        var config = new Config();
        var error = Assert.Throws<ArgumentException>(() => Config.ApplyJsonOverrides(config,
            """{"Language":"French","Missing":0,"Unknown":false}"""));
        Assert.Contains("Missing", error.Message);
        Assert.Contains("Unknown", error.Message);
        Assert.Null(error.ParamName);
        Assert.False(config.HasValue(ConfigId.Language));
        Assert.Empty(Config.ApplyJsonOverrides(config, "{}"));
        Assert.Empty(Config.ApplyJsonOverrides(config, """{"_Metadata":{}}"""));
    }
}

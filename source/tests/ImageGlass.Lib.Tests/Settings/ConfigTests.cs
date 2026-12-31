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
using System.Linq;
using Xunit;

namespace ImageGlass.Lib.Tests.Settings;


public sealed class ConfigTests
{
    /// <summary>
    /// Every persisted property must read and write its own ConfigId, including collection settings.
    /// </summary>
    [Fact]
    public void ConfigProperties_UseMatchingStorageKeys()
    {
        var context = new ConfigJsonContext(BHelper.CreateJsonOptions());
        var ids = Enum.GetValues<ConfigId>().ToHashSet();
        // SingleFrameFormats is a legacy ID. Slideshow state lasts only for the session.
        ids.Remove(ConfigId.SingleFrameFormats);
        ids.Remove(ConfigId.EnableSlideshow);

        foreach (var property in context.Config.Properties)
        {
            if (property.Get is null || property.Name == nameof(Config._Metadata)) continue;
            var id = Enum.Parse<ConfigId>(property.Name);
            Assert.True(ids.Remove(id), property.Name);

            var config = new Config();
            var value = property.Get(config) switch
            {
                bool flag => !flag,
                int number => number + 1,
                uint number => number + 1u,
                double number => number + 0.25,
                string text => text + "-test",
                Rect => new Rect(11, 22, 333, 444),
                double[] => new[] { 0.5, 1.25 },
                var other => other,
            };
            Assert.NotNull(value);
            Assert.False(config.HasValue(id), property.Name);
            Assert.NotNull(property.Set);
            property.Set(config, value);
            Assert.True(config.HasValue(id), property.Name);
            Assert.Equal(value, config.Get<object?>(id, null));
            Assert.Equal(value, property.Get(config));
            config.ResetToDefault();
            Assert.False(config.HasValue(id), property.Name);
        }

        Assert.Empty(ids);
    }


    /// <summary>
    /// A fresh profile should be usable without any values on disk.
    /// </summary>
    [Fact]
    public void Defaults_CoverStartupViewerAndCache()
    {
        var config = new Config();
        Assert.Equal("ImageGlass Configuration File", config._Metadata.Description);
        Assert.Equal(Config.SPEC_VERSION, config._Metadata.Version);
        Assert.True(config.ShowToolbar);
        Assert.True(config.ShowGallery);
        Assert.False(config.ShowToolbarInFullscreen);
        Assert.False(config.ShowGalleryInFullscreen);
        Assert.True(config.EnableDeleteConfirmation);
        Assert.True(config.EnableSaveConfirmation);
        Assert.False(config.EnableSvgExternalResources);
        Assert.True(config.EnableImagePreview);
        Assert.True(config.EnableHdrToneMapping);
        Assert.Equal(10u, config.CacheMaxFiles);
        Assert.Equal(1000u, config.CacheMaxMemoryInMb);
        Assert.Equal(8000u, config.CacheMaxDimension);
        Assert.Equal(100d, config.CacheMaxFileSizeInMb);
        Assert.Equal(100d, config.ZoomLockValue);
        Assert.Equal(80u, config.ImageEditQuality);
        Assert.Equal(5d, config.SlideshowInterval);
        Assert.Equal(new Rect(200, 200, 800, 500), config.MainWindowBounds);
        Assert.Equal(new Rect(200, 200, 900, 580), config.SettingsWindowBounds);
        Assert.Equal(new Rect(200, 200, 1000, 680), config.PrintWindowBounds);
        Assert.Equal("English", config.Language);
        Assert.Equal(Const.DEFAULT_THEME, config.DarkTheme);
        Assert.Equal(Const.DEFAULT_LIGHT_THEME, config.LightTheme);
        Assert.Empty(config.ZoomLevels);
        Assert.Empty(config.PluginTrust);
        Assert.Empty(config.ToolSettings);
    }


    /// <summary>
    /// Lookup helpers distinguish explicit values from property defaults and unknown names.
    /// </summary>
    [Fact]
    public void GetAndReset_RespectExplicitValues()
    {
        var config = new Config();
        Assert.Equal("fallback", config.Get("Language", "fallback"));
        Assert.Equal("", config.GetAsString("Language"));
        config.Language = "French";
        config.EnableSlideshow = true;
        Assert.True(config.Get(ConfigId.EnableSlideshow, false));
        config.Set(ConfigId.ShowGallery, false);
        Assert.False(config.ShowGallery);
        Assert.Equal("French", config.Get("Language", ""));
        Assert.Equal("French", config.GetAsString("Language"));
        Assert.False(config.Get(ConfigId.ShowGallery, true));
        Assert.Equal(42, config.Get("Missing", 42));
        Assert.Empty(config.GetAsString("Missing"));
        config.ResetToDefault();
        Assert.Equal("English", config.Language);
        Assert.True(config.ShowGallery);
        Assert.False(config.EnableSlideshow);
        Assert.False(config.HasValue(ConfigId.Language));
    }


    /// <summary>
    /// Only distinct assignments raise change notifications with the stored before and after values.
    /// </summary>
    [Fact]
    public void Set_RaisesChangesOncePerValue()
    {
        var config = new Config();
        var events = new List<ReactiveEventArgs>();
        config.PropertyChanged += (_, e) => events.Add(Assert.IsType<ReactiveEventArgs>(e));

        config.Language = "French";
        config.Set(ConfigId.Language, "French");
        config.Language = "Dutch";

        Assert.Equal(2, events.Count);
        Assert.All(events, e => Assert.Equal("Language", e.PropertyName));
        Assert.Null(events[0].OldValue);
        Assert.Equal("French", events[0].Value);
        Assert.Equal("French", events[1].OldValue);
        Assert.Equal("Dutch", events[1].Value);
    }


    /// <summary>
    /// Customizing one profile must leave the next profile's toolbar, tags and formats intact.
    /// </summary>
    [Fact]
    public void Defaults_DoNotShareMutableItems()
    {
        var first = new Config();
        var second = new Config();

        Assert.NotSame(first.FileFormats, second.FileFormats);
        Assert.NotSame(first.ImageInfoTags, second.ImageInfoTags);
        Assert.NotSame(first.ToolbarButtons[0], second.ToolbarButtons[0]);
        Assert.Contains(".JPG", second.FileFormats);
        Assert.Equal(Config.DefaultFileFormats.Count, second.FileFormats.Count);
        Assert.Equal(new[] { "Name", "ListCount", "FrameCount", "Zoom", "Dimension", "FileSize",
            "ColorSpace", "HdrInfo", "ExifRating", "DateTimeAuto", "AppName" }, second.ImageInfoTags);
        var builtIns = Config.BuiltInToolbarItems.Where(item => !item.IsSeparator).ToArray();
        Assert.Distinct(builtIns.Select(item => item.Id));
        Assert.All(second.ToolbarButtons.Where(item => !item.IsSeparator), item =>
        {
            Assert.Contains(builtIns, candidate => candidate.Id == item.Id);
            Assert.NotNull(item.OnClick);
            Assert.False(string.IsNullOrWhiteSpace(item.OnClick.Executable));
        });
        Assert.Equal("Btn_OpenFile", second.ToolbarButtons[0].Id);
    }


    /// <summary>
    /// Default mouse bindings distinguish zoom, pan, browse and navigation buttons.
    /// </summary>
    [Fact]
    public void DefaultMouseActions_MapModifiersAndButtons()
    {
        var wheel = Config.DefaultMouseWheelActions;
        Assert.Equal(MouseWheelAction.Zoom, wheel[MouseWheelEvent.Scroll]);
        Assert.Equal(MouseWheelAction.PanVertically, wheel[MouseWheelEvent.CtrlAndScroll]);
        Assert.Equal(MouseWheelAction.PanHorizontally, wheel[MouseWheelEvent.ShiftAndScroll]);
        Assert.Equal(MouseWheelAction.BrowseImages, wheel[MouseWheelEvent.AltAndScroll]);
        var clicks = Config.DefaultMouseClickActions;
        Assert.Equal("IG_ViewPrevious", clicks[MouseClickEvent.XButton1Click].Executable);
        Assert.Equal("IG_ViewNext", clicks[MouseClickEvent.XButton2Click].Executable);
        Assert.Equal("IG_OpenContextMenu", clicks[MouseClickEvent.RightClick].Executable);
        Assert.Equal("IG_Refresh", clicks[MouseClickEvent.WheelClick].Executable);
        Assert.Equal("IG_SetZoomForMouseClick", clicks[MouseClickEvent.LeftDoubleClick].Executable);
    }


    /// <summary>
    /// Removing plugin formats preserves native formats and user choices, reporting each removal once.
    /// </summary>
    [Fact]
    public void PurgePluginFileFormats_NormalizesAndDeduplicates()
    {
        var original = new HashSet<string> { ".JPG", ".custom", ".ONE", ".two" };
        var config = new Config { FileFormats = original };
        var changes = 0;
        config.PropertyChanged += (_, _) => changes++;

        var removed = config.PurgePluginFileFormats(["JPG", "one", ".ONE", " .two ", "", " ", "absent"]);

        Assert.Equal(new[] { ".one", ".two" }, removed);
        Assert.Equal(4, original.Count);
        Assert.True(config.FileFormats.SetEquals([".jpg", ".CUSTOM"]));
        Assert.Empty(config.PurgePluginFileFormats([".one", ".jpg", "two"]));
        Assert.Equal(1, changes);
    }


    /// <summary>
    /// A no-op purge must not persist a snapshot of the built-in defaults.
    /// </summary>
    [Fact]
    public void PurgePluginFileFormats_SkipsBuiltInsAndAbsentFormats()
    {
        var config = new Config();
        Assert.Empty(config.PurgePluginFileFormats([".PnG", "jpg", "unused", ""]));
        Assert.False(config.HasValue(ConfigId.FileFormats));
    }
}

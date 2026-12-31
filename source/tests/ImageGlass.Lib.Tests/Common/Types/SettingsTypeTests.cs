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
using ImageGlass.Common.Actions;
using ImageGlass.Common.Types;
using System;
using System.Text.Json;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Types;


public sealed class SettingsTypeTests
{
    private static readonly ConfigJsonContext _context = new(BHelper.CreateJsonOptions());


    /// <summary>
    /// An unknown plugin is disabled and has no exclusion lists on disk.
    /// </summary>
    [Fact]
    public void PluginTrust_DefaultsToDisabledAndOmitsMissingExclusions()
    {
        var config = new Config { PluginTrust = new() { ["codec"] = new() } };
        var json = JsonSerializer.SerializeToElement(config, _context.Config);
        var plugin = json.GetProperty("PluginTrust").GetProperty("codec");

        Assert.False(plugin.GetProperty("Enabled").GetBoolean());
        Assert.Equal("", plugin.GetProperty("Hash").GetString());
        Assert.False(plugin.TryGetProperty("DisabledDecodeExtensions", out _));
        Assert.False(plugin.TryGetProperty("DisabledEncodeExtensions", out _));
    }


    /// <summary>
    /// Exclusions for reading and writing must remain independent and case-insensitive.
    /// </summary>
    [Fact]
    public void PluginTrust_RoundTripsIndependentExclusions()
    {
        const string json = """
            {"PluginTrust":{"my-codec":{"Enabled":true,"Hash":"fixture",
              "DisabledDecodeExtensions":" .JPG;.jpg;","DisabledEncodeExtensions":".png"}}}
            """;
        var config = JsonSerializer.Deserialize(json, _context.Config)!;
        var saved = JsonSerializer.SerializeToElement(config, _context.Config);
        var entry = saved.Deserialize(_context.Config)!.PluginTrust["my-codec"];

        Assert.True(entry.Enabled);
        Assert.Equal("fixture", entry.Hash);
        Assert.Equal(".JPG", Assert.Single(entry.DisabledDecodeExtensions!));
        Assert.Equal(".png", Assert.Single(entry.DisabledEncodeExtensions!));
        Assert.False(entry.DisabledDecodeExtensions!.Add(".jpg"));
        Assert.False(entry.DisabledEncodeExtensions!.Add(".PNG"));
    }


    /// <summary>
    /// Older numeric preferences and named mouse actions survive saving with canonical names.
    /// </summary>
    [Fact]
    public void Config_RoundTripsLayoutSortingAndMouseMappings()
    {
        const string json = """
            {"Layout":{"Gallery":"rIgHt","Toolbar":"Bottom"},
             "ImageLoadingOrder":7,"ImageLoadingOrderType":1,"BrowsingMode":1,"ImageInfoOverlayMode":4,
             "MouseWheelActions":{"altandscroll":"PanHorizontally"}}
            """;
        var config = JsonSerializer.Deserialize(json, _context.Config)!;
        config.MouseClickActions = new() { [MouseClickEvent.XButton2Click] = new SingleAction("example") };
        var saved = JsonSerializer.SerializeToElement(config, _context.Config);

        Assert.Equal("Right", saved.GetProperty("Layout").GetProperty("Gallery").GetString());
        Assert.Equal("ExifDateTaken", saved.GetProperty("ImageLoadingOrder").GetString());
        Assert.Equal("PanHorizontally", saved.GetProperty("MouseWheelActions").GetProperty("AltAndScroll").GetString());
        Assert.True(saved.GetProperty("MouseClickActions").TryGetProperty("XButton2Click", out _));
        var result = saved.Deserialize(_context.Config)!;
        Assert.Equal(LayoutPosition.Bottom, result.Layout[LayoutControl.Toolbar]);
        Assert.Equal(ImageOrderType.Desc, result.ImageLoadingOrderType);
        Assert.Equal(BrowsingMode.Sequential, result.BrowsingMode);
        Assert.Equal(ImageInfoOverlayMode.BorderlessAutoHide, result.ImageInfoOverlayMode);
        Assert.Equal("example", result.MouseClickActions[MouseClickEvent.XButton2Click].Executable);
    }


    /// <summary>
    /// The resize codec casts these values directly to ImageMagick filter IDs.
    /// </summary>
    [Fact]
    public void ResamplingMethods_MatchImageMagickFilters()
    {
        foreach (var method in Enum.GetValues<ImageResamplingMethod>())
        {
            var expected = method == ImageResamplingMethod.Auto ? "Undefined" : method.ToString();
            Assert.Equal(expected, ((ImageMagick.FilterType)method).ToString());
        }
    }


    /// <summary>
    /// Capturing a different mode must leave the restore snapshot intact.
    /// </summary>
    [Fact]
    public void WindowLayoutSnapshot_PreservesRestoreState()
    {
        var bounds = new Rect(-80, 10, 720, 480);
        var normal = new WindowLayoutSnapshot { Bounds = bounds, ShowToolbar = true, ShowGallery = true };
        var fullscreen = normal with
        {
            IsMaximized = true, Bounds = null, ShowToolbar = false,
            ShowGallery = false, IsFrameless = true, IsWindowFit = true,
        };

        Assert.NotEqual(normal, fullscreen);
        Assert.Equal(bounds, normal.Bounds);
        Assert.True(normal.ShowGallery && normal.ShowToolbar);
        Assert.Null(fullscreen.Bounds);
        Assert.True(fullscreen.IsFrameless && fullscreen.IsMaximized && fullscreen.IsWindowFit);
        Assert.Equal(normal, fullscreen with
        {
            IsMaximized = false, Bounds = bounds, ShowToolbar = true,
            ShowGallery = true, IsFrameless = false, IsWindowFit = false,
        });
    }
}

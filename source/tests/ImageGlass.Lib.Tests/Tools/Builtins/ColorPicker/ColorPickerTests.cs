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
using Avalonia.Media;
using ImageGlass.Tools;
using System.Collections.Generic;
using System.Text.Json;
using Xunit;

namespace ImageGlass.Lib.Tests.Tools.Builtins.ColorPicker;


public class ColorPickerTests
{
    /// <summary>
    /// Each format honors its own alpha setting after a settings round trip.
    /// </summary>
    [Theory]
    [InlineData(ColorFormat.RGB, "255, 0, 0, 0", "255, 0, 0")]
    [InlineData(ColorFormat.HEX, "#ff000000", "#ff0000")]
    [InlineData(ColorFormat.HSL, "0, 100%, 50%, 0", "0, 100%, 50%")]
    [InlineData(ColorFormat.HSV, "0, 100%, 100%, 0", "0, 100%, 100%")]
    [InlineData(ColorFormat.CMYK, "0%, 100%, 100%, 0%", "0%, 100%, 100%, 0%, 0")]
    public void FormatColor_UsesSavedAlphaPreference(ColorFormat format, string original, string changed)
    {
        var color = Color.FromArgb(0, 255, 0, 0);
        var options = new ColorPickerConfig();
        Assert.Equal(original, options.FormatColor(color, format), ignoreCase: true);

        switch (format)
        {
            case ColorFormat.RGB: options.ShowRgbWithAlpha = false; break;
            case ColorFormat.HEX: options.ShowHexWithAlpha = false; break;
            case ColorFormat.HSL: options.ShowHslWithAlpha = false; break;
            case ColorFormat.HSV: options.ShowHsvWithAlpha = false; break;
            case ColorFormat.CMYK: options.ShowCmykWithAlpha = true; break;
        }

        var type = ColorPickerConfigJsonContext.Default.ColorPickerConfig;
        var json = JsonSerializer.Serialize(options, type);
        var saved = JsonSerializer.Deserialize(json, type);
        Assert.NotNull(saved);
        Assert.Equal(changed, saved.FormatColor(color, format), ignoreCase: true);
    }


    /// <summary>
    /// CIELAB channels and fractional alpha follow the current number format.
    /// </summary>
    [Fact]
    public void FormatColor_CielabIncludesOptionalFractionalAlpha()
    {
        var color = Color.FromArgb(128, 255, 0, 0);
        var options = new ColorPickerConfig();
        var channels = $"{53.24}, {80.09}, {67.2}";
        Assert.Equal(channels, options.FormatColor(color, ColorFormat.CIELAB));

        options.ShowCIELabWithAlpha = true;
        Assert.Equal($"{channels}, {0.5}", options.FormatColor(color, ColorFormat.CIELAB));
    }


    /// <summary>
    /// Reapplying the same setting does not trigger another preview update.
    /// </summary>
    [Fact]
    public void AlphaChanges_NotifyOnceAndKeepReactivityLocal()
    {
        var options = new ColorPickerConfig();
        var changes = new List<string?>();
        options.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        options.ShowHexWithAlpha = false;
        options.ShowHexWithAlpha = false;
        options.SuspendReactivity = true;
        options.ShowRgbWithAlpha = false;

        Assert.Equal(nameof(options.ShowHexWithAlpha), Assert.Single(changes));
        var json = JsonSerializer.SerializeToElement(options, ColorPickerConfigJsonContext.Default.ColorPickerConfig);
        Assert.False(json.TryGetProperty(nameof(options.SuspendReactivity), out _));
    }


    /// <summary>
    /// Hex colors use the CSS channel order expected by the color parser.
    /// </summary>
    [Fact]
    public void FormatColor_PutsAlphaLast()
    {
        var options = new ColorPickerConfig();
        var color = Color.FromArgb(0x80, 0x12, 0x34, 0x56);

        Assert.Equal("#12345680", options.FormatColor(color, ColorFormat.HEX));
        Assert.Empty(options.FormatColor(color, (ColorFormat)999));
    }
}

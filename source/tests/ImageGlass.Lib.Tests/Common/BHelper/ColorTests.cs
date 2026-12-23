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
using ImageGlass.Common;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Helpers;


public sealed class ColorTests
{
    /// <summary>
    /// Theme colors store alpha after RGB and duplicate each short hex digit.
    /// </summary>
    [Theory]
    [InlineData("#aB1", 170, 187, 17, 255)]
    [InlineData("aB1c", 170, 187, 17, 204)]
    [InlineData("019aFE", 1, 154, 254, 255)]
    [InlineData("#019afe80", 1, 154, 254, 128)]
    [InlineData("#FF000000", 255, 0, 0, 0)]
    public void ColorFromHex_ReadsRgbBeforeAlpha(string text, byte r, byte g, byte b, byte a)
    {
        Assert.Equal(Color.FromArgb(a, r, g, b), BHelper.ColorFromHex(text, Colors.Blue));
        Assert.Equal(Color.FromRgb(r, g, b), BHelper.ColorFromHex(text, true));
    }


    /// <summary>
    /// A failed parse must not retain channels from the valid prefix.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("#")]
    [InlineData("#12345")]
    [InlineData("ZZZ")]
    [InlineData("#f0x")]
    [InlineData("abcZ")]
    [InlineData("ffxx11")]
    [InlineData("#012345zz")]
    [InlineData("accented")]
    [InlineData("accent:256")]
    [InlineData("accent:bogus")]
    [InlineData("accent:1:2")]
    public void ColorFromHex_InvalidInputReturnsTransparentBlack(string? text)
    {
        Assert.Equal(default, BHelper.ColorFromHex(text));
        Assert.Equal(default, BHelper.ColorFromHex(text, Colors.Red));
        Assert.Equal(default, BHelper.ColorFromHex(text, true));
    }


    /// <summary>
    /// An explicit decimal opacity can override the theme accent.
    /// </summary>
    [Fact]
    public void ColorFromHex_ResolvesAccentAndOptionalOpacity()
    {
        var accent = Color.FromArgb(60, 10, 20, 30);

        Assert.Equal(Colors.Black, BHelper.ColorFromHex("accent"));
        Assert.Equal(accent, BHelper.ColorFromHex("ACCENT", accent));
        Assert.Equal(Color.FromArgb(180, 10, 20, 30), BHelper.ColorFromHex("Accent: 180", accent));
        Assert.Equal(accent, BHelper.ColorFromHex("accent:0", accent, skipAlpha: true));
        Assert.Equal(Color.FromArgb(0, 0, 0, 0), BHelper.ColorFromHex("accent:0"));
    }
}

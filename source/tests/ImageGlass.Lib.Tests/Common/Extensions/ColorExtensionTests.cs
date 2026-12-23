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
using Avalonia.Media.Immutable;
using ImageGlass.Common;
using ImageGlass.Common.Extensions;
using System.Globalization;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Extensions;


public sealed class ColorExtensionTests
{
    private static readonly Color _sample = Color.FromArgb(128, 18, 52, 86);


    /// <summary>
    /// A transparent color still has a value when any RGB channel is present.
    /// </summary>
    [Fact]
    public void IsEmpty_RequiresAllFourChannelsToBeZero()
    {
        Assert.True(default(Color).IsEmpty);
        Assert.False(Colors.Black.IsEmpty);
        Assert.False(Color.FromArgb(0, 1, 0, 0).IsEmpty);
        Assert.False(Color.FromArgb(0, 0, 1, 0).IsEmpty);
        Assert.False(Color.FromArgb(0, 0, 0, 1).IsEmpty);
    }


    /// <summary>
    /// Channel replacements preserve the other components, including alpha.
    /// </summary>
    [Fact]
    public void ChannelSetters_ChangeOneByteAtATime()
    {
        Assert.Equal(Color.FromArgb(0, 18, 52, 86), _sample.A(0));
        Assert.Equal(Color.FromArgb(128, 0, 52, 86), _sample.R(0));
        Assert.Equal(Color.FromArgb(128, 18, 0, 86), _sample.G(0));
        Assert.Equal(Color.FromArgb(128, 18, 52, 255), _sample.B(255));
        Assert.Equal(Color.FromArgb(4, 1, 2, 3), _sample.R(1).G(2).B(3).A(4));
    }


    /// <summary>
    /// Brush opacity is separate from the alpha of its stored color.
    /// </summary>
    [Fact]
    public void SolidColorBrush_ExposesTheUnmodifiedColorChannels()
    {
        ISolidColorBrush brush = new ImmutableSolidColorBrush(_sample, 0.25);

        Assert.Equal(_sample.A, brush.A);
        Assert.Equal(_sample.R, brush.R);
        Assert.Equal(_sample.G, brush.G);
        Assert.Equal(_sample.B, brush.B);
    }


    /// <summary>
    /// Alpha defaults to fully opaque for both helpers.
    /// </summary>
    [Fact]
    public void WithAlpha_LeavesRgbIntact()
    {
        Assert.Equal(_sample.A(0), _sample.WithAlpha(0));
        Assert.Equal(_sample.A(127), _sample.WithAlpha(127));
        Assert.Equal(Color.FromRgb(18, 52, 86), _sample.WithAlpha());
        Assert.Equal(_sample.WithAlpha(), _sample.NoAlpha());
    }


    /// <summary>
    /// Relative luminance uses linearized sRGB with different weights for each channel.
    /// </summary>
    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(255, 255, 255, 1)]
    [InlineData(255, 0, 0, 0.2126)]
    [InlineData(0, 255, 0, 0.7152)]
    [InlineData(0, 0, 255, 0.0722)]
    [InlineData(128, 128, 128, 0.21586050)]
    [InlineData(10, 10, 10, 0.00303527)]
    [InlineData(11, 11, 11, 0.00334654)]
    public void GetBrightness_IgnoresAlpha(byte r, byte g, byte b, double expected)
    {
        var color = Color.FromRgb(r, g, b);

        Assert.Equal(expected, color.GetBrightness(), 8);
        Assert.Equal(color.GetBrightness(), color.A(0).GetBrightness());
    }


    /// <summary>
    /// Brightness shifts preserve alpha, including at the black and white endpoints.
    /// </summary>
    [Theory]
    [InlineData(-1, 0, 0, 0)]
    [InlineData(-0.5, 94, 49, 4)]
    [InlineData(0, 180, 100, 20)]
    [InlineData(0.5, 215, 178, 141)]
    [InlineData(1, 255, 255, 255)]
    public void WithBrightness_AdjustsChromaAndLightness(float factor, byte r, byte g, byte b)
    {
        var color = Color.FromArgb(87, 180, 100, 20);

        Assert.Equal(Color.FromArgb(87, r, g, b), color.WithBrightness(factor));
    }


    /// <summary>
    /// The blend amount weights the first color and the requested alpha overrides both inputs.
    /// </summary>
    [Fact]
    public void Blend_WeightsTheSourceAndUsesExplicitAlpha()
    {
        var source = Color.FromArgb(20, 220, 100, 20);
        var other = Color.FromArgb(70, 20, 60, 220);

        Assert.Equal(other.NoAlpha(), source.Blend(other, 0));
        Assert.Equal(source.NoAlpha(), source.Blend(other, 1));
        Assert.Equal(Color.FromRgb(120, 80, 120), source.Blend(other));
        Assert.Equal(Color.FromArgb(42, 70, 70, 170), source.Blend(other, 0.25, 42));
    }


    /// <summary>
    /// Adjacent gray levels straddle the relative luminance threshold.
    /// </summary>
    [Theory]
    [InlineData(187, false)]
    [InlineData(188, true)]
    public void BlackOrWhite_InvertedChoiceIsOpposite(byte level, bool light)
    {
        var color = Color.FromArgb(42, level, level, level);
        var normal = light ? Colors.White : Colors.Black;
        var inverse = light ? Colors.Black : Colors.White;

        Assert.Equal(normal, color.BlackOrWhite());
        Assert.Equal(inverse, color.InvertBlackOrWhite());
        Assert.Equal(normal.A(71), color.BlackOrWhite(71));
        Assert.Equal(inverse.A(71), color.InvertBlackOrWhite(71));
    }


    /// <summary>
    /// DWORD stores red in the low byte and alpha in the high byte.
    /// </summary>
    [Fact]
    public void FromDWORD_UnpacksSignedValuesInRgbaOrder()
    {
        var color = default(Color).FromDWORD(unchecked((int)0x80563412));

        Assert.Equal(_sample, color);
        Assert.Equal(new byte[] { 18, 52, 86, 128 }, color.ToRgbaArray());
        Assert.Equal(Colors.White, color.FromDWORD(-1));
        Assert.True(color.FromDWORD(0).IsEmpty);
    }


    /// <summary>
    /// Saved theme colors must round-trip through the alpha-last parser.
    /// </summary>
    [Theory]
    [InlineData(0, "#12345600")]
    [InlineData(128, "#12345680")]
    [InlineData(255, "#123456ff")]
    public void ToHex_UsesCssChannelOrder(byte alpha, string expected)
    {
        var color = _sample.A(alpha);
        var hex = color.ToHex();

        Assert.Equal(expected, hex, ignoreCase: true);
        Assert.Equal(color, BHelper.ColorFromHex(hex));
        Assert.Equal("#123456", color.ToHex(skipAlpha: true));
    }


    /// <summary>
    /// Black has full K coverage regardless of transparency.
    /// </summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(128, 0.5)]
    [InlineData(255, 1)]
    public void ToCmyk_BlackPreservesAlpha(byte alpha, double expected)
    {
        var black = Colors.Black.A(alpha);

        Assert.Equal(new[] { 0, 0, 0, 100, expected }, black.ToCmyk());
        Assert.Equal($"0%, 0%, 0%, 100%, {expected}", black.ToCmykString());
        Assert.Equal("0%, 0%, 0%, 100%", black.ToCmykString(skipAlpha: true));
    }


    /// <summary>
    /// CMYK channels are rounded percentages while alpha remains a fraction.
    /// </summary>
    [Theory]
    [InlineData(255, 255, 255, 0, 0, 0, 0)]
    [InlineData(255, 0, 0, 0, 100, 100, 0)]
    [InlineData(0, 255, 0, 100, 0, 100, 0)]
    [InlineData(0, 0, 255, 100, 100, 0, 0)]
    [InlineData(128, 128, 128, 0, 0, 0, 50)]
    [InlineData(50, 100, 200, 75, 50, 0, 22)]
    public void ToCmyk_SeparatesBlackFromColor(byte r, byte g, byte b, double c, double m, double y, double k)
    {
        var color = Color.FromArgb(64, r, g, b);
        Assert.Equal(new[] { c, m, y, k, 0.25 }, color.ToCmyk());
    }


    /// <summary>
    /// Reference sRGB samples cover the linear and nonlinear parts of the Lab conversion.
    /// </summary>
    [Theory]
    [InlineData(0, 0, 0, 0, 0, 0)]
    [InlineData(255, 255, 255, 100, 0, 0)]
    [InlineData(255, 0, 0, 53.24, 80.09, 67.20)]
    [InlineData(0, 255, 0, 87.74, -86.18, 83.18)]
    [InlineData(0, 0, 255, 32.30, 79.19, -107.86)]
    [InlineData(10, 10, 10, 2.74, 0, 0)]
    public void ToCIELAB_ConvertsSrgbWithOptionalAlpha(byte red, byte green, byte blue, double l, double a, double b)
    {
        var color = Color.FromArgb(64, red, green, blue);
        var lab = color.ToCIELAB();
        var channels = color.ToCIELAB(skipAlpha: true);

        Assert.Equal(4, lab.Length);
        Assert.Equal(0.25, lab[3]);
        Assert.Equal(lab[..3], channels);
        Assert.Equal(l, channels[0], 0.02);
        Assert.Equal(a, channels[1], 0.02);
        Assert.Equal(b, channels[2], 0.02);
    }


    /// <summary>
    /// Picker strings display rounded channels with a culture-aware fractional alpha.
    /// </summary>
    [Theory]
    [InlineData("en-US", "0.5")]
    [InlineData("fr-FR", "0,5")]
    public void ColorStrings_RespectTheAlphaOptionAndCulture(string culture, string alpha)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            var color = Color.FromArgb(128, 0, 128, 0);

            Assert.Equal($"0, 128, 0, {alpha}", color.ToRgbaString());
            Assert.Equal("0, 128, 0", color.ToRgbaString(true));
            Assert.Equal($"120, 100%, 25%, {alpha}", color.ToHslString());
            Assert.Equal("120, 100%, 25%", color.ToHslString(true));
            Assert.Equal($"120, 100%, 50%, {alpha}", color.ToHsvString());
            Assert.Equal("120, 100%, 50%", color.ToHsvString(true));
            Assert.Equal($"100%, 0%, 100%, 50%, {alpha}", color.ToCmykString());
            Assert.Equal("100%, 0%, 100%, 50%", color.ToCmykString(true));

            var red = Colors.Red.A(128);
            var lab = $"{53.24}, {80.09}, {67.2}";
            Assert.Equal($"{lab}, {alpha}", red.ToCIELABString());
            Assert.Equal(lab, red.ToCIELABString(true));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}

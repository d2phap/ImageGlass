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
using ImageGlass.Common.Localization;
using ImageGlass.Common.Photoing;
using ImageGlass.Tools;
using System;
using Xunit;

namespace ImageGlass.Lib.Tests.Tools.Builtins.ImageResizer;


public class ImageResizerTests
{
    /// <summary>
    /// The source must fit before any output size or resampling method is chosen.
    /// </summary>
    [Fact]
    public void ResizeSource_RejectsOversizedImagesWithTheirDimensions()
    {
        Assert.True(SkiaCodec.CanResize(Array.MaxLength / 4, 1));
        Assert.False(SkiaCodec.CanResize(Array.MaxLength / 4 + 1, 1));
        Assert.False(SkiaCodec.CanResize(32768, 32769));
        Assert.True(SkiaCodec.CanResize(24000, 10000));

        var message = new Lang()[LangId.Tool_Resizer_Errors_SourceTooLarge, 32768, 32769];
        Assert.Contains($"{32768:N0} × {32769:N0}", message);
    }


    /// <summary>
    /// Unit changes respect the input minimum and the precision of each unit.
    /// </summary>
    [Theory]
    [InlineData(25, 640, true, 160)]
    [InlineData(50, 103, true, 52)]
    [InlineData(1, 10, true, 1)]
    [InlineData(400, 1200, false, 33.33)]
    [InlineData(1, 2048, false, 1)]
    [InlineData(2560, 1280, false, 200)]
    public void ConvertUnit_RoundsAndEnforcesMinimum(double value, double source, bool pixels, double expected)
    {
        Assert.Equal((decimal)expected, ImageResizerWindow.ConvertUnit(value, source, pixels));
    }


    /// <summary>
    /// Editing either dimension preserves the aspect ratio in both units.
    /// </summary>
    [Theory]
    [InlineData(640, 1920, 1080, true, 360)]
    [InlineData(360, 1080, 1920, true, 640)]
    [InlineData(100, 3, 2, true, 66.67)]
    [InlineData(1, 10, 2, true, 1)]
    [InlineData(33.33, 1920, 1080, false, 33.33)]
    public void GetLinkedDimension_UsesOppositeAxis(double value, double source, double other, bool pixels, double expected)
    {
        Assert.Equal((decimal)expected, ImageResizerWindow.GetLinkedDimension(value, source, other, pixels));
    }


    /// <summary>
    /// Unlocked percentages scale the two axes independently.
    /// </summary>
    [Fact]
    public void GetOutputSize_ConvertsOnlyPercentages()
    {
        var source = new Size(801, 603);
        var input = new Size(25, 50);

        Assert.Equal(input, ImageResizerWindow.GetOutputSize(source, input, true));
        Assert.Equal(new Size(200, 302), ImageResizerWindow.GetOutputSize(source, input, false));
    }


    /// <summary>
    /// A zero dimension would tell the codec to keep the original axis.
    /// </summary>
    [Theory]
    [InlineData(32, 128, 1, 1)]
    [InlineData(144, 24, 1, 1)]
    [InlineData(32, 32, 1, 1)]
    [InlineData(32, 250, 1, 2)]
    [InlineData(319, 24, 3, 1)]
    public void GetOutputSize_SmallPercentagesKeepAtLeastOnePixel(int w, int h, int expectedWidth, int expectedHeight)
    {
        var result = ImageResizerWindow.GetOutputSize(new Size(w, h), new Size(1, 1), false);
        Assert.Equal(new Size(expectedWidth, expectedHeight), result);
    }


    /// <summary>
    /// The upper bound is inclusive and applies to each output dimension.
    /// </summary>
    [Theory]
    [InlineData(20000, 20000, true, true)]
    [InlineData(20001, 100, false, true)]
    [InlineData(100, 20001, true, false)]
    [InlineData(20001, 20001, false, false)]
    public void ValidateSize_FlagsOversizedDimensions(int w, int h, bool widthValid, bool heightValid)
    {
        Assert.Equal((widthValid, heightValid), ImageResizerWindow.ValidateSize(new Size(w, h)));
    }
}

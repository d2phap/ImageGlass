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
using ImageGlass.Tools;
using System.Text.Json;
using Xunit;

namespace ImageGlass.Lib.Tests.Tools.Builtins.CropImage;


public class CropImageTests
{
    /// <summary>
    /// Presets override the previous custom ratio, including portrait variants.
    /// </summary>
    [Theory]
    [InlineData(SelectionAspectRatio.Ratio1_1, 1, 1)]
    [InlineData(SelectionAspectRatio.Ratio1_2, 1, 2)]
    [InlineData(SelectionAspectRatio.Ratio2_1, 2, 1)]
    [InlineData(SelectionAspectRatio.Ratio2_3, 2, 3)]
    [InlineData(SelectionAspectRatio.Ratio3_2, 3, 2)]
    [InlineData(SelectionAspectRatio.Ratio3_4, 3, 4)]
    [InlineData(SelectionAspectRatio.Ratio4_3, 4, 3)]
    [InlineData(SelectionAspectRatio.Ratio9_16, 9, 16)]
    [InlineData(SelectionAspectRatio.Ratio16_9, 16, 9)]
    [InlineData(SelectionAspectRatio.Original, 2, 3)]
    [InlineData(SelectionAspectRatio.Custom, 5, 7)]
    [InlineData(SelectionAspectRatio.FreeRatio, 5, 7)]
    public void ResolveAspectRatio_UsesSelectedRatio(SelectionAspectRatio ratio, int width, int height)
    {
        var result = CropImageToolControl.ResolveAspectRatio(ratio, new Size(800, 1200), 5, 7);

        Assert.Equal((width, height), result);
    }


    /// <summary>
    /// An incomplete custom ratio uses the source ratio or a square without a source.
    /// </summary>
    [Theory]
    [InlineData(0, 3)]
    [InlineData(4, -1)]
    public void ResolveAspectRatio_HandlesMissingCustomDimension(int width, int height)
    {
        const SelectionAspectRatio ratio = SelectionAspectRatio.Custom;
        Assert.Equal((16, 9), CropImageToolControl.ResolveAspectRatio(ratio, new Size(1920, 1080), width, height));
        Assert.Equal((1, 1), CropImageToolControl.ResolveAspectRatio(ratio, default, width, height));
    }


    /// <summary>
    /// The original ratio stays unchanged until a source is available.
    /// </summary>
    [Fact]
    public void ResolveAspectRatio_WithoutSourceKeepsSavedOriginal()
    {
        var ratio = CropImageToolControl.ResolveAspectRatio(SelectionAspectRatio.Original, default, 3, 4);

        Assert.Equal((3, 4), ratio);
    }


    /// <summary>
    /// Percentages apply to each axis and center on whole source pixels.
    /// </summary>
    [Theory]
    [InlineData(DefaultSelectionType.SelectNone, 0, 0)]
    [InlineData(DefaultSelectionType.Select10Percent, 60, 30)]
    [InlineData(DefaultSelectionType.Select20Percent, 120, 60)]
    [InlineData(DefaultSelectionType.Select25Percent, 150, 75)]
    [InlineData(DefaultSelectionType.Select30Percent, 180, 90)]
    [InlineData(DefaultSelectionType.SelectOneThird, 200, 100)]
    [InlineData(DefaultSelectionType.Select40Percent, 240, 120)]
    [InlineData(DefaultSelectionType.Select50Percent, 300, 150)]
    [InlineData(DefaultSelectionType.Select60Percent, 360, 180)]
    [InlineData(DefaultSelectionType.SelectTwoThirds, 400, 200)]
    [InlineData(DefaultSelectionType.Select70Percent, 420, 210)]
    [InlineData(DefaultSelectionType.Select75Percent, 450, 225)]
    [InlineData(DefaultSelectionType.Select80Percent, 480, 240)]
    [InlineData(DefaultSelectionType.Select90Percent, 540, 270)]
    [InlineData(DefaultSelectionType.SelectAll, 600, 300)]
    public void GetDefaultSelection_CentersPreset(DefaultSelectionType preset, int width, int height)
    {
        var options = new CropImageConfig { InitSelectionType = preset };

        var selection = CropImageToolControl.GetDefaultSelection(new Size(600, 300), options, default);

        Assert.Equal(new Rect(300 - width / 2, 150 - height / 2, width, height), selection);
    }


    /// <summary>
    /// A fixed ratio changes the selected size before centering.
    /// </summary>
    [Theory]
    [InlineData(600, 300, 225, 75)]
    [InlineData(300, 600, 75, 225)]
    public void GetDefaultSelection_FitsSquareToShorterSide(int width, int height, int x, int y)
    {
        var options = new CropImageConfig
        {
            InitSelectionType = DefaultSelectionType.Select50Percent,
            AspectRatio = SelectionAspectRatio.Ratio1_1,
            AspectRatioValues = [1, 1],
        };

        var selection = CropImageToolControl.GetDefaultSelection(new Size(width, height), options, default);

        Assert.Equal(new Rect(x, y, 150, 150), selection);
    }


    /// <summary>
    /// Reusing a selection preserves its origin even when centering is enabled.
    /// </summary>
    [Fact]
    public void GetDefaultSelection_ReusesLastArea()
    {
        var options = new CropImageConfig { InitSelectionType = DefaultSelectionType.UseTheLastSelection };
        var last = new Rect(7, 9, 41, 25);

        Assert.Equal(last, CropImageToolControl.GetDefaultSelection(new Size(200, 100), options, last));
        Assert.Null(CropImageToolControl.GetDefaultSelection(default, options, last));
    }


    /// <summary>
    /// Saved custom coordinates and ratio values survive the tool settings format.
    /// </summary>
    [Fact]
    public void GetDefaultSelection_RestoresCustomAreaAndClampsNegativeOrigin()
    {
        var options = new CropImageConfig
        {
            InitSelectionType = DefaultSelectionType.CustomArea,
            InitSelectedArea = new Rect(-3, 5, 32, 18),
            AutoCenterSelection = false,
            CloseAfterSaved = true,
            AspectRatio = SelectionAspectRatio.Custom,
            AspectRatioValues = [16, 9],
        };
        var type = CropImageConfigJsonContext.Default.CropImageConfig;
        var json = JsonSerializer.SerializeToElement(options, type);
        Assert.Equal("16;9", json.GetProperty("AspectRatioValues").GetString());
        Assert.Equal("-3;5;32;18", json.GetProperty("InitSelectedArea").GetString());

        var saved = json.Deserialize(type);
        Assert.NotNull(saved);
        Assert.True(saved.CloseAfterSaved);
        Assert.Equal(SelectionAspectRatio.Custom, saved.AspectRatio);
        Assert.Equal(new Rect(0, 5, 32, 18), CropImageToolControl.GetDefaultSelection(new Size(200, 100), saved, default));
    }
}

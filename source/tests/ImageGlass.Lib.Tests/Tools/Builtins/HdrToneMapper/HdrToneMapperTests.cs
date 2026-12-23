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
using Avalonia.Layout;
using ImageGlass.Common.Photoing;
using ImageGlass.Tools;
using System.Text.Json;
using Xunit;

namespace ImageGlass.Lib.Tests.Tools.Builtins.HdrToneMapper;


public class HdrToneMapperTests
{
    /// <summary>
    /// An exact fit keeps the wider layout, including the gap before the mode controls.
    /// </summary>
    [Theory]
    [InlineData(590, 4, Orientation.Horizontal)]
    [InlineData(589.5, 2, Orientation.Horizontal)]
    [InlineData(390, 2, Orientation.Horizontal)]
    [InlineData(389.5, 2, Orientation.Vertical)]
    [InlineData(310, 2, Orientation.Vertical)]
    [InlineData(309.5, 1, Orientation.Vertical)]
    [InlineData(0, 1, Orientation.Vertical)]
    public void GetLayout_UsesWidestFit(double available, int columns, Orientation orientation)
    {
        var layout = HdrToneMapperToolControl.GetLayout(available, 100, 10, 180, 100);

        Assert.Equal((columns, orientation), layout);
    }


    /// <summary>
    /// Resetting saved slider values preserves the mode, including pass-through.
    /// </summary>
    [Theory]
    [InlineData(HdrToneMappingMode.None)]
    [InlineData(HdrToneMappingMode.BT2408)]
    [InlineData(HdrToneMappingMode.Reinhard)]
    [InlineData(HdrToneMappingMode.ACES)]
    public void ResetSliders_KeepsSavedMode(HdrToneMappingMode mode)
    {
        var options = new HdrToneMappingOptions
        {
            Mode = mode,
            Exposure = -1.2,
            ReferenceWhiteNits = 300,
            HighlightCompression = 0.75,
            Saturation = 1.3,
        };
        var type = HdrToneMappingOptionsJsonContext.Default.HdrToneMappingOptions;
        var saved = JsonSerializer.SerializeToElement(options, type).Deserialize(type);
        Assert.NotNull(saved);
        Assert.Equal(options, saved);

        var result = HdrToneMapperToolControl.ResetSliders(saved);

        Assert.Equal(new HdrToneMappingOptions { Mode = mode }, result);
    }
}

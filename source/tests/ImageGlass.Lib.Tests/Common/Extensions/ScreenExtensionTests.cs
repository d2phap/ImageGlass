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
using ImageGlass.Common.Extensions;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Extensions;


public sealed class ScreenExtensionTests
{
    /// <summary>
    /// A 12 by 9 inch panel has a 15 inch diagonal in either orientation.
    /// </summary>
    [Theory]
    [InlineData(1200, 900, 304.8, 228.6, 100)]
    [InlineData(900, 1200, 304.8, 228.6, 100)]
    [InlineData(1200, 900, 228.6, 304.8, 100)]
    [InlineData(2400, 1800, 304.8, 228.6, 200)]
    public void CalculatePhysicalDpi_UsesPixelsAndMillimeters(int width, int height,
        double widthMm, double heightMm, double dpi)
    {
        var result = Screen_Exts.CalculatePhysicalDpi(new PixelSize(width, height), new Size(widthMm, heightMm));

        Assert.NotNull(result);
        Assert.Equal(dpi, result.Value, 9);
    }


    /// <summary>
    /// The caller can fall back to logical scaling when the monitor reports no size.
    /// </summary>
    [Fact]
    public void CalculatePhysicalDpi_HandlesMissingMonitorData()
    {
        Assert.Null(Screen_Exts.CalculatePhysicalDpi(new PixelSize(1920, 1080), null));
    }


    /// <summary>
    /// Invalid display data cannot provide a physical scale.
    /// </summary>
    [Theory]
    [InlineData(0, 300)]
    [InlineData(300, 0)]
    [InlineData(-1, 300)]
    [InlineData(300, -1)]
    [InlineData(double.NaN, 300)]
    [InlineData(300, double.NaN)]
    [InlineData(double.PositiveInfinity, 300)]
    [InlineData(300, double.PositiveInfinity)]
    [InlineData(double.Epsilon, double.Epsilon)]
    [InlineData(double.MaxValue, double.MaxValue)]
    public void CalculatePhysicalDpi_RejectsInvalidMillimeters(double widthMm, double heightMm)
    {
        var size = new Size(widthMm, heightMm);
        Assert.Null(Screen_Exts.CalculatePhysicalDpi(new PixelSize(1920, 1080), size));
    }


    /// <summary>
    /// An inactive display has no usable resolution.
    /// </summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 800)]
    [InlineData(1200, 0)]
    [InlineData(-1200, 800)]
    [InlineData(1200, -800)]
    public void CalculatePhysicalDpi_RejectsInvalidResolution(int width, int height)
    {
        var pixels = new PixelSize(width, height);
        Assert.Null(Screen_Exts.CalculatePhysicalDpi(pixels, new Size(304.8, 228.6)));
    }
}

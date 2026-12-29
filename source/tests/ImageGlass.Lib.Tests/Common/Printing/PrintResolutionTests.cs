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
using ImageGlass.Common.Photoing;
using ImageGlass.Common.Printing;
using SkiaSharp;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Printing;


public class PrintResolutionTests
{
    private static readonly SKRect Cell = SKRect.Create(0, 0, 400, 600);


    [Theory]
    [InlineData(150, false, 144, 72, false)]
    [InlineData(75, false, 144, 144, false)]
    [InlineData(75, true, 144, 144, false)]
    [InlineData(100, true, 108, 144, true)]
    [InlineData(50, true, 144, 216, false)]
    public void ActualSize_UsesPhysicalDimensions(float y, bool autoRotate, int width, int height, bool turn)
    {
        var options = new PrintRenderOptions
        {
            Fit = PrintFitMode.ActualSize,
            AutoRotate = autoRotate,
            ImageDpi = 150,
            ImageDpiY = y,
        };
        var (dest, rotate) = options.PlaceRaster(Cell, new SKSize(300, 150));

        Assert.Equal(turn, rotate);
        Assert.Equal(width, dest.Width, 3);
        Assert.Equal(height, dest.Height, 3);
        Assert.Equal(Cell.MidX, dest.MidX);
        Assert.Equal(Cell.MidY, dest.MidY);
    }


    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ActualSize_AutoOrientationUsesThePrintedAspect(bool autoRotate)
    {
        var options = new PrintRenderOptions
        {
            Fit = PrintFitMode.ActualSize,
            AutoRotate = autoRotate,
            ImageDpi = 200,
            ImageDpiY = 100,
        };
        var layout = PrintLayoutEngine.Paginate(new PrintLayoutInput
        {
            Layout = PrintLayouts.FullPage,
            Paper = new PaperInfo("Letter", "Letter", new SKSize(612, 792)),
            ItemCount = 1,
            FirstItemAspect = options.GetRasterAspect(1200f / 900),
            Orientation = PrintOrientation.Auto,
            Margins = PrintMarginPreset.Normal,
        });

        Assert.False(layout.IsLandscape);
        var rect = layout.Pages[0].Cells[0].ImageRectPt;
        var (dest, rotate) = options.PlaceRaster(rect, new SKSize(1200, 900));
        Assert.False(rotate);
        Assert.Equal(432, dest.Width, 3);
        Assert.Equal(648, dest.Height, 3);
        Assert.True(rect.Contains(dest));
    }


    [Theory]
    [InlineData(PrintFitMode.Fill)]
    [InlineData(PrintFitMode.Fit)]
    public void ScaledPrints_KeepTheirPixelAspect(PrintFitMode fit)
    {
        var options = new PrintRenderOptions { Fit = fit, ImageDpi = 150, ImageDpiY = 75 };
        var size = new SKSize(300, 150);
        Assert.Equal(2, options.GetRasterAspect(2));
        Assert.Equal(PrintLayoutEngine.PlaceImage(Cell, size, fit, true, 150), options.PlaceRaster(Cell, size));
    }


    [Fact]
    public void ImageDpi_FollowsOrientationAndFallsBackForMissingValues()
    {
        Assert.Equal((96f, 96f), PrintRenderOptions.GetImageDpi(null, false));
        using var meta = new PhotoMetadata { DpiX = 150, DpiY = 0 };
        Assert.Equal((150f, 150f), PrintRenderOptions.GetImageDpi(meta, false));

        meta.DpiY = 75;
        Assert.Equal((75f, 150f), PrintRenderOptions.GetImageDpi(meta, true));
        meta.Orientation = SKEncodedOrigin.RightTop;
        Assert.Equal((75f, 150f), PrintRenderOptions.GetImageDpi(meta, false));
        Assert.Equal((150f, 75f), PrintRenderOptions.GetImageDpi(meta, true));
    }
}

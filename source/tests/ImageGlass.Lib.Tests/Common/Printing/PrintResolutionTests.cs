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
using ImageGlass.Lib.Tests.Common.Photoing;
using ImageGlass.UI.Viewer;
using ImageMagick;
using SkiaSharp;
using System.Threading.Tasks;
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


    [Fact]
    public void ActualSize_PhysicallySquareImageStaysUpright()
    {
        var options = new PrintRenderOptions
        {
            Fit = PrintFitMode.ActualSize,
            AutoRotate = true,
            ImageDpi = 300,
            ImageDpiY = 144,
        };

        // 432 * (300f / 144) rounds to 899.99994, although both sides are three inches.
        var (dest, rotate) = options.PlaceRaster(Cell, new SKSize(900, 432));

        Assert.False(rotate);
        Assert.Equal(216, dest.Width, 3);
        Assert.Equal(216, dest.Height, 3);
        Assert.Equal(1, options.GetRasterAspect(900f / 432));
        Assert.True(options.PlaceRaster(Cell, new SKSize(901, 432)).Rotate90);
    }


    [Fact]
    public async Task ActualSize_UsesTheResolutionOfEachTiffPage()
    {
        var token = TestContext.Current.CancellationToken;
        using var files = new PhotoTestFiles();
        var path = files.FileName("pages.tiff");
        using var frames = new MagickImageCollection();
        frames.Add(new MagickImage(MagickColors.Red, 300, 150) { Density = new Density(150, 75, DensityUnit.PixelsPerInch) });
        frames.Add(new MagickImage(MagickColors.Blue, 300, 150) { Density = new Density(150, 150, DensityUnit.PixelsPerInch) });
        frames.Write(path);

        using var photo = new Photo(path);
        await photo.LoadMetadataAsync(false, token: token);
        using var session = new PrintSession(new ViewerImageState(null, PhotoTestFiles.Image(255, 127))
        {
            Photo = photo,
            IsPreview = true,
        });
        session.SetItems([0, 1], PrintRegion.WholeImage);

        var layout = PrintLayoutEngine.Paginate(new PrintLayoutInput
        {
            Layout = PrintLayouts.FullPage,
            Paper = new PaperInfo("Test", "Test", new SKSize(400, 600)),
            ItemCount = session.Count,
            Orientation = PrintOrientation.Portrait,
        });
        var options = new PrintRenderOptions { Fit = PrintFitMode.ActualSize, AutoRotate = false };

        // Use the full page's aspect, not the slightly wider thumbnail.
        Assert.Equal(1, session.GetAspect(0, options));

        // Only the two-inch-tall print reaches 50 points above the center.
        using var bitmap = new SKBitmap(400, 600);
        using var canvas = new SKCanvas(bitmap);
        await PrintPageRenderer.DrawPageAsync(canvas, layout, 0, session, options, token);
        Assert.Equal(SKColors.Red, bitmap.GetPixel(200, 250));
        await PrintPageRenderer.DrawPageAsync(canvas, layout, 1, session, options, token);
        Assert.Equal(SKColors.Blue, bitmap.GetPixel(200, 300));
        Assert.Equal(SKColors.White, bitmap.GetPixel(200, 250));
    }


    [Theory]
    [InlineData(PrintFitMode.ActualSize, 0.75f)]
    [InlineData(PrintFitMode.Fit, 0.3f)]
    [InlineData(PrintFitMode.Fill, 0.3f)]
    public void PageRangeUsesTheSelectedFrameForOrientation(PrintFitMode fit, float expectedAspect)
    {
        using var photo = new Photo("pages.tiff");
        photo.Metadata.FrameCount = 2;
        photo.Metadata.Width = 300;
        photo.Metadata.Height = 150;
        photo.Metadata.Frames =
        [
            new FrameMetadata { Width = 300, Height = 150 },
            new FrameMetadata
            {
                Width = 600, Height = 180,
                Density = new Density(300, 120, DensityUnit.PixelsPerInch),
                Orientation = SKEncodedOrigin.RightTop,
            },
        ];
        using var session = new PrintSession(new ViewerImageState(null, null) { Photo = photo });
        session.SetItems([1], PrintRegion.WholeImage);

        // After rotation page two is 180 by 600 pixels, or 1.5 by 2 inches at actual size.
        Assert.Equal((120f, 300f), session.GetImageDpi(0));
        Assert.Equal(expectedAspect, session.GetAspect(0, new PrintRenderOptions { Fit = fit }));
    }


    /// <summary>
    /// A codec can report the page count but only the first page's dimensions.
    /// </summary>
    [Theory]
    [InlineData(PrintFitMode.Fit, 120, 240, 0)]
    [InlineData(PrintFitMode.Fill, 240, 120, 90)]
    [InlineData(PrintFitMode.ActualSize, 120, 240, 0)]
    [InlineData(PrintFitMode.Fit, 601, 600, 0)]
    [InlineData(PrintFitMode.Fit, 601, 600, 90)]
    public async Task PageRange_ResolvesMissingPageSize(PrintFitMode fit, int width, int height, int rotation)
    {
        var token = TestContext.Current.CancellationToken;
        using var files = new PhotoTestFiles();
        var path = files.FileName("pages.tiff");
        using var frames = new MagickImageCollection();
        frames.Add(new MagickImage(MagickColors.Red, 180, 90));
        frames.Add(new MagickImage(MagickColors.Blue, (uint)width, (uint)height));
        frames.Write(path);

        using var photo = new Photo(path);
        photo.Metadata.FrameCount = 2;
        photo.Metadata.Width = 180;
        photo.Metadata.Height = 90;
        var shown = rotation == 90 ? PhotoTestFiles.Image(90, 180) : PhotoTestFiles.Image(180, 90);
        using var session = new PrintSession(new ViewerImageState(null, shown)
        {
            Photo = photo,
            Orientation = new ImageOrientation(rotation, false),
        });
        var options = new PrintRenderOptions { Fit = fit };
        session.SetItems([1], PrintRegion.WholeImage);
        Assert.Null(session.GetAspect(0, options));

        var load = session.LoadAspectAsync(session.Items[0], 256, token);
        session.SetItems([0], PrintRegion.WholeImage);
        Assert.True(await load);
        Assert.Equal(shown.Width / (float)shown.Height, session.GetAspect(0, options));

        session.SetItems([1], PrintRegion.WholeImage);
        var expected = rotation == 90 ? height / (float)width : width / (float)height;
        Assert.Equal(expected, session.GetAspect(0, options));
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
        Assert.Equal((96f, 96f), PrintSession.GetImageDpi(null, false));
        using var meta = new PhotoMetadata { DpiX = 150, DpiY = 0 };
        Assert.Equal((150f, 150f), PrintSession.GetImageDpi(meta, false));

        meta.DpiY = 75;
        Assert.Equal((75f, 150f), PrintSession.GetImageDpi(meta, true));
        meta.Orientation = SKEncodedOrigin.RightTop;
        Assert.Equal((75f, 150f), PrintSession.GetImageDpi(meta, false));
        Assert.Equal((150f, 75f), PrintSession.GetImageDpi(meta, true));
    }
}

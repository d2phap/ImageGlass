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
using ImageGlass.Common.Extensions;
using ImageGlass.Common.Photoing;
using ImageGlass.UI.Viewer;
using SkiaSharp;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Codecs.SkiaCodecs;


public class SkiaTransformTests
{
    /// <summary>
    /// The six distinct pixels expose both swapped axes and incorrect reflection order.
    /// </summary>
    [Theory]
    [InlineData(SKEncodedOrigin.TopLeft, "123456", 3)]
    [InlineData(SKEncodedOrigin.TopRight, "321654", 3)]
    [InlineData(SKEncodedOrigin.BottomRight, "654321", 3)]
    [InlineData(SKEncodedOrigin.BottomLeft, "456123", 3)]
    [InlineData(SKEncodedOrigin.LeftTop, "142536", 2)]
    [InlineData(SKEncodedOrigin.RightTop, "415263", 2)]
    [InlineData(SKEncodedOrigin.RightBottom, "635241", 2)]
    [InlineData(SKEncodedOrigin.LeftBottom, "362514", 2)]
    public void TryApplyOrientation_ReordersExifPixels(SKEncodedOrigin origin, string expected, int width)
    {
        using var source = Pattern();
        var changed = SkiaCodec.TryApplyOrientation(source, origin, out var output);
        using (output)
        {
            Assert.Equal(origin != SKEncodedOrigin.TopLeft, changed);
            Assert.Equal(width, (output ?? source).Width);
            Assert.Equal(expected, Order(output ?? source));
            Assert.Equal("123456", Order(source));
        }

        Assert.Equal(origin, MagickCodec.ToSkiaOrientation(SkiaCodec.ToMagickOrientation(origin)));
    }


    /// <summary>
    /// Explicit edits must produce the same pixel order as the canonical orientation.
    /// </summary>
    [Theory]
    [InlineData(90, false, "415263")]
    [InlineData(180, false, "654321")]
    [InlineData(270, false, "362514")]
    [InlineData(0, true, "321654")]
    [InlineData(90, true, "635241")]
    [InlineData(180, true, "456123")]
    [InlineData(270, true, "142536")]
    public void OrientImage_AppliesReflectionBeforeRotation(int degrees, bool mirrored, string expected)
    {
        using var source = Pattern();
        var orientation = new ImageOrientation(degrees, mirrored);
        using var edited = SkiaCodec.OrientImage(source, orientation);
        Assert.NotNull(edited);
        Assert.Equal(expected, Order(edited));

        using var transformed = SkiaCodec.TransformImage(source, new PhotoTransform { Orientation = orientation });
        Assert.NotNull(transformed);
        Assert.Equal(expected, Order(transformed));
    }


    /// <summary>
    /// An arbitrary rotation must contain the entire source without an extra pixel at quarter turns.
    /// </summary>
    [Theory]
    [InlineData(-90, 3, 6)]
    [InlineData(450, 3, 6)]
    [InlineData(180, 6, 3)]
    [InlineData(45, 7, 7)]
    public void RotateImage_ComputesOutputBounds(double degrees, int w, int h)
    {
        using var source = PhotoTestFiles.Image();
        using var rotated = SkiaCodec.RotateImage(source, degrees);
        Assert.NotNull(rotated);
        Assert.Equal((w, h), (rotated.Width, rotated.Height));
    }


    /// <summary>
    /// Combined flips must reflect around both center lines.
    /// </summary>
    [Theory]
    [InlineData(FlipOptions.Horizontal, "321654")]
    [InlineData(FlipOptions.Vertical, "456123")]
    [InlineData(FlipOptions.Horizontal | FlipOptions.Vertical, "654321")]
    public void FlipImage_UsesImageAxes(FlipOptions flips, string expected)
    {
        using var source = Pattern();
        using var result = SkiaCodec.FlipImage(source, flips);
        Assert.NotNull(result);
        Assert.Equal(expected, Order(result));
    }


    /// <summary>
    /// A single color channel is displayed as luminance while combined channels retain their colors.
    /// </summary>
    [Theory]
    [InlineData(ColorChannels.R, 60, 60, 60)]
    [InlineData(ColorChannels.G, 120, 120, 120)]
    [InlineData(ColorChannels.B, 180, 180, 180)]
    [InlineData(ColorChannels.A, 255, 255, 255)]
    [InlineData(ColorChannels.R | ColorChannels.G, 60, 120, 0)]
    [InlineData(ColorChannels.RGB, 60, 120, 180)]
    [InlineData(ColorChannels.RGBA, 60, 120, 180)]
    public void FilterImageColorChannels_MapsChannels(ColorChannels channels, byte r, byte g, byte b)
    {
        using var source = PhotoTestFiles.Image(color: new SKColor(60, 120, 180));
        using var result = SkiaCodec.FilterImageColorChannels(source, channels);
        using var pixels = SKBitmap.FromImage(result);
        Assert.Equal(new SKColor(r, g, b), pixels.GetPixel(0, 0));
    }


    /// <summary>
    /// Dropping alpha blends onto black while alpha-only rendering exposes opacity as gray.
    /// </summary>
    [Theory]
    [InlineData(ColorChannels.RA, 255, 128)]
    [InlineData(ColorChannels.GA, 0, 128)]
    [InlineData(ColorChannels.BA, 0, 128)]
    [InlineData(ColorChannels.R, 128, 255)]
    [InlineData(ColorChannels.A, 128, 255)]
    public void FilterImageColorChannels_PreservesOrCompositesAlpha(ColorChannels channels, byte gray, byte alpha)
    {
        using var source = PhotoTestFiles.Image(color: new SKColor(255, 0, 0, 128));
        using var result = SkiaCodec.FilterImageColorChannels(source, channels);
        using var pixels = SKBitmap.FromImage(result);
        Assert.Equal(new SKColor(gray, gray, gray, alpha), pixels.GetPixel(0, 0));
    }


    /// <summary>
    /// Filtering precedes inversion and the input stays available for another edit.
    /// </summary>
    [Fact]
    public void ApplyImageEdits_ComposesAllOperations()
    {
        using var source = Pattern();
        using var edited = SkiaCodec.ApplyImageEdits(source, ColorChannels.R, true, new(90, false));
        using var pixels = SKBitmap.FromImage(edited);
        Assert.Equal((2, 3), (pixels.Width, pixels.Height));
        Assert.Equal(new SKColor(251, 251, 251), pixels.GetPixel(0, 0));
        using var inverted = SkiaCodec.TransformImage(source, new PhotoTransform { IsColorInverted = true });
        using var colors = SKBitmap.FromImage(inverted);
        Assert.Equal(new SKColor(254, 255, 255), colors.GetPixel(0, 0));
        Assert.Equal("123456", Order(source));
    }


    /// <summary>
    /// Identity operations signal that the caller should keep its original image.
    /// </summary>
    [Fact]
    public void IdentityEdits_ReturnNoReplacement()
    {
        using var source = Pattern();
        Assert.Null(SkiaCodec.ApplyImageEdits(source, ColorChannels.RGBA, false, ImageOrientation.Identity));
        Assert.Null(SkiaCodec.TransformImage(source, new()));
        Assert.Null(SkiaCodec.OrientImage(source, ImageOrientation.Identity));
        Assert.Null(SkiaCodec.RotateImage(source, -360));
        Assert.Null(SkiaCodec.FlipImage(source, FlipOptions.None));
        Assert.False(SkiaCodec.TryApplyOrientation(source, null, out var output));
        Assert.Null(output);
        Assert.False(source.IsDisposed());
        source.Dispose();
        Assert.Null(SkiaCodec.InvertImageColors(source));
        Assert.Null(SkiaCodec.FilterImageColorChannels(source, ColorChannels.R));
        Assert.Null(SkiaCodec.CopyImage(source));
    }


    /// <summary>
    /// Sampling settings preserve independent magnification and mipmap choices.
    /// </summary>
    [Theory]
    [InlineData(ImageInterpolation.Nearest, SKFilterMode.Nearest, SKMipmapMode.None)]
    [InlineData(ImageInterpolation.NearestMipmapNearest, SKFilterMode.Nearest, SKMipmapMode.Nearest)]
    [InlineData(ImageInterpolation.NearestMipmapLinear, SKFilterMode.Nearest, SKMipmapMode.Linear)]
    [InlineData(ImageInterpolation.Linear, SKFilterMode.Linear, SKMipmapMode.None)]
    [InlineData(ImageInterpolation.LinearMipmapNearest, SKFilterMode.Linear, SKMipmapMode.Nearest)]
    [InlineData(ImageInterpolation.LinearMipmapLinear, SKFilterMode.Linear, SKMipmapMode.Linear)]
    public void ToSamplingOptions_MapsBothFilters(ImageInterpolation interpolation, SKFilterMode filter, SKMipmapMode mipmap)
    {
        Assert.Equal(new SKSamplingOptions(filter, mipmap), interpolation.ToSamplingOptions());
    }


    /// <summary>
    /// The two cubic kernels must remain distinguishable.
    /// </summary>
    [Fact]
    public void ToSamplingOptions_SelectsCubicKernels()
    {
        Assert.Equal(new SKSamplingOptions(SKCubicResampler.Mitchell), ImageInterpolation.CubicMitchell.ToSamplingOptions());
        Assert.Equal(new SKSamplingOptions(SKCubicResampler.CatmullRom), ImageInterpolation.CubicCatmullRom.ToSamplingOptions());
    }


    /// <summary>
    /// Scale-down caps the long axis and keeps even very thin images at least one pixel wide.
    /// </summary>
    [Theory]
    [InlineData(12, 6, 4, 4, 2)]
    [InlineData(1, 20, 2, 1, 2)]
    [InlineData(12, 6, 12, 0, 0)]
    [InlineData(12, 6, 0, 0, 0)]
    public void ScaleDown_AvoidsEnlargement(int w, int h, int size, int expectedW, int expectedH)
    {
        using var source = PhotoTestFiles.Image(w, h);
        using var scaled = SkiaCodec.ScaleDown(source, size);
        Assert.Equal((expectedW, expectedH), (scaled?.Width ?? 0, scaled?.Height ?? 0));
    }


    /// <summary>
    /// Size-only requests keep aspect ratio while an explicit width and height may stretch the image.
    /// </summary>
    [Fact]
    public async Task ResizeAsync_RespectsBothSizingModesAndCancellation()
    {
        var token = TestContext.Current.CancellationToken;
        using var source = PhotoTestFiles.Image(12, 6);
        using var scaled = await SkiaCodec.ResizeAsync(source, 4, token: token);
        Assert.NotNull(scaled);
        Assert.Equal((4, 2), (scaled.Width, scaled.Height));
        using var stretched = await SkiaCodec.ResizeAsync(scaled, 7, 9, token: token);
        Assert.NotNull(stretched);
        Assert.Equal((7, 9), (stretched.Width, stretched.Height));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
        cancel.Cancel();
        Assert.Null(await SkiaCodec.ResizeAsync(source, 4, token: cancel.Token));
    }


    /// <summary>
    /// Produces the asymmetric two-row pattern 123 / 456.
    /// </summary>
    private static SKImage Pattern()
    {
        using var bitmap = new SKBitmap(3, 2);
        bitmap.Pixels = Enumerable.Range(1, 6).Select(i => new SKColor((byte)i, 0, 0)).ToArray();
        return SKImage.FromBitmap(bitmap);
    }


    /// <summary>
    /// Reads pixel labels in display order.
    /// </summary>
    private static string Order(SKImage image)
    {
        using var bitmap = SKBitmap.FromImage(image);
        return string.Concat(bitmap.Pixels.Select(p => p.Red));
    }
}

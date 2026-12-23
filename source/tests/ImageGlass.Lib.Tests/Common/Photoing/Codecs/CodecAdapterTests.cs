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
using ImageMagick;
using SkiaSharp;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Codecs;


public class CodecAdapterTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;


    /// <summary>
    /// Skia accepts a supported still only when it can honor the required display profile.
    /// </summary>
    [Theory]
    [InlineData("test.PNG", true, false, false, true)]
    [InlineData("test.PNG", false, false, false, false)]
    [InlineData("test.PNG", true, true, false, false)]
    [InlineData("test.PNG", true, false, true, false)]
    [InlineData("test.unknown", true, false, false, false)]
    public void SkiaSelection_RespectsVectorProfileAndPreviewPolicy(string name, bool supported, bool vector, bool preview, bool expected)
    {
        using var files = new PhotoTestFiles();
        var path = files.Png(name);
        using var meta = new PhotoMetadata(path) { IsVector = vector, FrameCount = 1 };
        using var codec = new SkiaCodecAdapter();
        var context = new CodecSelectionContext { IsDestColorProfileSupported = supported, LoadOtherThumbnailOnly = preview };

        Assert.True(codec.CanLoadMetadata(path));
        Assert.Equal(expected, codec.CanDecode(meta, context));
        Assert.False(codec.CanLoadMetadata(""));
        Assert.False(codec.CanLoadMetadata("file.svg"));
    }


    /// <summary>
    /// Embedded previews must satisfy both thresholds regardless of the camera file extension.
    /// </summary>
    [Theory]
    [InlineData(6, 3, true)]
    [InlineData(7, 3, false)]
    [InlineData(6, 4, false)]
    public void SkiaSelection_ProbesRawPreviewDimensions(int width, int height, bool expected)
    {
        using var files = new PhotoTestFiles();
        using var meta = new PhotoMetadata(files.Png("preview.raw"));
        using var codec = new SkiaCodecAdapter();

        var result = codec.CanDecode(meta, new CodecSelectionContext
        {
            LoadRawThumbnailOnly = true,
            IsDestColorProfileSupported = true,
            PreviewMinWidth = width,
            PreviewMinHeight = height,
        });

        Assert.Equal(expected, result);
    }


    /// <summary>
    /// Multi-frame sources still require Skia when the monitor profile is unsupported.
    /// </summary>
    [Fact]
    public async Task SkiaDecode_AnimatedGifRetainsFramesAfterSourceDeletion()
    {
        using var files = new PhotoTestFiles();
        var path = files.FileName("animated.gif");
        using (var frames = new MagickImageCollection())
        {
            frames.Add(new MagickImage(MagickColors.Red, 4, 2) { AnimationDelay = 5 });
            frames.Add(new MagickImage(MagickColors.Blue, 4, 2) { AnimationDelay = 8 });
            frames.Write(path);
        }

        using var codec = new SkiaCodecAdapter();
        using var meta = await codec.LoadMetadataAsync(path, cancellationToken: Token);
        Assert.True(meta.CanAnimate);
        Assert.Equal(2u, meta.FrameCount);
        Assert.Equal(50, meta.Frames[0].Animation!.Value.Duration);
        Assert.Equal(80, meta.Frames[1].Animation!.Value.Duration);
        Assert.True(codec.CanDecode(meta, new()));

        using var decoded = await codec.DecodeAsync(meta, new(), new(), Token);
        Assert.Equal(CodecContentKind.Animation, decoded.ContentKind);
        var animator = Assert.IsType<SkiaAnimator>(decoded.Animator);
        File.Delete(path);
        using var pixels = SKBitmap.FromImage(animator.GetRenderedFrameBitmap(1));
        Assert.Equal(SKColors.Blue, pixels.GetPixel(1, 1));
        decoded.Dispose();
        Assert.True(animator.IsDisposed);
    }


    /// <summary>
    /// Both built-in raster paths produce an owned image that survives decoder output disposal.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RasterAdapter_DecodesPixelsAndReportsDimensions(bool skia)
    {
        using var files = new PhotoTestFiles();
        var path = files.Png();
        using ICodec adapter = skia ? new SkiaCodecAdapter() : new MagickCodecAdapter();
        var options = new PhotoReadOptions { SkipDisplayProfile = true };
        var context = new CodecSelectionContext { IsDestColorProfileSupported = true };
        Assert.True(adapter.CanLoadMetadata(path));
        using var meta = await adapter.LoadMetadataAsync(path, options, Token);
        Assert.Equal((6u, 3u), (meta.Width, meta.Height));
        Assert.True(adapter.CanDecode(meta, context));
        using var result = await adapter.DecodeAsync(meta, options, context, Token);
        Assert.Equal(CodecContentKind.StaticRaster, result.ContentKind);
        Assert.Equal(adapter.CodecId, result.CodecId);
        Assert.Equal(1, result.DecodeScale);
        var frame = Assert.IsType<SKImage>(result.SingleFrame);
        using var pixels = SKBitmap.FromImage(frame);
        Assert.Equal(SKColors.Red, pixels.GetPixel(2, 1));
        result.Dispose();
        Assert.True(frame.IsDisposed());
    }


    /// <summary>
    /// Only Magick advertises single-frame encoding and none of the built-ins claims plugin batch encoding.
    /// </summary>
    [Theory]
    [InlineData("skia", false)]
    [InlineData("svg", false)]
    [InlineData("magick", true)]
    public async Task Encode_CapabilityMatchesTheActualResponse(string kind, bool supported)
    {
        using var files = new PhotoTestFiles();
        var path = files.FileName("export.png");
        using var source = PhotoTestFiles.Image();
        using ICodec codec = kind switch
        {
            "svg" => new SvgCodecAdapter(),
            "skia" => new SkiaCodecAdapter(),
            _ => new MagickCodecAdapter(),
        };
        var context = CodecEncodeContext.Default;
        Assert.Equal(supported, codec.SupportsEncoding);
        Assert.Equal(supported, codec.CanEncode(path, context));
        Assert.False(codec.CanEncodeMultiFrame(path, context));
        var request = new CodecEncodeRequest { DestFilePath = path, Source = source, Quality = 95 };
        var result = await codec.EncodeAsync(request, Token);
        Assert.Equal(supported, result.Succeeded);
        Assert.Equal(!supported, result.Unsupported);
        Assert.Equal(supported, File.Exists(path));
        Assert.False(source.IsDisposed());
        var multi = await codec.EncodeMultiFrameAsync(new()
        {
            DestFilePath = path,
            FrameCount = 2,
            GetFrameAsync = (_, _) => throw new InvalidOperationException(),
        }, Token);
        Assert.True(multi.Unsupported);
    }


    /// <summary>
    /// A supported but unwritable path is an error, distinct from a declined output format.
    /// </summary>
    [Theory]
    [InlineData("unknown.igxyz", true)]
    [InlineData("missing/export.png", false)]
    public async Task MagickEncode_DistinguishesUnsupportedFormatsFromWriteErrors(string name, bool unsupported)
    {
        using var files = new PhotoTestFiles();
        using var codec = new MagickCodecAdapter();
        using var source = PhotoTestFiles.Image();
        var result = await codec.EncodeAsync(new() { Source = source, DestFilePath = files.FileName(name) }, Token);

        Assert.False(result.Succeeded);
        Assert.Equal(unsupported, result.Unsupported);
        if (!unsupported) Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }
}

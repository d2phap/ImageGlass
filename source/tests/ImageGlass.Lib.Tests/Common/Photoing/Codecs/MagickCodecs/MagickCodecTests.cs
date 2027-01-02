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
using ImageMagick;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Codecs.MagickCodecs;


public class MagickCodecTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static PhotoReadOptions Options => new() { SkipDisplayProfile = true };


    /// <summary>
    /// Missing resolution or undecodable preview data falls back to the full file.
    /// </summary>
    [Theory]
    [InlineData(4, false, 4)]
    [InlineData(5, false, 8)]
    [InlineData(4, true, 8)]
    public async Task DecodeImageAsync_UsesOnlySuitableRawPreviews(int minWidth, bool corrupt, uint width)
    {
        using var files = new PhotoTestFiles();
        byte[] bytes = corrupt ? [0, 1] : File.ReadAllBytes(files.Png("preview.png", 4, 2));
        using var meta = new PhotoMetadata(files.Png(width: 8, height: 4))
        {
            PreviewWidth = 4,
            PreviewHeight = 2,
            RawThumbnail = new ImageProfile("dng:thumbnail", bytes),
        };
        var options = Options with { OnlyLoadRawPreview = true, PreviewMinWidth = minWidth, PreviewMinHeight = 2 };
        using var output = await MagickCodec.DecodeImageAsync(meta, options, null, null, Token);

        Assert.NotNull(output.SingleFrame);
        Assert.Equal(width, output.SingleFrame.Width);
    }


    /// <summary>
    /// Only SVG formats request transparent backgrounds.
    /// </summary>
    [Theory]
    [InlineData("drawing.SvG", MagickFormat.Rsvg, true)]
    [InlineData("drawing.svgz", MagickFormat.Svgz, true)]
    [InlineData("animation.apng", MagickFormat.APng, false)]
    public void ParseSettings_OverridesFormat(string path, MagickFormat format, bool transparent)
    {
        var settings = MagickCodec.ParseSettings(null, false, path);

        Assert.Equal(format, settings.Format);
        Assert.Equal(transparent, MagickColors.Transparent.Equals(settings.BackgroundColor));
        Assert.True(settings.SyncImageWithExifProfile);
        Assert.True(settings.SyncImageWithTiffProperties);
    }


    /// <summary>
    /// The JPEG size hint needs both dimensions, and a negative index requests all pages.
    /// </summary>
    [Fact]
    public void ParseSettings_SeparatesPageSelectionAndSizeHints()
    {
        var options = new PhotoReadOptions { Width = 40, Height = 20, FrameIndex = 3 };
        var single = MagickCodec.ParseSettings(options, false, "file.Jfif");
        Assert.Equal(3u, single.FrameIndex);
        Assert.Equal(1u, single.FrameCount);
        Assert.Equal(40u, single.Width);
        Assert.Equal(20u, single.Height);
        Assert.Equal("40x20", single.GetDefine(MagickFormat.Jpeg, "size"));

        var all = MagickCodec.ParseSettings(options with { Height = 0, FrameIndex = -1 }, false, "file.jpg");
        Assert.Null(all.FrameIndex);
        Assert.Null(all.FrameCount);
        Assert.Null(all.Width);
        Assert.Null(all.GetDefine(MagickFormat.Jpeg, "size"));
    }


    /// <summary>
    /// Codec-specific options survive the shared BMP and RAW settings.
    /// </summary>
    [Theory]
    [InlineData("test.heic", false, MagickFormat.Heic, "max-items", "2000")]
    [InlineData("test.heic", false, MagickFormat.Heic, "max-children-per-box", "500")]
    [InlineData("test.jp2", false, MagickFormat.Jp2, "quality-layers", "100")]
    [InlineData("test.tiff", true, MagickFormat.Tiff, "write-layers", "true")]
    [InlineData("test.tif", false, MagickFormat.Tiff, "write-layers", null)]
    [InlineData("test.webp", true, MagickFormat.WebP, "lossless", "true")]
    [InlineData("test.webp", false, MagickFormat.WebP, "lossless", null)]
    public void ParseSettings_SetsFormatDefines(string path, bool write, MagickFormat format, string key, string? expected)
    {
        var settings = MagickCodec.ParseSettings(null, write, path);

        Assert.Equal(expected, settings.GetDefine(format, key), ignoreCase: true);
        Assert.Equal("true", settings.GetDefine(MagickFormat.Bmp, "ignore-filesize"), ignoreCase: true);
    }


    /// <summary>
    /// The PNG compression level is bounded independently of image quality.
    /// </summary>
    [Theory]
    [InlineData("out.png", 0, "1")]
    [InlineData("out.PNG", 45, "4")]
    [InlineData("out.png", 100, "6")]
    [InlineData("out.jpg", 80, null)]
    public void SetPngCompressionLevel_ClampsZlibLevel(string path, uint quality, string? expected)
    {
        using var image = new MagickImage(MagickColors.Red, 1, 1);
        MagickCodec.SetPngCompressionLevel(image, path, quality);
        Assert.Equal(expected, image.Settings.GetDefine(MagickFormat.Png, "compression-level"));
    }


    /// <summary>
    /// All eight EXIF orientations retain the same corner in Skia.
    /// </summary>
    [Fact]
    public void ToSkiaOrientation_MapsExifValuesAndDefaults()
    {
        for (var value = 1; value <= 8; value++)
        {
            Assert.Equal((SKEncodedOrigin)value, MagickCodec.ToSkiaOrientation((Orientation)value));
        }
        Assert.Equal(SKEncodedOrigin.Default, MagickCodec.ToSkiaOrientation(Orientation.Undefined));
    }


    /// <summary>
    /// Camera exposure, aperture and focal length can all be fractional.
    /// </summary>
    [Fact]
    public async Task LoadMetadataAsync_PreservesRationalsAndRotatedDimensions()
    {
        var profile = new ExifProfile();
        profile.SetValue(ExifTag.ExposureTime, new Rational(1, 125));
        profile.SetValue(ExifTag.FNumber, new Rational(28, 10));
        profile.SetValue(ExifTag.FocalLength, new Rational(355, 10));
        profile.SetValue(ExifTag.Model, "Camera");
        using var frames = new MagickImageCollection();
        frames.Add(new MagickImage(MagickColors.Red, 6, 3) { Orientation = Orientation.RightTop });
        frames[0].SetProfile(profile);
        frames[0].SetProfile(ColorProfiles.AdobeRGB1998);
        using var meta = new PhotoMetadata();

        Assert.Same(meta, await MagickCodec.LoadMetadataAsync(meta, frames, token: Token));
        Assert.Equal((6u, 3u), (meta.OriginalWidth, meta.OriginalHeight));
        Assert.Equal((3u, 6u), (meta.Width, meta.Height));
        Assert.Equal(SKEncodedOrigin.RightTop, meta.Orientation);
        Assert.Equal("Camera", meta.ExifModel);
        Assert.Equal(0.008f, meta.ExifExposureTime);
        Assert.Equal(2.8f, meta.ExifFNumber);
        Assert.Equal(35.5f, meta.ExifFocalLength);
        Assert.NotNull(meta.MagickColorProfile);
        Assert.NotNull(meta.SkiaColorSpace);
    }


    /// <summary>
    /// Icon selection prefers the largest area while ordinary pages follow the requested index.
    /// </summary>
    [Theory]
    [InlineData("test.ico", 0, 1, 32)]
    [InlineData("test.cur", 2, 1, 32)]
    [InlineData("test.tiff", 1, 0, 32)]
    [InlineData("test.tiff", -1, 0, 16)]
    [InlineData("test.tiff", 9, 0, 8)]
    public async Task LoadMetadataAsync_ChoosesRepresentativeFrame(string name, int index, int expectedIndex, uint width)
    {
        using var files = new PhotoTestFiles();
        var path = files.FileName(name);
        using var frames = new MagickImageCollection();
        foreach (var size in new uint[] { 8, 32, 16 })
        {
            frames.Add(new MagickImage(MagickColors.Blue, size, size));
        }

        frames.Write(path, name.EndsWith(".tiff", StringComparison.Ordinal) ? MagickFormat.Tiff : MagickFormat.Ico);
        using var meta = new PhotoMetadata(path);
        await MagickCodec.LoadMetadataAsync(meta, frames, Options with { FrameIndex = index }, Token);

        Assert.Equal(3u, meta.FrameCount);
        Assert.Equal(expectedIndex, meta.DefaultFrameIndex);
        Assert.Equal(width, meta.Width);
        Assert.Equal(16u, meta.Frames[2].Width);
    }


    /// <summary>
    /// Pinging the file and its bytes includes all pages even when decoding a single page.
    /// </summary>
    [Fact]
    public async Task LoadMetadataAsync_ReportsEveryPageFromFileAndBytes()
    {
        using var files = new PhotoTestFiles();
        var path = WritePages(files);
        using var fromFile = await MagickCodec.LoadMetadataAsync(path, token: Token);
        using var fromBytes = await MagickCodec.LoadMetadataAsync(File.ReadAllBytes(path), token: Token);

        Assert.Equal(2u, fromFile.FrameCount);
        Assert.Equal(fromFile.FrameCount, fromBytes.FrameCount);
        Assert.Equal(fromFile.Frames[1].Width, fromBytes.Frames[1].Width);
    }


    /// <summary>
    /// A thumbnail is constrained to its bounding box and never enlarged.
    /// </summary>
    [Theory]
    [InlineData(4, 4, 4, 2)]
    [InlineData(20, 20, 8, 4)]
    public async Task DecodeImageAsync_SizesSingleFrame(uint width, uint height, uint expectedWidth, uint expectedHeight)
    {
        using var files = new PhotoTestFiles();
        using var meta = new PhotoMetadata(files.Png(width: 8, height: 4));
        var options = Options with { Width = width, Height = height };
        using var output = await MagickCodec.DecodeImageAsync(meta, options, null, null, Token);

        Assert.Null(output.MultiFrames);
        Assert.NotNull(output.SingleFrame);
        Assert.Equal((expectedWidth, expectedHeight), (output.SingleFrame.Width, output.SingleFrame.Height));
    }


    /// <summary>
    /// A page edit can target one frame or the entire sequence.
    /// </summary>
    [Theory]
    [InlineData(1, 6)]
    [InlineData(-1, 3)]
    public async Task DecodeImageAsync_AppliesEditsOnlyToRequestedFrames(int index, uint firstWidth)
    {
        using var files = new PhotoTestFiles();
        using var meta = new PhotoMetadata(WritePages(files));
        var transform = new PhotoTransform { FrameIndex = index, Rotation = 90, IsColorInverted = true };
        using var output = await MagickCodec.DecodeImageAsync(meta, Options with { FrameIndex = -1 }, null, transform, Token);

        Assert.Null(output.SingleFrame);
        Assert.NotNull(output.MultiFrames);
        Assert.Equal(firstWidth, output.MultiFrames[0].Width);
        Assert.Equal(3u, output.MultiFrames[1].Width);
        using var pixels = output.MultiFrames[1].GetPixels();
        Assert.Equal(MagickColors.Yellow, pixels.GetPixel(0, 0).ToColor());
    }


    /// <summary>
    /// Cancellation propagates before opening either the selected page or the full collection.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task DecodeImageAsync_PropagatesCancellation(int index)
    {
        using var meta = new PhotoMetadata();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            MagickCodec.DecodeImageAsync(meta, Options with { FrameIndex = index }, null, null, new CancellationToken(true)));
    }


    /// <summary>
    /// Both quick-decode overloads reject out-of-range source dimensions before returning pixels.
    /// </summary>
    [Fact]
    public async Task QuickDecodeAsync_ChecksOriginalBoundsAndEncodesAcceptedImage()
    {
        using var files = new PhotoTestFiles();
        var path = files.Png();
        Assert.Null(await MagickCodec.QuickDecodeAsync(path, 2, 2, minSize: 4, token: Token));
        Assert.Null(await MagickCodec.QuickDecodeAsync(path, MagickFormat.Png, 2, 2, maxSize: 5, token: Token));
        Assert.Null(await MagickCodec.QuickDecodeAsync(path, 2, 2, token: new CancellationToken(true)));
        Assert.Null(await MagickCodec.QuickDecodeAsync(files.FileName("missing.png"), 2, 2, token: Token));

        var bytes = await MagickCodec.QuickDecodeAsync(path, MagickFormat.Png, 2, 2, 3, 6, Token);
        Assert.NotNull(bytes);
        using var image = SKImage.FromEncodedData(bytes);
        Assert.Equal((6, 3), (image.Width, image.Height));
    }


    /// <summary>
    /// Clipboard data supports raw PNG base64 and case-insensitive image data URLs.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("data:IMAGE/PNG;base64,")]
    public async Task DecodeBase64Async_RoundTripsClipboardPng(string prefix)
    {
        using var files = new PhotoTestFiles();
        var bytes = File.ReadAllBytes(files.Png());
        var content = prefix + Convert.ToBase64String(bytes);
        var (mime, decoded) = MagickCodec.ConvertBase64ToBytes(content);

        Assert.Equal("image/png", mime);
        Assert.Equal(bytes, decoded);
        using var photo = await MagickCodec.DecodeBase64Async(content);
        Assert.NotNull(photo);
        Assert.True(photo.IsClipboard);
        Assert.Equal(6, Assert.IsType<SKImage>(photo.Bitmap).Width);
        Assert.Equal(3u, photo.Metadata.Height);
    }


    /// <summary>
    /// A non-image prefix must never be ignored just because the string ends in valid base64.
    /// </summary>
    [Fact]
    public async Task ConvertBase64ToBytes_RejectsInvalidInput()
    {
        Assert.Null(await MagickCodec.DecodeBase64Async(" "));
        Assert.Throws<ArgumentNullException>(() => MagickCodec.ConvertBase64ToBytes(null));
        Assert.Throws<FormatException>(() => MagickCodec.ConvertBase64ToBytes("!"));
        Assert.Throws<FormatException>(() => MagickCodec.ConvertBase64ToBytes("data:text/plain;base64,SGVsbG8="));
    }


    /// <summary>
    /// Saved edits survive reopening and unsupported destinations are rejected before writing.
    /// </summary>
    [Fact]
    public async Task SaveAsync_WritesTransformedImageAndRejectsUnknownFormats()
    {
        using var files = new PhotoTestFiles();
        using var meta = new PhotoMetadata(files.Png());
        var dest = files.FileName("edited.png");
        var unknown = files.FileName("bad.unknown");
        Assert.True(MagickCodec.CanRead(meta.FilePath));
        Assert.True(MagickCodec.CanWrite(dest));
        Assert.False(MagickCodec.CanWrite(unknown));
        await Assert.ThrowsAsync<FormatException>(() => MagickCodec.SaveAsync(meta, unknown, Options, token: Token));
        Assert.False(File.Exists(unknown));

        await MagickCodec.SaveAsync(meta, dest, Options, new PhotoTransform { Rotation = 90 }, token: Token);
        using var image = SKImage.FromEncodedData(dest);
        Assert.Equal((3, 6), (image.Width, image.Height));
    }


    /// <summary>
    /// The pages of a document stay pages, and the layers of a single page stay layers.
    /// </summary>
    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 1)]
    public async Task SaveAsync_KeepsTiffPagesAndLayersApart(bool layered, int pages)
    {
        using var files = new PhotoTestFiles();
        var source = files.FileName("source.tiff");
        var dest = files.FileName("copy.tiff");
        using (var images = new MagickImageCollection())
        {
            images.Add(new MagickImage(MagickColors.Red, 6, 3));
            images.Add(new MagickImage(MagickColors.Blue, 6, 3));
            images.Add(new MagickImage(MagickColors.Lime, 6, 3));
            if (layered) images[0].Settings.SetDefine(MagickFormat.Tiff, "write-layers", "true");
            images.Write(source);
        }
        Assert.Equal(pages, CountTiffPages(source));

        using var meta = new PhotoMetadata(source);
        await MagickCodec.SaveAsync(meta, dest, Options with { FrameIndex = -1 }, token: Token);

        Assert.Equal(pages, CountTiffPages(dest));
        using var saved = new MagickImageCollection(dest);
        Assert.Equal(3, saved.Count);
        using var last = saved[2].GetPixels();
        Assert.Equal(MagickColors.Lime, last.GetPixel(0, 0).ToColor());
    }


    /// <summary>
    /// Counts the pages any TIFF reader finds, by following the image directories of the file.
    /// </summary>
    private static int CountTiffPages(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var isLittleEndian = bytes[0] == (byte)'I';
        var offset = Read(4, 4);
        var count = 0;
        while (offset != 0)
        {
            count++;
            offset = Read(offset + 2 + Read(offset, 2) * 12, 4);
        }
        return count;

        int Read(int at, int length)
        {
            var value = 0;
            for (var i = 0; i < length; i++) value |= bytes[at + i] << 8 * (isLittleEndian ? i : length - 1 - i);
            return value;
        }
    }


    /// <summary>
    /// Saved pages use one-based names and retain the source order.
    /// </summary>
    [Fact]
    public async Task SaveFramesAsync_WritesSeparatePngsInOrder()
    {
        using var files = new PhotoTestFiles();
        var dir = files.FileName("frames");
        var saved = new List<(int, int, string)>();
        await foreach (var item in MagickCodec.SaveFramesAsync(WritePages(files), dir, Token))
        {
            saved.Add(item);
        }

        Assert.Equal([(1, 2, "pages - 1.png"), (2, 2, "pages - 2.png")], saved);
        using var second = SKBitmap.Decode(Path.Combine(dir, saved[1].Item3));
        Assert.Equal(SKColors.Blue, second.GetPixel(0, 0));
    }


    /// <summary>
    /// Optimization keeps the decoded PNG intact even when no smaller representation exists.
    /// </summary>
    [Fact]
    public void LosslessCompress_PreservesPixelsAndRejectsUnsupportedFiles()
    {
        using var files = new PhotoTestFiles();
        var path = files.Png();
        Assert.True(MagickCodec.IsLosslessCompressSupported(path));
        MagickCodec.LosslessCompress(path);
        using var decoded = SKBitmap.Decode(path);
        Assert.Equal((6, 3), (decoded.Width, decoded.Height));
        Assert.Equal(SKColors.Red, decoded.GetPixel(0, 0));
        Assert.False(MagickCodec.LosslessCompress(null));

        var unsupported = files.FileName("data.txt");
        File.WriteAllText(unsupported, "text");
        Assert.False(MagickCodec.IsLosslessCompressSupported(unsupported));
        Assert.Throws<NotSupportedException>(() => MagickCodec.LosslessCompress(unsupported));
    }


    /// <summary>
    /// Profile lookup supports built-in names and local ICC files.
    /// </summary>
    [Fact]
    public void GetColorProfileByName_ResolvesBuiltinsAndFiles()
    {
        using var files = new PhotoTestFiles();
        var data = ColorProfiles.SRGB.ToByteArray();
        var path = files.FileName("profile.icc");
        File.WriteAllBytes(path, data);
        Assert.Equal(data, MagickCodec.GetColorProfileByName(path)?.ToByteArray());
        foreach (var name in new[] { "AdobeRGB1998", "AppleRGB", "CoatedFOGRA39", "ColorMatchRGB", "SRGB", "sRGB", "USWebCoatedSWOP" })
        {
            Assert.NotNull(MagickCodec.GetBuiltinColorProfile(name));
        }
        Assert.Null(MagickCodec.GetColorProfileByName("None"));
        Assert.Null(MagickCodec.GetColorProfileByName(files.FileName("missing.icc")));
    }


    /// <summary>
    /// Decoded pixels retain their source profile only until converted to sRGB.
    /// </summary>
    [Fact]
    public void GetDecodedColorSpace_RecognizesConvertedPixels()
    {
        using var meta = new PhotoMetadata { SkiaColorSpace = SKColorSpace.CreateSrgbLinear() };
        using var output = new MagickDecoderOutput();
        Assert.Same(meta.SkiaColorSpace, MagickCodec.GetDecodedColorSpace(output, meta));
        output.ColorConversion = MagickColorConversion.ToSrgb;
        Assert.Null(MagickCodec.GetDecodedColorSpace(output, meta));
        Assert.False(MagickCodec.HasBakedDisplayProfile(output, meta));
    }


    /// <summary>
    /// Builds two equal-sized pages with distinct pixels for page-selection tests.
    /// </summary>
    private static string WritePages(PhotoTestFiles files)
    {
        var path = files.FileName("pages.tiff");
        using var frames = new MagickImageCollection();
        frames.Add(new MagickImage(MagickColors.Red, 6, 3));
        frames.Add(new MagickImage(MagickColors.Blue, 6, 3));
        frames.Write(path);
        return path;
    }
}

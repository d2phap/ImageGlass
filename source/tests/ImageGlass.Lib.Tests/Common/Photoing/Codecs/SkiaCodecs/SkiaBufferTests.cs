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
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Codecs.SkiaCodecs;


public class SkiaBufferTests
{
    /// <summary>
    /// An embedded preview must satisfy both minimum dimensions at its native size.
    /// </summary>
    [Fact]
    public void CanReadRawPreview_ChecksBothDimensions()
    {
        using var files = new PhotoTestFiles();
        using var meta = new PhotoMetadata(files.Png("preview.raw"));
        Assert.True(SkiaCodec.CanReadRawPreview(meta, 6, 3));
        Assert.False(SkiaCodec.CanReadRawPreview(meta, 7, 3));
        Assert.False(SkiaCodec.CanReadRawPreview(meta, 6, 4));
    }


    /// <summary>
    /// High precision channels require the deep decode path independently of alpha.
    /// </summary>
    [Theory]
    [InlineData(SKColorType.RgbaF16, true)]
    [InlineData(SKColorType.RgbaF16Clamped, true)]
    [InlineData(SKColorType.RgbaF32, true)]
    [InlineData(SKColorType.Rgba16161616, true)]
    [InlineData(SKColorType.Rgba1010102, true)]
    [InlineData(SKColorType.Bgra1010102, true)]
    [InlineData(SKColorType.Rgb101010x, true)]
    [InlineData(SKColorType.Bgr101010x, true)]
    [InlineData(SKColorType.Rgba8888, false)]
    [InlineData(SKColorType.Gray8, false)]
    [InlineData(SKColorType.Unknown, false)]
    public void IsHighBitDepthColorType_RecognizesDeepFormats(SKColorType type, bool expected)
    {
        Assert.Equal(expected, SkiaCodec.IsHighBitDepthColorType(type));
    }


    /// <summary>
    /// Invalid inputs return before allocating an Avalonia bitmap.
    /// </summary>
    [Fact]
    public void ToWritableBitmap_RejectsUnavailableSources()
    {
        using var image = PhotoTestFiles.Image();
        image.Dispose();
        Assert.Null(SkiaCodec.ToWritableBitmap(image));
        Assert.Null(SkiaCodec.ToWritableBitmap((SKBitmap?)null));
        Assert.Null(SkiaCodec.ToWritableBitmap((SKPixmap?)null));
    }


    /// <summary>
    /// The decoded pixel budget depends on byte depth and uses wide arithmetic.
    /// </summary>
    [Theory]
    [InlineData(16384, 16384, SKColorType.Rgba8888, true)]
    [InlineData(16384, 16384, SKColorType.RgbaF16, false)]
    [InlineData(32768, 16383, SKColorType.Bgra8888, true)]
    [InlineData(32768, 16384, SKColorType.Bgra8888, false)]
    [InlineData(100000, 100000, SKColorType.RgbaF32, false)]
    public void DecodeSize_FitsThePixelLimit(int width, int height, SKColorType type, bool fits)
    {
        var info = new SKImageInfo(width, height, type);
        Assert.Equal(fits, SkiaCodec.FitsInPixelBuffer(info));
        var scale = SkiaCodec.GetPixelBufferFitScale(width, height, info.BytesPerPixel);
        Assert.Equal(fits, scale == 1);
        Assert.InRange(scale, 0.01, 1);
        var scaled = info.WithSize((int)(width * scale), (int)(height * scale));
        Assert.True(SkiaCodec.FitsInPixelBuffer(scaled));
    }


    /// <summary>
    /// A valid grayscale decode can exceed the managed array limit after expansion to BGRA.
    /// </summary>
    [Theory]
    [InlineData(32768, 32767)]
    [InlineData(32768, 32768)]
    [InlineData(32768, 32769)]
    [InlineData(536870911, 1)]
    public void MagickBuffer_RejectsOversizedConversions(int width, int height)
    {
        var gray = new SKImageInfo(width, height, SKColorType.Gray8);
        Assert.True(SkiaCodec.FitsInPixelBuffer(gray));
        Assert.False(SkiaCodec.FitsInPixelBuffer(gray.WithColorType(SKColorType.Bgra8888), Array.MaxLength));
    }


    /// <summary>
    /// Invalid dimensions and arithmetic overflow cannot produce a usable buffer.
    /// </summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(-1, -1)]
    [InlineData(int.MaxValue, int.MaxValue)]
    public void FitsInPixelBuffer_RejectsInvalidSizes(int width, int height)
    {
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888);
        Assert.False(SkiaCodec.FitsInPixelBuffer(info, Array.MaxLength));
    }


    /// <summary>
    /// A picture-backed image exercises resize and save without allocating the source raster.
    /// </summary>
    [Fact]
    public async Task ToMagick_OversizedImageFailsBeforeReadingPixels()
    {
        using var files = new PhotoTestFiles();
        using var recorder = new SKPictureRecorder();
        recorder.BeginRecording(new SKRect(0, 0, 32768, 32769));
        using var picture = recorder.EndRecording();
        using var image = SKImage.FromPicture(picture, new SKSizeI(32768, 32769));
        Assert.NotNull(image);
        Assert.Null(SkiaCodec.ToMagick(image));
        var token = TestContext.Current.CancellationToken;
        Assert.Null(await SkiaCodec.ResizeAsync(image, 0.5, token: token));

        var path = files.FileName("saved.png");
        File.WriteAllText(path, "original");
        await Assert.ThrowsAsync<InvalidOperationException>(() => SkiaCodec.SaveAsync(image, path, token: token));
        using var adapter = new MagickCodecAdapter();
        var result = await adapter.EncodeAsync(new() { Source = image, DestFilePath = path }, token);
        Assert.False(result.Succeeded);
        Assert.Contains("32768x32769", result.Error);
        Assert.Equal("original", File.ReadAllText(path));
    }


    /// <summary>
    /// Grayscale sources within the BGRA limit remain resizable.
    /// </summary>
    [Fact]
    public async Task ResizeAsync_ConvertsGrayPixels()
    {
        using var bitmap = new SKBitmap(64, 64, SKColorType.Gray8, SKAlphaType.Opaque);
        bitmap.Erase(SKColors.White);
        using var resized = await SkiaCodec.ResizeAsync(bitmap, 32, 32, token: TestContext.Current.CancellationToken);
        Assert.NotNull(resized);
        Assert.Equal((32, 32), (resized.Width, resized.Height));
        Assert.Equal(SKColors.White, resized.GetPixel(0, 0));
    }


    /// <summary>
    /// Native input rows may contain padding and must be copied before the caller releases the buffer.
    /// </summary>
    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    public unsafe void FromPixelBuffer_CopiesPixelsWithoutPadding(int stride)
    {
        var data = new byte[stride * 2];
        data[0] = data[3] = data[stride + 2] = data[stride + 3] = 255;
        using var profile = SKColorSpace.CreateSrgb();
        SKImage? image;
        fixed (byte* ptr = data)
        {
            image = SkiaCodec.FromPixelBuffer(ptr, 1, 2, stride, SKColorType.Rgba8888, SKAlphaType.Premul, profile);
        }

        Array.Clear(data);
        using (image)
        {
            Assert.NotNull(image);
            Assert.True(image.ColorSpace!.IsSrgb);
            using var pixels = SKBitmap.FromImage(image);
            Assert.Equal(SKColors.Red, pixels.GetPixel(0, 0));
            Assert.Equal(SKColors.Blue, pixels.GetPixel(0, 1));
        }
    }


    /// <summary>
    /// A row cannot represent the requested width if its stride is smaller than the pixel data.
    /// </summary>
    [Theory]
    [InlineData(0, 2, 4, SKColorType.Rgba8888)]
    [InlineData(1, 0, 4, SKColorType.Rgba8888)]
    [InlineData(1, 1, 0, SKColorType.Rgba8888)]
    [InlineData(1, 1, 4, SKColorType.Unknown)]
    [InlineData(2, 2, 4, SKColorType.Rgba8888)]
    [InlineData(1, int.MaxValue, 4, SKColorType.Rgba8888)]
    [InlineData(int.MaxValue, 1, 4, SKColorType.RgbaF32)]
    public unsafe void FromPixelBuffer_RejectsInvalidLayouts(int width, int height, int stride, SKColorType type)
    {
        byte* buffer = stackalloc byte[32];
        using var image = SkiaCodec.FromPixelBuffer(buffer, width, height, stride, type, SKAlphaType.Opaque, null);
        Assert.Null(image);
    }


    /// <summary>
    /// An immutable bitmap may share storage while a deep copy remains usable after both inputs close.
    /// </summary>
    [Fact]
    public void CopyImage_RetainsIndependentPixels()
    {
        using var bitmap = new SKBitmap(2, 1);
        bitmap.Erase(SKColors.Red);
        using var snapshot = SkiaCodec.ToSKImage(bitmap);
        bitmap.Erase(SKColors.Blue);
        using var shared = SkiaCodec.ToSKImageNoCopy(bitmap);
        Assert.True(bitmap.IsImmutable);
        using var copy = SkiaCodec.CopyImage(shared);
        Assert.NotNull(copy);
        Assert.NotSame(shared, copy);

        bitmap.Dispose();
        shared!.Dispose();
        using var before = SKBitmap.FromImage(snapshot);
        using var after = SKBitmap.FromImage(copy);
        Assert.Equal(SKColors.Red, before.GetPixel(0, 0));
        Assert.Equal(SKColors.Blue, after.GetPixel(0, 0));
    }


    /// <summary>
    /// A Bitmap V4 stream stores top-down BGRA with explicit channel masks and no row padding.
    /// </summary>
    [Theory]
    [InlineData(SKColorType.Rgba8888)]
    [InlineData(SKColorType.Bgra8888)]
    public void ToBitmapV4Stream_WritesHeaderAndPixels(SKColorType type)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(1, 2, type, SKAlphaType.Premul), 8);
        bitmap.SetPixel(0, 0, SKColors.Red);
        bitmap.SetPixel(0, 1, SKColors.Blue);
        using var stream = SkiaCodec.ToBitmapV4Stream(bitmap);
        Assert.NotNull(stream);
        Assert.Equal(0, stream.Position);
        var bytes = stream.ToArray();
        Assert.Equal(130, bytes.Length);
        Assert.Equal("BM"u8.ToArray(), bytes[..2]);
        Assert.Equal(bytes.Length, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(2)));
        Assert.Equal(122, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(10)));
        Assert.Equal(108, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(14)));
        Assert.Equal(-2, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(22)));
        Assert.Equal(0xff000000, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(66)));
        Assert.Equal(new byte[] { 0, 0, 255, 255, 255, 0, 0, 255 }, bytes[122..]);
        using var image = SKImage.FromBitmap(bitmap);
        using var fromImage = SkiaCodec.ToBitmapV4Stream(image);
        Assert.Equal(bytes, fromImage!.ToArray());
    }


    /// <summary>
    /// SDR and HDR exports use different buffer layouts but must preserve channel order.
    /// </summary>
    [Theory]
    [InlineData(false, SKColorType.Rgba8888)]
    [InlineData(true, SKColorType.RgbaF32)]
    public void MagickConversion_RoundTripsColorAndAlpha(bool hdr, SKColorType type)
    {
        using var original = PhotoTestFiles.Image(color: new SKColor(0, 0, 255, 128));
        using var magick = SkiaCodec.ToMagick(original);
        using var result = SkiaCodec.FromMagick(magick, null, hdr, out var scale);
        Assert.NotNull(result);
        Assert.Equal(1, scale);
        Assert.Equal(type, result.ColorType);
        Assert.Equal(SKAlphaType.Unpremul, result.AlphaType);
        using var pixels = SKBitmap.FromImage(result);
        var color = pixels.GetPixel(0, 0);
        Assert.Equal(255, color.Blue);
        Assert.InRange(color.Alpha, (byte)127, (byte)129);
        Assert.Equal(0, color.Red);
    }


    /// <summary>
    /// Registered and unknown extensions both permit content probing for thumbnail reads.
    /// </summary>
    [Theory]
    [InlineData("image.png")]
    [InlineData("image.unregistered")]
    public void LoadThumbnail_RecognizesContentWithoutEnlargement(string name)
    {
        using var files = new PhotoTestFiles();
        var path = files.Png(name);
        Assert.True(SkiaCodec.CanRead(path));
        Assert.True(SkiaCodec.CanPing(path));
        using var thumb = SkiaCodec.LoadThumbnail(path, 100);
        Assert.NotNull(thumb);
        Assert.Equal((6, 3), (thumb.Width, thumb.Height));
        Assert.Null(SkiaCodec.LoadThumbnail("", 10));
        Assert.Null(SkiaCodec.GetFramesMetadata(files.FileName("missing.png")));
    }


    /// <summary>
    /// The large-file stream keeps pixels readable after the file handle has closed.
    /// </summary>
    [Fact]
    public void Load_ReadsBufferedSourceAndReleasesFile()
    {
        using var files = new PhotoTestFiles();
        var path = files.Png();
        using (var stream = File.OpenWrite(path)) stream.SetLength(64L * 1024 * 1024 + 1);
        using var metadata = new PhotoMetadata(path);
        using var result = SkiaCodec.Load(metadata, new());
        using var thumb = SkiaCodec.LoadThumbnail(path, 16);
        File.Delete(path);

        var frame = Assert.IsType<SKImage>(result.SingleFrame);
        Assert.NotNull(thumb);
        using var pixels = SKBitmap.FromImage(frame);
        Assert.Equal(SKColors.Red, pixels.GetPixel(0, 0));
        result.Dispose();
        Assert.True(frame.IsDisposed());
        Assert.Null(result.SingleFrame);
    }


    /// <summary>
    /// JPEG supports native downsampling while an incomplete size request leaves dimensions unchanged.
    /// </summary>
    [Theory]
    [InlineData(0, 10, 80, 40)]
    [InlineData(200, 200, 80, 40)]
    [InlineData(20, 10, 20, 10)]
    public async Task LoadAsync_UsesNativeScale(uint w, uint h, int outW, int outH)
    {
        using var files = new PhotoTestFiles();
        var path = files.FileName("scaled.jpeg");
        using var input = PhotoTestFiles.Image(80, 40);
        using var encoded = input.Encode(SKEncodedImageFormat.Jpeg, 90);
        File.WriteAllBytes(path, encoded.ToArray());
        using var meta = new PhotoMetadata(path);
        using var result = await SkiaCodec.LoadAsync(meta, new() { Width = w, Height = h }, TestContext.Current.CancellationToken);
        var image = Assert.IsType<SKImage>(result.SingleFrame);
        Assert.Equal((outW, outH), (image.Width, image.Height));
        Assert.Equal(outW / 80d, result.DecodeScale);
    }


    /// <summary>
    /// The ICC reader accepts a real profile and rejects missing or malformed data.
    /// </summary>
    [Fact]
    public void CreateIccColorSpace_ValidatesProfiles()
    {
        Assert.Null(SkiaCodec.CreateIccColorSpace((SKData?)null));
        Assert.Null(SkiaCodec.CreateIccColorSpace(ReadOnlySpan<byte>.Empty));
        Assert.Null(SkiaCodec.CreateIccColorSpace(new byte[] { 1, 2, 3 }));
        using var profile = SkiaCodec.CreateIccColorSpace(ColorProfiles.SRGB.ToReadOnlySpan());
        Assert.NotNull(profile);
        Assert.True(profile.IsSrgb);
        var disabled = SkiaCodec.GetColorProfileByName(nameof(ColorProfileOption.None));
        Assert.True(disabled.IsSupported);
        Assert.Null(disabled.ColorSpace);
    }


    /// <summary>
    /// Parallel drawing must cover the last partial band and leave the original image alive.
    /// </summary>
    [Fact]
    public void TryDrawInBands_FillsEveryRowAndRejectsEmptyDestinations()
    {
        using var source = PhotoTestFiles.Image(1024, 2051);
        using var dest = new SKBitmap(1024, 2051);
        Assert.True(SkiaCodec.TryDrawInBands(source, dest));
        foreach (var y in Enumerable.Range(0, dest.Height)) Assert.Equal(SKColors.Red, dest.GetPixel(500, y));
        using var empty = new SKBitmap();
        Assert.False(SkiaCodec.TryDrawInBands(source, empty));
        Assert.False(SkiaCodec.TryApplyColorSpace(source, null, out var result));
        Assert.Null(result);
        Assert.False(source.IsDisposed());
    }
}

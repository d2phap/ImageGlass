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
using ImageGlass.Common.ServiceProviders.FileSearchService;
using ImageMagick;
using SkiaSharp;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Photos;


public class PhotoMetadataTests
{
    /// <summary>
    /// Directory enumeration supplies metadata even if the file is no longer accessible.
    /// </summary>
    [Fact]
    public void FromEntry_UsesEnumeratedValuesWithoutReadingDisk()
    {
        var folder = Path.Combine("album", "summer");
        var path = Path.Combine(folder, "picture.HEIC");
        var created = new DateTime(2024, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var entry = new FileSearchEntry(path, 2048, created, created.AddMinutes(5), created.AddDays(1), FileAttributes.Normal);

        using var metadata = new PhotoMetadata(entry);

        Assert.Equal(path, metadata.FilePath);
        Assert.Equal("picture.HEIC", metadata.FileName);
        Assert.Equal(".heic", metadata.FileExtension);
        Assert.Equal(folder, metadata.FolderPath);
        Assert.Equal("summer", metadata.FolderName);
        Assert.Equal(2048, metadata.FileSizeInBytes);
        Assert.Equal("2 KB", metadata.FileSizeFormatted);
        Assert.Equal(created, metadata.FileCreationTimeUtc);
        Assert.Equal(created.AddMinutes(5), metadata.FileLastWriteTimeUtc);
        Assert.Equal(created.AddDays(1), metadata.FileLastAccessTimeUtc);
    }


    /// <summary>
    /// Metadata needs a decoded frame and must be refreshed after an external write or deletion.
    /// </summary>
    [Fact]
    public void IsOutdated_TracksChangesToTheSourceFile()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-2));
            using var metadata = new PhotoMetadata(path);
            Assert.True(metadata.IsOutdated());

            metadata.FrameCount = 1;
            Assert.False(metadata.IsOutdated());
            File.SetLastWriteTimeUtc(path, metadata.FileLastWriteTimeUtc.AddHours(1));
            Assert.True(metadata.IsOutdated());

            File.Delete(path);
            Assert.True(metadata.IsOutdated());
        }
        finally
        {
            File.Delete(path);
        }
    }


    /// <summary>
    /// A failed lookup must not retain the previous file's directory, size or timestamps.
    /// </summary>
    [Fact]
    public void FilePath_MissingFileClearsOldDetails()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, [1, 2, 3]);
            using var metadata = new PhotoMetadata(path);
            Assert.Equal(3, metadata.FileSizeInBytes);
            Assert.Equal(Path.GetFileName(path), metadata.FileName);

            metadata.FilePath = path + ".missing";

            Assert.Equal(path + ".missing", metadata.FilePath);
            Assert.Empty(metadata.FileName);
            Assert.Empty(metadata.FileExtension);
            Assert.Empty(metadata.FolderPath);
            Assert.Empty(metadata.FolderName);
            Assert.Equal(0, metadata.FileSizeInBytes);
            Assert.Equal(DateTime.MinValue, metadata.FileLastWriteTimeUtc);
            Assert.Equal(DateTime.MinValue, metadata.FileLastAccessTimeUtc);
            Assert.Equal(DateTime.MinValue, metadata.FileCreationTimeUtc);
        }
        finally
        {
            File.Delete(path);
        }
    }


    /// <summary>
    /// Both preview dimensions must be known and meet their own minimum.
    /// </summary>
    [Theory]
    [InlineData(0, 0, 0, 0, false)]
    [InlineData(0, 480, 0, 0, false)]
    [InlineData(640, 0, 0, 0, false)]
    [InlineData(640, 480, 640, 480, true)]
    [InlineData(640, 480, 641, 1, false)]
    [InlineData(640, 480, 1, 481, false)]
    [InlineData(640, 480, 0, 0, true)]
    public void IsEmbeddedPreviewLargeEnough_ChecksBothAxes(uint w, uint h, int minW, int minH, bool expected)
    {
        using var metadata = new PhotoMetadata { PreviewWidth = w, PreviewHeight = h };

        Assert.Equal(expected, metadata.IsEmbeddedPreviewLargeEnough(minW, minH));
    }


    /// <summary>
    /// The raw thumbnail inherits the original orientation before it is displayed.
    /// </summary>
    [Theory]
    [InlineData(SKEncodedOrigin.TopLeft, 5, 3)]
    [InlineData(SKEncodedOrigin.RightTop, 3, 5)]
    [InlineData(SKEncodedOrigin.LeftBottom, 3, 5)]
    public void GetEmbeddedPreview_AppliesOrientation(SKEncodedOrigin origin, uint width, uint height)
    {
        using var bitmap = new SKBitmap(5, 3);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var metadata = new PhotoMetadata
        {
            RawThumbnail = new ImageProfile("dng:thumbnail", png.ToArray()),
            PreviewWidth = 5,
            PreviewHeight = 3,
            Orientation = origin,
        };

        using var preview = metadata.GetEmbeddedPreview();

        Assert.NotNull(preview);
        Assert.Equal((width, height), (preview.Width, preview.Height));
    }


    /// <summary>
    /// Unavailable or unreadable thumbnails leave the full image available for decoding.
    /// </summary>
    [Fact]
    public void GetEmbeddedPreview_HandlesMissingOrCorruptBytes()
    {
        using var metadata = new PhotoMetadata();
        Assert.Null(metadata.GetEmbeddedPreview());

        metadata.RawThumbnail = new ImageProfile("dng:thumbnail", new byte[] { 1, 2, 3 });
        metadata.PreviewWidth = 5;
        metadata.PreviewHeight = 3;
        Assert.Null(metadata.GetEmbeddedPreview());
    }


    /// <summary>
    /// A corrupt raw preview can still fall back to the oriented JPEG stored in EXIF.
    /// </summary>
    [Fact]
    public void GetEmbeddedPreview_FallsBackToExifThumbnail()
    {
        using var bitmap = new SKBitmap(7, 3);
        bitmap.Erase(SKColors.Green);
        using var jpeg = bitmap.Encode(SKEncodedImageFormat.Jpeg, 100);

        // TIFF offsets are relative to the byte order marker after the six-byte EXIF prefix.
        byte[] exif = [
            .. "Exif\0\0II"u8, 42, 0, 8, 0, 0, 0,
            0, 0, 14, 0, 0, 0,
            2, 0,
            1, 2, 4, 0, 1, 0, 0, 0, 44, 0, 0, 0,
            2, 2, 4, 0, 1, 0, 0, 0, 0, 0, 0, 0,
            0, 0, 0, 0,
            .. jpeg.AsSpan(),
        ];
        BinaryPrimitives.WriteInt32LittleEndian(exif.AsSpan(42), (int)jpeg.Size);
        using var metadata = new PhotoMetadata
        {
            RawThumbnail = new ImageProfile("dng:thumbnail", new byte[] { 1, 2, 3 }),
            PreviewWidth = 7,
            PreviewHeight = 3,
            ExifProfile = new ExifProfile(exif),
            Orientation = SKEncodedOrigin.RightTop,
        };

        using var preview = metadata.GetEmbeddedPreview();

        Assert.NotNull(preview);
        Assert.Equal((3u, 7u), (preview.Width, preview.Height));
    }


    /// <summary>
    /// Missing or stale motion-photo data must not launch an external player.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(128)]
    public async Task OpenLivePhotoVideoAsync_IgnoresUnavailableVideo(long offset)
    {
        using var metadata = new PhotoMetadata(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()))
        {
            EmbeddedVideoOffsetFromEnd = offset,
        };

        await metadata.OpenLivePhotoVideoAsync();

        Assert.Equal(offset > 0, metadata.IsLivePhoto);
    }


    /// <summary>
    /// Unrated and single-frame photos omit the corresponding metadata labels.
    /// </summary>
    [Theory]
    [InlineData(0, 0, "", "")]
    [InlineData(1, 50, "", "⭐⭐⭐ ✰ ✰")]
    [InlineData(12, 99, "12", "⭐⭐⭐⭐⭐")]
    public void MetadataLabels_FormatFrameCountAndRating(uint count, int rating, string frames, string stars)
    {
        using var metadata = new PhotoMetadata { FrameCount = count, ExifRatingPercent = rating };

        Assert.Equal(frames, metadata.FrameCountFormatted);
        Assert.Equal(stars, metadata.ExifRatingFormatted);
    }


    /// <summary>
    /// A wide gamut alone does not determine HDR status.
    /// </summary>
    [Theory]
    [InlineData(HdrTransferFunction.None, false)]
    [InlineData(HdrTransferFunction.PQ, true)]
    [InlineData(HdrTransferFunction.HLG, true)]
    [InlineData(HdrTransferFunction.GainMap, true)]
    [InlineData(HdrTransferFunction.Linear, true)]
    [InlineData(HdrTransferFunction.ScRgb, true)]
    public void IsHdr_UsesTransferFunction(HdrTransferFunction transfer, bool hdr)
    {
        using var metadata = new PhotoMetadata { HdrTransferFn = transfer, IsWideGamut = true };

        Assert.Equal(hdr, metadata.IsHdr);
    }


    /// <summary>
    /// The color model remains visible without a profile description.
    /// </summary>
    [Theory]
    [InlineData(null, "CMYK")]
    [InlineData("", "CMYK")]
    [InlineData("Coated", "Coated (CMYK)")]
    public void FormatColorProfileName_IncludesModel(string? description, string expected)
    {
        Assert.Equal(expected, PhotoMetadata.FormatColorProfileName(description, ColorSpace.CMYK));
    }


    /// <summary>
    /// Removing one photo must leave the next photo's shared sRGB profile usable during decode.
    /// </summary>
    [Fact]
    public void Dispose_KeepsSharedSrgbProfileAlive()
    {
        var icc = ColorProfiles.SRGB.ToReadOnlySpan();
        using var removed = new PhotoMetadata { SkiaColorSpace = SkiaCodec.CreateIccColorSpace(icc) };
        using var next = new PhotoMetadata { SkiaColorSpace = SkiaCodec.CreateIccColorSpace(icc) };
        var profile = Assert.IsType<SKColorSpace>(next.SkiaColorSpace);
        Assert.Same(removed.SkiaColorSpace, profile);

        removed.Dispose();

        Assert.Null(removed.SkiaColorSpace);
        Assert.False(profile.IsDisposed());
        Assert.True(profile.IsSrgb);
        Assert.False(HdrToneMapper.IsHdrColorSpace(profile));
    }


    /// <summary>
    /// Reusing an input buffer for another profile must invalidate the sRGB match.
    /// </summary>
    [Fact]
    public void CreateIccColorSpace_RequiresIdenticalSrgbBytes()
    {
        var bytes = ColorProfiles.SRGB.ToByteArray();
        using var original = SkiaCodec.CreateIccColorSpace(bytes);
        Assert.NotNull(original);
        Assert.True(original.IsSrgb);

        Array.Clear(bytes);

        Assert.Null(SkiaCodec.CreateIccColorSpace(bytes));
    }


    /// <summary>
    /// An Adobe RGB ICC profile remains independently owned by each photo.
    /// </summary>
    [Fact]
    public void Dispose_ReleasesOnlyTheOwnedAdobeRgbProfile()
    {
        var icc = ColorProfiles.AdobeRGB1998.ToReadOnlySpan();
        using var removed = new PhotoMetadata { SkiaColorSpace = SkiaCodec.CreateIccColorSpace(icc) };
        using var next = new PhotoMetadata { SkiaColorSpace = SkiaCodec.CreateIccColorSpace(icc) };
        var first = Assert.IsType<SKColorSpace>(removed.SkiaColorSpace);
        var second = Assert.IsType<SKColorSpace>(next.SkiaColorSpace);
        Assert.False(first.IsSrgb);
        Assert.True(SKColorSpace.Equal(first, second));

        removed.Dispose();

        Assert.True(first.IsDisposed());
        Assert.False(second.IsDisposed());
        Assert.False(second.IsSrgb);
    }


    /// <summary>
    /// The process-wide sRGB wrapper must not retain each photo's ICC buffer.
    /// </summary>
    [Fact]
    public void Dispose_ReleasesSharedSrgbProfileData()
    {
        var srgb = SKColorSpace.CreateSrgb();
        var buffer = LoadSrgbProfile(srgb);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(buffer.IsAlive);
        Assert.False(srgb.IsDisposed());
    }


    /// <summary>
    /// Keeps the ICC buffer out of the calling test's stack during collection.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LoadSrgbProfile(SKColorSpace srgb)
    {
        using var data = SKData.CreateCopy(ColorProfiles.SRGB.ToReadOnlySpan());
        using var meta = new PhotoMetadata { SkiaColorSpace = SkiaCodec.CreateIccColorSpace(data) };
        Assert.Same(srgb, meta.SkiaColorSpace);
        return new WeakReference(data);
    }


    /// <summary>
    /// Disposing metadata releases profiles, frames, previews and live-photo state.
    /// </summary>
    [Fact]
    public void Dispose_ReleasesFrameMetadataAndColorProfiles()
    {
        var colorSpace = SKColorSpace.CreateRgb(SKColorSpaceTransferFn.Linear, SKColorSpaceXyz.Rec2020);
        var frame = new FrameMetadata
        {
            Width = 12, Height = 8, X = 2, Y = 3,
            Animation = new SKCodecFrameInfo { Duration = 120 },
        };
        using var metadata = new PhotoMetadata
        {
            FrameCount = 2,
            Frames = [frame, new FrameMetadata()],
            SkiaColorSpace = colorSpace,
            MagickColorProfile = ColorProfiles.SRGB,
            PreviewWidth = 640,
            PreviewHeight = 480,
            HdrTransferFn = HdrTransferFunction.PQ,
            ContentPeakNits = 1000,
            EmbeddedVideoOffsetFromEnd = 20,
        };
        Assert.True(metadata.IsLivePhoto);
        Assert.Equal("2", metadata.FrameCountFormatted);
        Assert.Equal(120, metadata.Frames[0].Animation?.Duration);

        metadata.Dispose();

        Assert.True(colorSpace.IsDisposed());
        Assert.Null(metadata.SkiaColorSpace);
        Assert.Null(metadata.MagickColorProfile);
        Assert.False(metadata.IsEmbeddedPreviewLargeEnough(0, 0));
        Assert.False(metadata.IsHdr);
        Assert.Equal(0, metadata.ContentPeakNits);
        Assert.False(metadata.IsLivePhoto);
        Assert.Empty(metadata.FrameCountFormatted);
        Assert.Empty(metadata.Frames);
    }
}

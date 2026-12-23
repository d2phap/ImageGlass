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
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Photos;


public partial class PhotoTests
{
    /// <summary>
    /// Changing a file path updates the gallery fields once, including changes in casing.
    /// </summary>
    [Fact]
    public void FilePath_UpdatesDerivedPropertiesAndNotifiesOnce()
    {
        var path = Path.Combine("album", "family.trip.JPG");
        var entry = new FileSearchEntry(path, 123, default, default, default, FileAttributes.Normal);
        using var photo = new Photo(entry);
        Assert.Equal(123, photo.Metadata.FileSizeInBytes);
        Assert.Equal("album", photo.DirPath);
        Assert.Equal("family.trip", photo.FileTitle);
        Assert.Equal(".JPG", photo.Extension);
        Assert.Equal("family.trip.", photo.GalleryFileTitle);
        Assert.Equal("JPG", photo.GalleryFileExtension);
        Assert.False(photo.IsClipboard);

        var changes = new List<string?>();
        photo.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        photo.FilePath = path;
        Assert.Empty(changes);

        photo.FilePath = Path.ChangeExtension(path, ".jpg");
        Assert.Equal("jpg", photo.GalleryFileExtension);
        Assert.Equivalent(new[] { "FilePath", "DirPath", "Metadata", "IsClipboard", "Extension",
            "FileTitle", "GalleryFileTitle", "GalleryFileExtension" }, changes, strict: true);

        photo.IsCurrent = true;
        photo.IsCurrent = true;
        Assert.Single(changes, name => name == nameof(Photo.IsCurrent));
    }


    /// <summary>
    /// A clipboard bitmap can be displayed after the caller releases its original SKBitmap.
    /// </summary>
    [Fact]
    public async Task ClipboardPhoto_OwnsItsImageAndReusesTheSingleFrame()
    {
        using var bitmap = new SKBitmap(7, 3);
        bitmap.Erase(SKColors.Red);
        using var photo = new Photo(bitmap);
        bitmap.Dispose();

        Assert.True(photo.IsClipboard);
        Assert.Equal(PhotoState.Loaded, photo.State);
        Assert.Equal((7u, 3u), (photo.Width, photo.Height));
        Assert.Equal(1u, photo.Metadata.FrameCount);
        var frame = Assert.IsType<SKImage>(photo.Bitmap);
        Assert.False(frame.IsDisposed());
        Assert.Same(frame, await photo.GetFrameAsync(0));
        Assert.Same(frame, await photo.GetFrameAsync(0));
        Assert.Equal(0, photo.FrameIndex);

        photo.UnloadBitmap();
        Assert.True(frame.IsDisposed());
        Assert.Null(photo.Bitmap);
        Assert.Equal(-1, photo.FrameIndex);
    }


    /// <summary>
    /// Cache budgeting uses the embedded preview only when enabled and large enough.
    /// </summary>
    [Theory]
    [InlineData(false, 0, 0, false)]
    [InlineData(true, 800, 600, true)]
    [InlineData(true, 801, 600, false)]
    [InlineData(true, 800, 601, false)]
    public void EstimatedDecodeSize_AccountsForRawPreview(bool enabled, int minWidth, int minHeight, bool preview)
    {
        using var photo = new Photo();
        photo.Metadata.Width = 6000;
        photo.Metadata.Height = 4000;
        photo.Metadata.PreviewWidth = 800;
        photo.Metadata.PreviewHeight = 600;
        photo.ReadOptions = new PhotoReadOptions
        {
            OnlyLoadRawPreview = enabled,
            PreviewMinWidth = minWidth,
            PreviewMinHeight = minHeight,
        };

        Assert.Equal(preview, photo.WillDecodeEmbeddedPreview);
        Assert.Equal(preview ? (800u, 600u) : (6000u, 4000u), photo.EstimatedDecodeSize);
    }


    /// <summary>
    /// Invalid preferred frame indices fall back to the first frame before codec selection.
    /// </summary>
    [Theory]
    [InlineData(-1, 2)]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(4, 3)]
    public void GetDefaultFrameIndex_RejectsOutOfRangeFrames(int preferred, uint frames)
    {
        using var photo = new Photo();
        photo.Metadata.DefaultFrameIndex = preferred;
        photo.Metadata.FrameCount = frames;

        Assert.Equal(0, photo.GetDefaultFrameIndex());
    }


    /// <summary>
    /// Releasing a frame transfers ownership without losing its cache cost.
    /// </summary>
    [Theory]
    [InlineData(SKColorType.Rgba8888, 4)]
    [InlineData(SKColorType.RgbaF16, 8)]
    public void ReleaseFrame_RequiresExactImageAndKeepsPixelCost(SKColorType type, int bytesPerPixel)
    {
        using var frame = CreateImage(type: type);
        using var other = CreateImage(type: type);
        using var photo = new Photo(frame);

        Assert.Equal(bytesPerPixel, photo.BytesPerPixel);
        Assert.False(photo.ReleaseFrame(other));
        Assert.Same(frame, photo.Bitmap);
        Assert.True(photo.ReleaseFrame(frame));
        Assert.False(photo.ReleaseFrame(frame));
        Assert.Null(photo.Bitmap);
        Assert.Equal(bytesPerPixel, photo.BytesPerPixel);

        photo.Dispose();
        Assert.False(frame.IsDisposed());
    }


    /// <summary>
    /// Unloading waits until the last background reader releases its pin.
    /// </summary>
    [Fact]
    public async Task Unload_WaitsForAllPinsAndKeepsMetadata()
    {
        using var photo = new Photo(CreateImage()) { Error = new InvalidDataException() };
        var image = Assert.IsType<SKImage>(photo.Bitmap);
        var metadata = photo.Metadata;
        using var first = photo.PinBitmap();
        using var second = photo.PinBitmap();

        photo.Unload();
        first.Dispose();
        first.Dispose();
        Assert.Same(image, photo.Bitmap);
        Assert.False(image.IsDisposed());
        second.Dispose();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (!image.IsDisposed()) await Task.Delay(10, timeout.Token);

        Assert.Null(photo.Bitmap);
        Assert.Equal(PhotoState.None, photo.State);
        Assert.Null(photo.Error);
        Assert.Same(metadata, photo.Metadata);
        Assert.False(metadata.IsDisposed);
    }


    /// <summary>
    /// Clipboard and disposed photos need no thumbnail provider.
    /// </summary>
    [Fact]
    public async Task LoadThumbnailAsync_SkipsClipboardAndDisposedPhotos()
    {
        using var photo = new Photo(CreateImage());
        var token = TestContext.Current.CancellationToken;
        await photo.LoadThumbnailAsync(120, true, token);
        photo.CancelThumbnailLoading();
        await photo.UnloadThumbnailAsync();
        Assert.Null(photo.GalleryThumbnail);

        photo.FilePath = "closed.jpg";
        photo.Dispose();
        await photo.LoadThumbnailAsync(120, false, token);
        Assert.Null(photo.GalleryThumbnail);
    }


    /// <summary>
    /// Builds an asymmetric raster with a known pixel format.
    /// </summary>
    private static SKImage CreateImage(int width = 6, int height = 3, SKColorType type = SKColorType.Rgba8888)
    {
        using var bitmap = new SKBitmap(width, height, type, SKAlphaType.Premul);
        bitmap.Erase(SKColors.Red);
        return SKImage.FromBitmap(bitmap);
    }
}

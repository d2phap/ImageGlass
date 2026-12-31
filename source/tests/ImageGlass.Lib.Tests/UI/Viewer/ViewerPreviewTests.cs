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
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using ImageGlass.Common;
using ImageGlass.Common.Photoing;
using ImageGlass.Lib.Tests.Common.Extensions;
using ImageGlass.Lib.Tests.Common.Photoing;
using ImageGlass.Lib.Tests.Common.Photoing.Codecs.Registry;
using ImageGlass.UI.Viewer;
using ImageGlass.UI.Viewer.ZoomAndPan;
using System;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.UI.Viewer;


[Collection<DrawingCollection>]
public sealed class ViewerPreviewTests(DrawingSession session) : IClassFixture<DrawingSession>
{
    /// <summary>
    /// Window Fit must see the oriented source dimensions on the first preview zoom.
    /// </summary>
    [Theory]
    [InlineData(4800, 2700, 768, 432)]
    [InlineData(2700, 4800, 338, 600)]
    [InlineData(800, 500, 800, 500)]
    public Task PreviewFitsBeforeFullDecode(int width, int height, int thumbWidth, int thumbHeight)
        => session.RunAsync(() =>
        {
            using var photo = new PreviewPhoto();
            photo.Metadata.Width = (uint)width;
            photo.Metadata.Height = (uint)height;
            photo.GalleryThumbnail = new WriteableBitmap(new PixelSize(thumbWidth, thumbHeight),
                new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);

            var viewer = new ViewerControl { IsWindowFitMode = true };
            viewer.ShouldLoadFullResolution.SetFalse();
            ViewerZoomEventArgs? firstZoom = null;
            viewer.ZoomChanged += (_, e) => firstZoom ??= e;

            var load = viewer.SetPhotoAsync(photo);
            Assert.True(load.IsCompletedSuccessfully, load.Exception?.ToString());
            Assert.NotNull(firstZoom);
            Assert.True(firstZoom.IsPreviewingImage);
            Assert.True(firstZoom.IsZoomModeChange);
            Assert.Equal(ZoomChangeSource.ZoomMode, firstZoom.ChangeSource);

            var (size, scale) = viewer.GetZoomSource(viewer.BitmapSize);
            Assert.Equal(new Size(width, height), size);
            Assert.Equal(Math.Min((double)width / thumbWidth, (double)height / thumbHeight), scale);

            viewer.Measure(size);
            viewer.Arrange(new Rect(size));
            Assert.Equal(new Rect(size), viewer.DrawingArea);
            Assert.Equal(scale, viewer.ZoomFactor, 6);
            Assert.Equal(thumbWidth * scale, viewer.DestRect.Width, 6);
            Assert.Equal(thumbHeight * scale, viewer.DestRect.Height, 6);

            var half = size / 2;
            viewer.Measure(half);
            viewer.Arrange(new Rect(half));
            Assert.Equal(new Rect(half), viewer.DrawingArea);
            Assert.Equal(scale / 2, viewer.ZoomFactor, 6);

            viewer.SetZoomMode(ZoomMode.LockZoom);
            Assert.Equal(scale / 2, viewer.ZoomFactor, 6);

            var thumbnailSize = viewer.BitmapSize;
            viewer.UnloadPhoto();
            Assert.Equal((thumbnailSize, 1d), viewer.GetZoomSource(thumbnailSize));
        });


    /// <summary>
    /// A skipped preview must leave Window Fit and the current zoom alone.
    /// </summary>
    [Theory]
    [InlineData(false, ZoomMode.AutoZoom)]
    [InlineData(true, ZoomMode.LockZoom)]
    public Task SkippedPreviewKeepsZoom(bool enablePreview, ZoomMode mode)
        => session.RunAsync(() =>
        {
            using var photo = new PreviewPhoto();
            var viewer = new ViewerControl { EnableImagePreview = enablePreview, IsWindowFitMode = true, ZoomMode = mode };
            viewer.ShouldLoadFullResolution.SetFalse();
            viewer.SetZoomFactor(0.75, false);
            var zoomChanged = false;
            viewer.ZoomChanged += (_, _) => zoomChanged = true;

            var load = viewer.SetPhotoAsync(photo);
            Assert.True(load.IsCompletedSuccessfully, load.Exception?.ToString());
            Assert.False(zoomChanged);
            Assert.Equal(default, viewer.BitmapSize);
            Assert.Equal(0.75, viewer.ZoomFactor);
            viewer.UnloadPhoto();
        });


    /// <summary>
    /// Failed loads must remove both the previous frame's dimensions and any preview dimensions.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedPhotoClearsTitleDimensions(bool cached)
    {
        var recoveredDimensions = await session.RunAsync(async () =>
        {
            using var registry = new CodecRegistry();
            var failure = new InvalidOperationException("Invalid frame");
            registry.Register(new TestCodec("broken")
            {
                ReadMetadata = (path, _, _) => new PhotoMetadata(path) { Width = 640, Height = 480 },
                Decode = (_, _, _, _) => throw failure,
            });
            using var broken = new PagePhoto(registry);
            if (cached)
            {
                await broken.LoadAsync(false);
            }
            else
            {
                broken.GalleryThumbnail = new WriteableBitmap(new PixelSize(32, 24),
                    new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            }

            var viewer = new ViewerControl { EnableImagePreview = true };
            using var status = new AppStatusInfo(viewer);
            string? dimensions = null;
            status.Changed += (_, _) => dimensions = status.GetItems().Find(i => i.Tag == AppStatusInfo.Dimension).Value;

            using var first = new Photo(PhotoTestFiles.Image(80, 60));
            await viewer.SetPhotoAsync(first);
            await Dispatcher.Yield(DispatcherPriority.Background);
            Assert.Equal("80×60", dimensions);

            await viewer.SetPhotoAsync(broken);
            await Dispatcher.Yield(DispatcherPriority.Background);
            Assert.Same(failure, broken.Error);
            Assert.Null(dimensions);

            using var next = new Photo(PhotoTestFiles.Image(50, 40));
            await viewer.SetPhotoAsync(next);
            await Dispatcher.Yield(DispatcherPriority.Background);
            viewer.UnloadPhoto();
            return dimensions;
        });

        Assert.Equal("50×40", recoveredDimensions);
    }


    /// <summary>
    /// Selecting a page requests a window refit while animation playback only refits the viewport.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PageNavigationDistinguishesPlaybackAndPreservesManualZoom(bool manual)
    {
        var navigation = await session.RunAsync(async () =>
        {
            using var registry = new CodecRegistry();
            registry.Register(new TestCodec("pages")
            {
                ReadMetadata = (path, _, _) => new PhotoMetadata(path) { FrameCount = 2 },
                Decode = (_, options, _, _) =>
                {
                    var size = options.FrameIndex == 0 ? new Size(71, 135) : new Size(134, 71);
                    return new CodecDecodeResult
                    {
                        Size = size,
                        SingleFrame = PhotoTestFiles.Image((int)size.Width, (int)size.Height),
                    };
                },
            });
            using var photo = new PagePhoto(registry);
            await photo.LoadAsync(false);
            var viewer = new ViewerControl { IsWindowFitMode = true };
            await viewer.SetPhotoAsync(photo);
            Assert.Equal(new Size(71, 135), viewer.BitmapSize);
            if (manual) viewer.SetZoomFactor(0.75, true);

            ViewerZoomEventArgs? change = null;
            viewer.ZoomChanged += (_, e) => change = e;
            await viewer.ViewFrameAsync(1);
            Assert.Equal(new Size(134, 71), viewer.BitmapSize);
            var selected = change;
            viewer.RefitForFrameSize(new Size(71, 135));
            Assert.Equal(ZoomChangeSource.FrameChanged, change?.ChangeSource);
            viewer.UnloadPhoto();
            return selected;
        });

        Assert.NotNull(navigation);
        Assert.Equal(ZoomChangeSource.FrameNavigation, navigation.ChangeSource);
        Assert.Equal(manual, navigation.IsManualZoom);
        if (manual) Assert.Equal(0.75, navigation.ZoomFactor);
    }


    private sealed class PagePhoto(CodecRegistry registry) : Photo("pages.raw")
    {
        internal override CodecRegistry Codecs => registry;
        internal override (bool EnableVectorRenderer, bool IsDestColorProfileSupported) DecodeSettings => (false, false);
    }


    private sealed class PreviewPhoto : Photo
    {
        /// <summary>
        /// Supplies a cached gallery preview without touching the file system.
        /// </summary>
        public override Task LoadAsync(bool useCache, Func<PhotoLoadingEventArgs, Task>? handleProgressFn = null,
            bool skipLoadingEvent = false)
            => handleProgressFn!(new(PhotoState.Preview, this, default));
    }
}

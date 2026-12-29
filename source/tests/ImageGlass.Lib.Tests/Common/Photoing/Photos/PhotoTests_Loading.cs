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
using ImageGlass.Common.Photoing;
using ImageGlass.Lib.Tests.Common.Photoing.Codecs.Registry;
using ImageMagick;
using SkiaSharp;
using Svg.Skia;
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
    /// The loading callback receives metadata before pixels and the completed image afterwards.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadAsync_DispatchesProgressAndReusesLoadedImage(bool skipPreview)
    {
        using var registry = new CodecRegistry();
        using var photo = new TestPhoto(registry);
        var reads = 0;
        var decodes = 0;
        photo.ReadOptions = new PhotoReadOptions
        {
            OnlyLoadRawPreview = true,
            PreviewMinWidth = 800,
            PreviewMinHeight = 500,
            FrameIndex = 2,
        };
        CodecSelectionContext? context = null;
        registry.Register(new TestCodec("test")
        {
            ReadMetadata = (path, _, _) =>
            {
                reads++;
                return new PhotoMetadata(path)
                {
                    FrameCount = 3,
                    DefaultFrameIndex = 1,
                    RawThumbnail = new ImageProfile("dng:thumbnail", new byte[] { 1 }),
                };
            },
            Decode = (_, options, selection, _) =>
            {
                decodes++;
                context = selection;
                return Raster(options.FrameIndex);
            },
        });
        var events = new List<PhotoLoadingEventArgs>();

        await photo.LoadAsync(false, e =>
        {
            events.Add(e);
            return Task.CompletedTask;
        }, skipPreview);

        Assert.Null(photo.Error);
        Assert.Equal(PhotoState.Loaded, photo.State);
        Assert.Equal(skipPreview ? 1 : 2, events.Count);
        if (!skipPreview) Assert.Equal(PhotoState.Preview, events[0].State);
        Assert.Equal(PhotoState.Loaded, events[^1].State);
        Assert.All(events, e =>
        {
            Assert.Same(photo, e.Photo);
            Assert.Same(photo.Metadata, e.Metadata);
            Assert.Equal(photo.CancelToken, e.CancelToken);
        });
        Assert.NotNull(context);
        Assert.True(context.EnableVectorRenderer);
        Assert.True(context.IsDestColorProfileSupported);
        Assert.True(context.LoadRawThumbnailOnly);
        Assert.False(context.LoadOtherThumbnailOnly);
        Assert.Equal((800, 500), (context.PreviewMinWidth, context.PreviewMinHeight));
        Assert.Equal("test", photo.CodecId);
        Assert.Equal(0.5, photo.DecodeScale);
        Assert.Equal(0, photo.FrameIndex);
        Assert.Equal(0, photo.ReadOptions.FrameIndex);
        Assert.Equal((6u, 3u), (photo.Width, photo.Height));

        events.Clear();
        await photo.LoadAsync(true, e =>
        {
            events.Add(e);
            return Task.CompletedTask;
        });

        var cached = Assert.Single(events);
        Assert.Equal(PhotoState.Loaded, cached.State);
        Assert.False(cached.CancelToken.CanBeCanceled);
        Assert.Same(photo.Bitmap, await photo.GetFrameAsync(0));
        Assert.Equal((1, 1), (reads, decodes));
    }


    /// <summary>
    /// The metadata task can be reused until an explicit refresh replaces and disposes its result.
    /// </summary>
    [Fact]
    public async Task LoadMetadataAsync_ReusesAndRefreshesTheCachedRead()
    {
        using var registry = new CodecRegistry();
        using var photo = new TestPhoto(registry);
        var reads = 0;
        registry.Register(new TestCodec("test")
        {
            ReadMetadata = (path, options, _) =>
            {
                reads++;
                return new PhotoMetadata(path) { Width = options!.Width, FrameCount = 1 };
            },
        });
        var token = TestContext.Current.CancellationToken;

        await photo.LoadMetadataAsync(true, new PhotoReadOptions { Width = 200 }, token);
        var first = photo.Metadata;
        await photo.LoadMetadataAsync(true, token: token);
        Assert.Same(first, photo.Metadata);
        Assert.Equal(1, reads);
        Assert.Equal(200u, first.Width);

        await photo.LoadMetadataAsync(false, new PhotoReadOptions { Width = 400 }, token);
        Assert.Equal(2, reads);
        Assert.True(first.IsDisposed);
        Assert.Equal(400u, photo.Metadata.Width);
        Assert.Equal(400u, photo.ReadOptions.Width);
    }


    /// <summary>
    /// Cancelling a thumbnail waiter must not restart the viewer's metadata read.
    /// </summary>
    [Fact]
    public async Task LoadMetadataAsync_CancelledWaiterLeavesTheSharedReadRunning()
    {
        using var registry = new CodecRegistry();
        using var photo = new TestPhoto(registry, "drawing.svg");
        var token = TestContext.Current.CancellationToken;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var resume = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = 0;
        registry.Register(new TestCodec("test")
        {
            ReadMetadata = (path, _, _) =>
            {
                Interlocked.Increment(ref reads);
                started.TrySetResult();
                if (!resume.Wait(TimeSpan.FromSeconds(10), token)) throw new TimeoutException();
                return new PhotoMetadata(path) { FrameCount = 1, Width = 80 };
            },
        });

        var thumbnail = photo.LoadMetadataAsync(true, token: cancel.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        var viewer = photo.LoadMetadataAsync(true, token: token);
        try
        {
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => thumbnail);
            Assert.False(viewer.IsCompleted);
        }
        finally
        {
            resume.Set();
        }

        await viewer;
        Assert.Equal(1, reads);
        Assert.Equal(80u, photo.Metadata.Width);
    }


    /// <summary>
    /// A failed metadata task must not poison later cache reads.
    /// </summary>
    [Fact]
    public async Task LoadMetadataAsync_RetriesAfterTransientFailure()
    {
        using var registry = new CodecRegistry();
        using var photo = new TestPhoto(registry);
        var reads = 0;
        registry.Register(new TestCodec("test")
        {
            ReadMetadata = (path, _, _) => ++reads == 1
                ? throw new IOException("busy")
                : new PhotoMetadata(path) { FrameCount = 4 },
        });
        var token = TestContext.Current.CancellationToken;

        await photo.LoadMetadataAsync(true, token: token);
        Assert.Equal(0u, photo.Metadata.FrameCount);
        await photo.LoadMetadataAsync(true, token: token);

        Assert.Equal(2, reads);
        Assert.Equal(4u, photo.Metadata.FrameCount);
    }


    /// <summary>
    /// A queued cache reader joins the active load unless both requests are cancelled.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadAsync_CoalescesConcurrentLoadsAndHonorsCancellation(bool cancel)
    {
        using var registry = new CodecRegistry();
        using var photo = new TestPhoto(registry);
        var decodes = 0;
        registry.Register(new TestCodec("test")
        {
            ReadMetadata = (path, _, _) => new PhotoMetadata(path) { FrameCount = 1 },
            Decode = (_, _, _, _) =>
            {
                decodes++;
                return Raster(0);
            },
        });
        var preview = new TaskCompletionSource<PhotoLoadingEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var token = TestContext.Current.CancellationToken;
        var first = photo.LoadAsync(true, async e =>
        {
            if (e.State != PhotoState.Preview) return;
            preview.SetResult(e);
            await resume.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        });

        var progress = await preview.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        var events = new List<PhotoState>();
        var queued = photo.LoadAsync(true, e =>
        {
            events.Add(e.State);
            return Task.CompletedTask;
        });
        Assert.False(queued.IsCompleted);
        if (cancel) photo.CancelLoading();
        resume.SetResult();
        await Task.WhenAll(first, queued).WaitAsync(TimeSpan.FromSeconds(5), token);

        Assert.Equal(cancel, progress.CancelToken.IsCancellationRequested);
        Assert.Equal(cancel ? 0 : 1, decodes);
        Assert.Equal(cancel ? PhotoState.None : PhotoState.Loaded, photo.State);
        if (cancel) Assert.Empty(events);
        else Assert.Equal(PhotoState.Loaded, Assert.Single(events));
    }


    /// <summary>
    /// A genuine decoder error reaches the loaded callback without a silent retry.
    /// </summary>
    [Fact]
    public async Task LoadAsync_ReportsDecodeFailureToTheCaller()
    {
        using var registry = new CodecRegistry();
        using var photo = new TestPhoto(registry);
        var failure = new InvalidDataException("invalid frame");
        registry.Register(new TestCodec("test")
        {
            ReadMetadata = (path, _, _) => new PhotoMetadata(path) { FrameCount = 1 },
            Decode = (_, _, _, _) => throw failure,
        });
        Exception? reported = null;

        await photo.LoadAsync(false, e =>
        {
            if (e.State == PhotoState.Loaded) reported = e.Photo.Error;
            return Task.CompletedTask;
        });

        Assert.Same(failure, reported);
        Assert.Same(failure, photo.Error);
        Assert.Equal(PhotoState.Loaded, photo.State);
        Assert.Null(photo.Bitmap);
    }


    /// <summary>
    /// A decoder that returns no content allows the built-in fallback to recover the file.
    /// </summary>
    [Fact]
    public async Task LoadAsync_RetriesAnEmptyDecodeWithMagick()
    {
        var directory = Directory.CreateTempSubdirectory("ig-photo-");
        try
        {
            var path = Path.Combine(directory.FullName, "image.png");
            using var image = CreateImage();
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, png.ToArray());
            using var registry = new CodecRegistry();
            using var photo = new TestPhoto(registry, path);
            photo.ReadOptions.SkipDisplayProfile = true;
            var calls = 0;
            registry.Register(new TestCodec("empty")
            {
                ReadMetadata = (file, _, _) => new PhotoMetadata(file) { Width = 6, Height = 3, FrameCount = 1 },
                Decode = (_, _, _, _) =>
                {
                    calls++;
                    return new CodecDecodeResult();
                },
            });

            await photo.LoadAsync(false);

            Assert.Equal(1, calls);
            Assert.Null(photo.Error);
            Assert.Equal(registry.FallbackDecodeCodec.CodecId, photo.CodecId);
            var frame = Assert.IsType<SKImage>(photo.Bitmap);
            Assert.Equal((6, 3), (frame.Width, frame.Height));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }


    /// <summary>
    /// Vector output transfers to the photo without a raster fallback.
    /// </summary>
    [Fact]
    public async Task LoadAsync_TakesOwnershipOfVectorSource()
    {
        using var registry = new CodecRegistry();
        using var photo = new TestPhoto(registry);
        var size = new Size(100, 50);
        var vector = new SkiaVectorSource(new SKSvg(), size, null);
        registry.Register(new TestCodec("vector")
        {
            ReadMetadata = (path, _, _) => new PhotoMetadata(path) { IsVector = true, FrameCount = 1 },
            Decode = (_, _, _, _) => new CodecDecodeResult { VectorSource = vector, Size = size, CodecId = "vector" },
        });

        await photo.LoadAsync(false);
        Assert.Null(photo.Error);
        Assert.Same(vector, photo.Bitmap);
        Assert.Equal(size, photo.Size);
        Assert.False(vector.IsDisposed);

        photo.UnloadBitmap();
        Assert.True(vector.IsDisposed);
    }


    /// <summary>
    /// Uses distinct page sizes to detect stale frames and accidental replacement of the displayed image.
    /// </summary>
    private static CodecDecodeResult Raster(int index)
    {
        return new CodecDecodeResult
        {
            CodecId = "test",
            ContentKind = CodecContentKind.StaticRaster,
            SingleFrame = CreateImage(6 + index, 3),
            Size = new Size(6 + index, 3),
            DecodeScale = 0.5,
            HasBakedDisplayProfile = index == 1,
        };
    }


    private sealed class TestPhoto : Photo
    {
        internal override CodecRegistry Codecs { get; }
        internal override (bool EnableVectorRenderer, bool IsDestColorProfileSupported) DecodeSettings => (true, true);


        /// <summary>
        /// Uses an isolated registry for a file-backed photo.
        /// </summary>
        public TestPhoto(CodecRegistry registry, string path = "photo.raw") : base(path)
        {
            Codecs = registry;
        }


        /// <summary>
        /// Uses an isolated registry for clipboard saves.
        /// </summary>
        public TestPhoto(CodecRegistry registry, SKImage image) : base(image)
        {
            Codecs = registry;
        }
    }
}

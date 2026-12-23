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
using ImageGlass.Lib.Tests.Common.Photoing.Codecs.Registry;
using ImageMagick;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Codecs;


public class PhotoFrameTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;


    /// <summary>
    /// A declined first decoder must not be tried again for each subsequent page.
    /// </summary>
    [Fact]
    public async Task OpenAsync_UsesTheFirstSuccessfulCodecAndTransfersEachFrameOnce()
    {
        using var registry = new CodecRegistry();
        var declined = 0;
        var requests = new List<PhotoReadOptions>();
        var first = PhotoTestFiles.Image();
        registry.Register(new TestCodec("decline")
        {
            DecodePriority = 2000,
            ReadMetadata = (path, _, _) => new PhotoMetadata(path) { FrameCount = 3 },
            Decode = (_, _, _, _) =>
            {
                declined++;
                throw new CodecDeclinedException("Other format");
            },
        });
        registry.Register(new TestCodec("pages")
        {
            MetadataPriority = 0,
            Decode = (_, options, context, _) =>
            {
                Assert.False(context.EnableVectorRenderer);
                Assert.True(context.IsDestColorProfileSupported);
                requests.Add(options);
                return new CodecDecodeResult { SingleFrame = requests.Count == 1 ? first : PhotoTestFiles.Image() };
            },
        });
        var options = new PhotoReadOptions { FrameIndex = 2, SkipDisplayProfile = true };
        using var reader = await PhotoFrameReader.OpenAsync(registry, true, "pages.raw", options, Token);
        Assert.NotNull(reader);
        Assert.Equal(3, reader.FrameCount);

        using var zero = await reader.ReadFrameAsync(0, 20, Token);
        using var one = await reader.ReadFrameAsync(1, 90, Token);
        using var again = await reader.ReadFrameAsync(0, 10, Token);

        Assert.Same(first, zero);
        Assert.NotNull(one);
        Assert.NotNull(again);
        Assert.NotSame(first, again);
        Assert.Equal(1, declined);
        Assert.Equal([0, 1, 0], requests.Select(o => o.FrameIndex));
        Assert.Equal([0u, 90u, 10u], requests.Select(o => o.Width));
        Assert.All(requests, o => Assert.Equal(o.Width, o.Height));
        Assert.All(requests, o => Assert.True(o.SkipDisplayProfile));
        Assert.Equal(2, options.FrameIndex);

        reader.Dispose();
        Assert.True(reader.Metadata.IsDisposed);
        Assert.False(first.IsDisposed());
        Assert.Null(await reader.ReadFrameAsync(1, 0, Token));
    }


    /// <summary>
    /// Failed metadata reads return no reader, while cancellation remains distinguishable.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpenAsync_HandlesMetadataFailure(bool cancel)
    {
        using var registry = new CodecRegistry();
        registry.Register(new TestCodec("failed")
        {
            ReadMetadata = (_, _, _) => throw (cancel ? new OperationCanceledException() : new IOException()),
        });

        var opening = PhotoFrameReader.OpenAsync(registry, false, "missing.raw", new(), Token);
        if (cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
        else Assert.Null(await opening);
    }


    /// <summary>
    /// Cancellation while waiting for a page does not consume the pending first frame.
    /// </summary>
    [Fact]
    public async Task ReadFrameAsync_CancelledRequestLeavesFirstFrameOwnedByReader()
    {
        using var registry = new CodecRegistry();
        var image = PhotoTestFiles.Image();
        registry.Register(new TestCodec("still")
        {
            ReadMetadata = (path, _, _) => new PhotoMetadata(path),
            Decode = (_, _, _, _) => new CodecDecodeResult { SingleFrame = image },
        });
        using var reader = await PhotoFrameReader.OpenAsync(registry, false, "still.raw", new(), Token);
        Assert.NotNull(reader);
        Assert.Equal(1, reader.FrameCount);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadFrameAsync(0, 0, cancel.Token));
        Assert.False(image.IsDisposed());
        reader.Dispose();
        Assert.True(image.IsDisposed());
    }


    /// <summary>
    /// Animator frames belong to its cache and readers receive independent copies.
    /// </summary>
    [Fact]
    public async Task ReadFrameAsync_CopiesAnimationFramesAndDisposesUnusedRaster()
    {
        using var registry = new CodecRegistry();
        var extra = PhotoTestFiles.Image();
        var animator = new FrameSource();
        RegisterAnimation(registry, animator, extra);
        using var reader = await PhotoFrameReader.OpenAsync(registry, true, "animation.raw", new(), Token);
        Assert.NotNull(reader);
        Assert.Equal(2, reader.FrameCount);
        Assert.True(extra.IsDisposed());

        using var frame = await reader.ReadFrameAsync(1, 0, Token);
        Assert.NotNull(frame);
        Assert.NotSame(animator.Images[1], frame);
        Assert.Equal(SKColors.Blue, Pixel(frame));
        reader.Dispose();

        Assert.True(animator.IsDisposed);
        Assert.True(animator.Images[1].IsDisposed());
        Assert.Equal(SKColors.Blue, Pixel(frame));
    }


    /// <summary>
    /// A page decoder that returns no pixels falls back to reading the file with Magick.
    /// </summary>
    [Fact]
    public async Task ReadFrameAsync_FallsBackToTheSourceWhenPageIsEmpty()
    {
        using var files = new PhotoTestFiles();
        using var registry = new CodecRegistry();
        var path = files.Png();
        registry.Register(new TestCodec("empty")
        {
            ReadMetadata = (name, _, _) => new PhotoMetadata(name) { FrameCount = 1 },
            Decode = (_, _, _, _) => new CodecDecodeResult(),
        });

        using var reader = await PhotoFrameReader.OpenAsync(registry, false, path, new() { SkipDisplayProfile = true }, Token);
        Assert.NotNull(reader);
        using var result = await reader.ReadFrameAsync(0, 0, Token);

        Assert.NotNull(result);
        Assert.Equal(SKColors.Red, Pixel(result));
    }


    /// <summary>
    /// Export reuses page zero and pads one-based output names for lexical ordering.
    /// </summary>
    [Fact]
    public async Task SaveFramesAsync_WritesEachPageOnceAndDisposesOwnedImages()
    {
        using var files = new PhotoTestFiles();
        using var registry = new CodecRegistry();
        var dir = files.FileName("export");
        var frames = new List<SKImage>();
        using var meta = new PhotoMetadata("multi.part.raw") { FrameCount = 10 };
        registry.Register(new TestCodec("pages")
        {
            ReadMetadata = (_, _, _) => meta,
            Decode = (_, options, _, _) =>
            {
                var frame = PhotoTestFiles.Image(options.FrameIndex + 1, 2);
                frames.Add(frame);
                return new CodecDecodeResult { SingleFrame = frame };
            },
        });

        var count = 0;
        await foreach (var page in PhotoFrameExporter.SaveFramesAsync(registry, new(), meta.FilePath, dir, Token))
        {
            count++;
            Assert.Equal((count, 10, $"multi.part - {count:D2}.png"), page);
            using var saved = SKBitmap.Decode(Path.Combine(dir, page.FileName));
            Assert.Equal(count, saved.Width);
            Assert.True(frames[^1].IsDisposed());
        }

        Assert.Equal(10, count);
        Assert.Equal(count, frames.Count);
        Assert.True(meta.IsDisposed);
    }


    /// <summary>
    /// Early disposal and cancellation both release the animation and skip remaining output.
    /// </summary>
    [Theory]
    [InlineData("break")]
    [InlineData("cancel")]
    [InlineData("complete")]
    public async Task SaveFramesAsync_RespectsAnimationLifetime(string finish)
    {
        using var files = new PhotoTestFiles();
        using var registry = new CodecRegistry();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var extra = PhotoTestFiles.Image();
        var animator = new FrameSource();
        RegisterAnimation(registry, animator, extra);
        var count = 0;

        await foreach (var page in PhotoFrameExporter.SaveFramesAsync(registry, new(), "clip.raw", files.Root.FullName, cancel.Token))
        {
            Assert.Equal(2, page.FrameCount);
            Assert.True(extra.IsDisposed());
            Assert.False(animator.Images[count].IsDisposed());
            using var result = SKBitmap.Decode(files.FileName(page.FileName));
            Assert.Equal(count++ == 0 ? SKColors.Red : SKColors.Blue, result.GetPixel(0, 0));
            if (finish == "break") break;
            if (finish == "cancel") cancel.Cancel();
        }

        Assert.Equal(finish == "complete" ? 2 : 1, count);
        Assert.Equal(count, files.Root.GetFiles().Length);
        Assert.True(animator.IsDisposed);
    }


    /// <summary>
    /// A built-in multi-page source uses the collection decoder and exports real PNGs.
    /// </summary>
    [Fact]
    public async Task SaveFramesAsync_ExportsMagickCollection()
    {
        using var files = new PhotoTestFiles();
        using var registry = new CodecRegistry();
        var path = files.FileName("pages.tiff");
        using (var pages = new MagickImageCollection())
        {
            pages.Add(new MagickImage(MagickColors.Red, 6, 4));
            pages.Add(new MagickImage(MagickColors.Blue, 6, 4));
            pages.Write(path);
        }

        var results = await PhotoFrameExporter.SaveFramesAsync(registry, new(), path, files.Root.FullName, Token)
            .ToListAsync(Token);

        Assert.Equal(["pages - 1.png", "pages - 2.png"], results.Select(r => r.FileName));
        using var last = SKBitmap.Decode(files.FileName(results[1].FileName));
        Assert.Equal(SKColors.Blue, last.GetPixel(0, 0));
    }


    /// <summary>
    /// Supplies both a disposable poster and a two-frame animator for a single decode.
    /// </summary>
    private static void RegisterAnimation(CodecRegistry registry, FrameSource animator, SKImage extra)
    {
        registry.Register(new TestCodec("animated")
        {
            ReadMetadata = (path, _, _) => new PhotoMetadata(path) { FrameCount = 1 },
            Decode = (_, _, _, _) => new CodecDecodeResult { Animator = animator, SingleFrame = extra },
        });
    }


    /// <summary>
    /// Reads the first pixel without taking ownership of the source.
    /// </summary>
    private static SKColor Pixel(SKImage image)
    {
        using var bitmap = SKBitmap.FromImage(image);
        return bitmap.GetPixel(0, 0);
    }


    private sealed class FrameSource() : AnimatorImpl([new SKCodecFrameInfo(), new SKCodecFrameInfo()])
    {
        public SKImage[] Images { get; } = [PhotoTestFiles.Image(), PhotoTestFiles.Image(color: SKColors.Blue)];


        /// <summary>
        /// The reader requests frames directly.
        /// </summary>
        protected override void StartTimer() { }


        /// <summary>
        /// This source owns no running timer.
        /// </summary>
        protected override void StopTimer() { }


        /// <summary>
        /// Returns a borrowed image whose lifetime ends with the source.
        /// </summary>
        public override SKImage? GetRenderedFrameBitmap(uint frameIndex) => Images[frameIndex];


        /// <summary>
        /// Releases cached images after the final consumer exits.
        /// </summary>
        protected override void OnDisposing()
        {
            foreach (var image in Images) image.Dispose();
            base.OnDisposing();
        }
    }
}

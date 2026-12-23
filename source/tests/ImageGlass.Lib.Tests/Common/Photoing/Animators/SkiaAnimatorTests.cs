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
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Animators;


public class SkiaAnimatorTests
{
    /// <summary>
    /// The shortest positive frame duration sets the polling rate within the timer bounds.
    /// </summary>
    [Theory]
    [InlineData(16)]
    [InlineData(16, 0, -5)]
    [InlineData(16, 1000, 65)]
    [InlineData(10, 42, 0, 120)]
    [InlineData(4, 100, 16, 40)]
    [InlineData(2, 1, 30)]
    public void GetPollIntervalMs_UsesTheFastestFrame(int expected, params int[] delays)
    {
        var frames = delays.Select(ms => new SKCodecFrameInfo { Duration = ms }).ToArray();

        Assert.Equal(expected, SkiaAnimator.GetPollIntervalMs(frames));
    }


    /// <summary>
    /// Slow decodes reduce the number of catch-up frames within the eight millisecond budget.
    /// </summary>
    [Theory]
    [InlineData(0, 4)]
    [InlineData(1, 4)]
    [InlineData(2000, 4)]
    [InlineData(2001, 3)]
    [InlineData(4000, 2)]
    [InlineData(4001, 1)]
    [InlineData(16000, 1)]
    public void GetFrameBudget_BoundsTheCatchUpWork(int microseconds, int frames)
    {
        Assert.Equal(frames, SkiaAnimator.GetFrameBudget(microseconds));
    }


    /// <summary>
    /// The animator needs an open codec for the lifetime of the animation.
    /// </summary>
    [Fact]
    public void Constructor_RejectsANullCodec()
    {
        Assert.Throws<ArgumentNullException>("srcCodec", () => new SkiaAnimator(null, []));
    }


    /// <summary>
    /// A stale frame request must not index beyond the cache.
    /// </summary>
    [Theory]
    [InlineData(8u)]
    [InlineData(uint.MaxValue)]
    public void GetRenderedFrameBitmap_RejectsInvalidIndexes(uint index)
    {
        using var animator = CreateAnimator();

        Assert.Null(animator.GetRenderedFrameBitmap(index));
        Assert.NotNull(animator.GetRenderedFrameBitmap(0));
    }


    /// <summary>
    /// Only the decoding codec knows which pixels a partial frame inherits.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetRenderedFrameBitmap_ComposesSkippedFramesAndKeepsSnapshots(bool seekDirectly)
    {
        using var animator = CreateAnimator();
        var first = Assert.IsType<SKImage>(animator.GetRenderedFrameBitmap(0));
        Assert.Equal(SKColorType.Bgra8888, first.ColorType);
        Assert.Equal((8, 1), (first.Width, first.Height));
        Assert.Same(first, animator.GetRenderedFrameBitmap(0));

        if (!seekDirectly)
        {
            for (uint i = 1; i < 4; i++) Assert.NotNull(animator.GetRenderedFrameBitmap(i));
        }

        var fourth = Assert.IsType<SKImage>(animator.GetRenderedFrameBitmap(4));
        Assert.Same(fourth, animator.GetRenderedFrameBitmap(4));
        AssertRow(first, 0);
        AssertRow(fourth, 4);
        var second = Assert.IsType<SKImage>(animator.GetRenderedFrameBitmap(2));
        AssertRow(second, 2);
        AssertRow(fourth, 4);
    }


    /// <summary>
    /// The decoder must clear or restore a previous patch before drawing the next one.
    /// </summary>
    [Theory]
    [InlineData(GifDisposeMethod.None, true)]
    [InlineData(GifDisposeMethod.None, false)]
    [InlineData(GifDisposeMethod.Background, true)]
    [InlineData(GifDisposeMethod.Background, false)]
    [InlineData(GifDisposeMethod.Previous, true)]
    [InlineData(GifDisposeMethod.Previous, false)]
    public void GetRenderedFrameBitmap_RespectsFrameDisposal(GifDisposeMethod disposal, bool skip)
    {
        using var animator = CreateAnimator(disposal);
        Assert.NotNull(animator.GetRenderedFrameBitmap(0));
        if (!skip) AssertRow(Assert.IsType<SKImage>(animator.GetRenderedFrameBitmap(1)), 1);

        var image = Assert.IsType<SKImage>(animator.GetRenderedFrameBitmap(2));
        using var frame = SKBitmap.FromImage(image);
        var previous = frame.GetPixel(1, 0);
        if (disposal == GifDisposeMethod.Background)
        {
            Assert.Equal(0, previous.Alpha);
        }
        else
        {
            Assert.Equal(disposal == GifDisposeMethod.Previous ? SKColors.Red : SKColors.Blue, previous);
        }

        Assert.Equal(SKColors.Blue, frame.GetPixel(2, 0));
        Assert.Equal(SKColors.Red, frame.GetPixel(3, 0));
    }


    /// <summary>
    /// The composition buffer preserves high-bit-depth pixels reported by the native decoder.
    /// </summary>
    [Theory]
    [InlineData(SKColorType.Rgba8888, SKColorType.Bgra8888)]
    [InlineData(SKColorType.Rgb565, SKColorType.Bgra8888)]
    [InlineData(SKColorType.RgbaF16, SKColorType.RgbaF16)]
    [InlineData(SKColorType.RgbaF32, SKColorType.RgbaF32)]
    [InlineData(SKColorType.Rgba16161616, SKColorType.Rgba16161616)]
    [InlineData(SKColorType.Rgba1010102, SKColorType.Rgba1010102)]
    public void GetCompositeInfo_PreservesHighBitDepth(SKColorType source, SKColorType expected)
    {
        var info = new SKImageInfo(97, 13, source, SKAlphaType.Unpremul);

        var composite = SkiaAnimator.GetCompositeInfo(info);

        Assert.Equal(expected, composite.ColorType);
        Assert.Equal(SKAlphaType.Premul, composite.AlphaType);
        Assert.Equal((97, 13), (composite.Width, composite.Height));
    }


    /// <summary>
    /// Concurrent readers of the same page share one live snapshot.
    /// </summary>
    [Fact]
    public async Task GetRenderedFrameBitmap_SharesOneSnapshotBetweenReaders()
    {
        using var animator = CreateAnimator();
        var token = TestContext.Current.CancellationToken;
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readers = Enumerable.Range(0, 8).Select(async _ =>
        {
            await start.Task.WaitAsync(token);
            return animator.GetRenderedFrameBitmap(3);
        }).ToArray();

        start.SetResult();
        var frames = await Task.WhenAll(readers).WaitAsync(TimeSpan.FromSeconds(5), token);

        Assert.All(frames, frame => Assert.Same(frames[0], frame));
        AssertRow(Assert.IsType<SKImage>(frames[0]), 3);
    }


    /// <summary>
    /// Rendering across gaps, rewinds and cache eviction must match a fresh decode of every frame.
    /// </summary>
    [Theory]
    [InlineData(GifDisposeMethod.None)]
    [InlineData(GifDisposeMethod.Background)]
    [InlineData(GifDisposeMethod.Previous)]
    public void GetRenderedFrameBitmap_MatchesIndependentDecodesAcrossSeeks(GifDisposeMethod disposal)
    {
        using var reference = CreateGif(disposal);
        using var animator = CreateAnimator(disposal);
        using var expected = new SKBitmap(8, 1, SKColorType.Bgra8888, SKAlphaType.Premul);

        foreach (var index in new[] { 0, 1, 4, 7, 6, 3, 2, 5, 0, 7 })
        {
            expected.Erase(SKColors.Transparent);
            var result = reference.GetPixels(expected.Info, expected.GetPixels(), expected.RowBytes, new SKCodecOptions(index));
            Assert.Equal(SKCodecResult.Success, result);

            var frame = Assert.IsType<SKImage>(animator.GetRenderedFrameBitmap((uint)index));
            using var actual = SKBitmap.FromImage(frame);
            Assert.Equal(expected.Pixels, actual.Pixels);
        }
    }


    /// <summary>
    /// An externally released snapshot must be recreated without duplicating its eviction entry.
    /// </summary>
    [Fact]
    public void GetRenderedFrameBitmap_ReplacesDisposedEntriesAndEvictsInInsertionOrder()
    {
        using var animator = CreateAnimator();
        var first = Assert.IsType<SKImage>(animator.GetRenderedFrameBitmap(0));
        var second = Assert.IsType<SKImage>(animator.GetRenderedFrameBitmap(1));
        second.Dispose();

        var replacement = Assert.IsType<SKImage>(animator.GetRenderedFrameBitmap(1));
        Assert.NotSame(second, replacement);
        AssertRow(replacement, 1);
        for (uint i = 2; i <= 4; i++) Assert.NotNull(animator.GetRenderedFrameBitmap(i));
        Assert.Same(first, animator.GetRenderedFrameBitmap(0));

        Assert.NotNull(animator.GetRenderedFrameBitmap(5));
        Assert.True(first.IsDisposed());
        Assert.False(replacement.IsDisposed());
        Assert.NotNull(animator.GetRenderedFrameBitmap(6));
        Assert.True(replacement.IsDisposed());

        var rewind = Assert.IsType<SKImage>(animator.GetRenderedFrameBitmap(0));
        Assert.NotSame(first, rewind);
        AssertRow(rewind, 0);
    }


    /// <summary>
    /// An invalid frame in stale metadata must not cache a snapshot of an unsuccessful decode.
    /// </summary>
    [Fact]
    public void GetRenderedFrameBitmap_IgnoresFailedDecodesAndRecovers()
    {
        using var codec = CreateGif(GifDisposeMethod.None);
        using var animator = new SkiaAnimator(codec, new SKCodecFrameInfo[codec.FrameCount + 1]);
        var missing = (uint)codec.FrameCount;

        Assert.Null(animator.GetRenderedFrameBitmap(missing));
        Assert.Null(animator.GetRenderedFrameBitmap(missing));
        AssertRow(Assert.IsType<SKImage>(animator.GetRenderedFrameBitmap(2)), 2);
    }


    /// <summary>
    /// Disposing releases the codec and every live cache entry, including nonconsecutive frames.
    /// </summary>
    [Fact]
    public void Dispose_ReleasesCodecAndAllCachedImages()
    {
        using var codec = CreateGif(GifDisposeMethod.None);
        var animator = new SkiaAnimator(codec, new SKCodecFrameInfo[codec.FrameCount]);
        var first = Assert.IsType<SKImage>(animator.GetRenderedFrameBitmap(0));
        var last = Assert.IsType<SKImage>(animator.GetRenderedFrameBitmap(7));

        animator.Dispose();
        animator.Dispose();

        Assert.True(first.IsDisposed());
        Assert.True(last.IsDisposed());
        Assert.True(codec.IsDisposed());
        Assert.Null(animator.GetRenderedFrameBitmap(0));
    }


    /// <summary>
    /// Uses timing-only metadata so disposal and dependency information must come from the codec.
    /// </summary>
    private static SkiaAnimator CreateAnimator(GifDisposeMethod disposal = GifDisposeMethod.None)
    {
        var codec = CreateGif(disposal);
        return new SkiaAnimator(codec, new SKCodecFrameInfo[codec.FrameCount]);
    }


    /// <summary>
    /// The red background receives a one-pixel blue patch at each subsequent frame's index.
    /// </summary>
    private static SKCodec CreateGif(GifDisposeMethod disposal)
    {
        using var images = new MagickImageCollection();
        for (var i = 0; i < 8; i++)
        {
            images.Add(new MagickImage(i == 0 ? MagickColors.Red : MagickColors.Blue, i == 0 ? 8u : 1u, 1)
            {
                Page = new MagickGeometry(i, 0, 8, 1),
                GifDisposeMethod = i == 1 ? disposal : GifDisposeMethod.None,
                AnimationDelay = 4,
            });
        }

        using var data = SKData.CreateCopy(images.ToByteArray(MagickFormat.Gif));
        var codec = SKCodec.Create(data);
        Assert.NotNull(codec);
        Assert.Equal(8, codec.FrameCount);
        return codec;
    }


    /// <summary>
    /// Verifies that every patch up to the requested frame is present and later ones are absent.
    /// </summary>
    private static void AssertRow(SKImage image, int lastPatch)
    {
        using var bitmap = SKBitmap.FromImage(image);
        for (var x = 0; x < 8; x++)
        {
            var expected = x > 0 && x <= lastPatch ? SKColors.Blue : SKColors.Red;
            Assert.Equal(expected, bitmap.GetPixel(x, 0));
        }
    }
}

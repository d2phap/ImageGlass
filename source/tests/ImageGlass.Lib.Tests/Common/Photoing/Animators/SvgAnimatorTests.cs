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
using SkiaSharp;
using Svg.Skia;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Animators;


public class SvgAnimatorTests
{
    private const string MovingRectangle = """
        <svg xmlns="http://www.w3.org/2000/svg" width="100" height="20">
          <rect x="0" y="0" width="20" height="20" fill="red">
            <animate attributeName="x" from="0" to="80" dur="1s" fill="freeze"/>
          </rect>
        </svg>
        """;


    /// <summary>
    /// An empty SVG document has no picture to rasterize.
    /// </summary>
    [Fact]
    public void GetRenderedFrameBitmap_WithoutAPictureReturnsNull()
    {
        using var document = new SKSvg();
        using var animator = new SvgAnimator(document, new Lock(), _ => { }, () => { });

        Assert.Null(animator.GetRenderedFrameBitmap(0));
    }


    /// <summary>
    /// The raster fallback preserves the aspect ratio without enlarging small SVGs.
    /// </summary>
    [Theory]
    [InlineData(80, 20, 80, 20)]
    [InlineData(2048, 512, 1024, 256)]
    [InlineData(384, 1536, 256, 1024)]
    public void GetRenderedFrameBitmap_LimitsTheLongestSide(int width, int height, int expectedWidth, int expectedHeight)
    {
        using var document = LoadSvg($"""
            <svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height}">
              <rect width="{width}" height="{height}" fill="blue"/>
            </svg>
            """);
        using var animator = new SvgAnimator(document, new Lock(), _ => { }, () => { });

        using var image = animator.GetRenderedFrameBitmap(0);

        Assert.NotNull(image);
        Assert.Equal((expectedWidth, expectedHeight), (image.Width, image.Height));
        using var pixels = SKBitmap.FromImage(image);
        Assert.Equal(SKColors.Blue, pixels.GetPixel(expectedWidth / 2, expectedHeight / 2));
    }


    /// <summary>
    /// A static picture does not cause repaints when the animation clock advances.
    /// </summary>
    [Fact]
    public void AdvanceAnimation_IgnoresUnchangedPictures()
    {
        using var document = LoadSvg("""
            <svg xmlns="http://www.w3.org/2000/svg" width="12" height="8">
              <rect width="12" height="8" fill="red"/>
            </svg>
            """);
        var picture = document.Picture;
        using var animator = new SvgAnimator(document, new Lock(),
            _ => Assert.Fail("The picture did not change."), () => Assert.Fail("No repaint expected."));

        animator.AdvanceAnimation(TimeSpan.FromMilliseconds(100));

        Assert.Same(picture, document.Picture);
    }


    /// <summary>
    /// SMIL advances relative to the last picture while the viewer receives only one frame descriptor.
    /// </summary>
    [Fact]
    public void Play_UpdatesPicturesWithoutRepeatedFrameNotifications()
    {
        using var document = LoadSvg(MovingRectangle);
        Assert.True(document.HasAnimations);
        var posted = new Queue<Action>();
        var pictures = new List<SKPicture?>();
        var changes = new List<AnimatorFrameChangedEventArgs>();
        var invalidations = 0;
        using var animator = new SvgAnimator(document, new Lock(), pictures.Add, () => invalidations++)
        {
            PostFrameChange = posted.Enqueue,
        };
        animator.FrameChanged += (sender, e) =>
        {
            Assert.Same(animator, sender);
            changes.Add(e);
        };

        animator.Play();
        Assert.Empty(changes);
        animator.AdvanceAnimation(TimeSpan.FromMilliseconds(250));
        AssertPosition(animator, 30);
        animator.AdvanceAnimation(TimeSpan.FromMilliseconds(250));
        AssertPosition(animator, 50);
        animator.Pause();

        Assert.Equal(2, pictures.Count);
        Assert.NotSame(pictures[0], pictures[1]);
        Assert.Same(document.Picture, pictures[1]);
        Assert.Equal(2, invalidations);
        while (posted.TryDequeue(out var notify)) notify();
        var frame = Assert.Single(changes);
        Assert.Equal((0u, 1u, 0u, 0u), (frame.CurrentFrame, frame.FrameCount, frame.CurrentLoop, frame.LoopCount));
    }


    /// <summary>
    /// Seeking replaces the picture under the viewer lock before invalidating outside it.
    /// </summary>
    [Fact]
    public void SeekToTime_PublishesTheRequestedPictureBeforeRepainting()
    {
        using var document = LoadSvg(MovingRectangle);
        var gate = new Lock();
        var posted = new Queue<Action>();
        var calls = new List<string>();
        using var animator = new SvgAnimator(document, gate, picture =>
        {
            Assert.True(gate.IsHeldByCurrentThread);
            Assert.Same(document.Picture, picture);
            Assert.False(document.HasPendingAnimationFrame);
            calls.Add("picture");
        }, () =>
        {
            Assert.False(gate.IsHeldByCurrentThread);
            calls.Add("invalidate");
        })
        {
            PostFrameChange = posted.Enqueue,
        };
        animator.FrameChanged += (_, _) => calls.Add("frame");

        animator.SeekToTime(TimeSpan.FromMilliseconds(750));

        AssertPosition(animator, 70);
        Assert.Equal(["picture", "invalidate"], calls);
        Assert.Single(posted).Invoke();
        Assert.Equal(["picture", "invalidate", "frame"], calls);
        Assert.False(animator.IsPlaying);
    }


    /// <summary>
    /// Reset rewinds the document and keeps an earlier raster snapshot independent.
    /// </summary>
    [Fact]
    public void ResetAnimation_RewindsTheDocumentWithoutChangingExistingSnapshots()
    {
        using var document = LoadSvg(MovingRectangle);
        var invalidations = 0;
        SKPicture? latest = null;
        using var animator = new SvgAnimator(document, new Lock(), picture => latest = picture, () => invalidations++)
        {
            PostFrameChange = _ => { },
        };
        animator.SeekToTime(TimeSpan.FromMilliseconds(500));
        using var snapshot = animator.GetRenderedFrameBitmap(0);
        Assert.NotNull(snapshot);

        animator.ResetAnimation();

        AssertPosition(animator, 10);
        Assert.Same(document.Picture, latest);
        Assert.Equal(2, invalidations);
        Assert.False(animator.IsPlaying);
        using var pixels = SKBitmap.FromImage(snapshot);
        Assert.Equal(SKColors.Red, pixels.GetPixel(50, 10));
    }


    /// <summary>
    /// Restart through the shared animator API rewinds SMIL content as well as the frame counter.
    /// </summary>
    [Fact]
    public void Restart_RewindsTheSvgTimelineAndStartsPlayback()
    {
        using var document = LoadSvg(MovingRectangle);
        using var animator = new SvgAnimator(document, new Lock(), _ => { }, () => { })
        {
            PostFrameChange = _ => { },
        };
        animator.SeekToTime(TimeSpan.FromMilliseconds(750));
        AssertPosition(animator, 70);

        animator.Restart();

        Assert.True(animator.IsPlaying);
        AssertPosition(animator, 10);
        animator.AdvanceAnimation(TimeSpan.FromMilliseconds(250));
        AssertPosition(animator, 30);
    }


    /// <summary>
    /// Resetting an already started animation must leave a ticking clock when playback resumes.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResetAnimation_KeepsThePlaybackClockRunning(bool paused)
    {
        using var document = LoadSvg(MovingRectangle);
        using var animator = new SvgAnimator(document, new Lock(), _ => { }, () => { })
        {
            PostFrameChange = _ => { },
        };
        animator.Play();
        if (paused) animator.Pause();

        animator.ResetAnimation();
        Assert.Equal(!paused, animator.IsPlaying);
        if (paused) animator.Play();

        var elapsed = animator.Elapsed;
        Assert.True(SpinWait.SpinUntil(() => animator.Elapsed > elapsed, TimeSpan.FromSeconds(1)));
    }


    /// <summary>
    /// A late timeline command must leave the viewer's document and callbacks alone after teardown.
    /// </summary>
    [Fact]
    public void Dispose_IgnoresLateTimelineCommands()
    {
        using var document = LoadSvg(MovingRectangle);
        var original = document.Picture;
        var animator = new SvgAnimator(document, new Lock(),
            _ => Assert.Fail("The viewer no longer expects pictures."),
            () => Assert.Fail("The viewer no longer expects redraws."));
        animator.Dispose();

        animator.SeekToTime(TimeSpan.FromMilliseconds(250));
        animator.ResetAnimation();
        animator.AdvanceAnimation(TimeSpan.FromMilliseconds(250));

        Assert.Same(original, document.Picture);
    }


    /// <summary>
    /// A queued callback cannot reach a disposed animator's subscribers or dispose the viewer's SVG.
    /// </summary>
    [Fact]
    public void Dispose_DropsQueuedNotificationsAndBorrowsTheDocument()
    {
        using var document = LoadSvg(MovingRectangle);
        var posted = new Queue<Action>();
        var animator = new SvgAnimator(document, new Lock(), _ => { }, () => { })
        {
            PostFrameChange = posted.Enqueue,
        };
        animator.FrameChanged += (_, _) => Assert.Fail("The animator has been disposed.");
        animator.SeekToTime(TimeSpan.FromMilliseconds(250));
        var picture = document.Picture;

        animator.Dispose();
        Assert.Single(posted).Invoke();

        Assert.NotNull(picture);
        Assert.False(picture.IsDisposed());
        Assert.Same(picture, document.Picture);
        Assert.Null(animator.GetRenderedFrameBitmap(0));
    }


    /// <summary>
    /// Builds a standalone document without file or network dependencies.
    /// </summary>
    private static SKSvg LoadSvg(string markup)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(markup));
        var document = SvgCodec.LoadSvg(stream);
        Assert.NotNull(document.Picture);
        return document;
    }


    /// <summary>
    /// Checks the moving rectangle against two transparent points on the same row.
    /// </summary>
    private static void AssertPosition(SvgAnimator animator, int center)
    {
        using var image = animator.GetRenderedFrameBitmap(0);
        Assert.NotNull(image);
        using var pixels = SKBitmap.FromImage(image);
        Assert.Equal(SKColors.Red, pixels.GetPixel(center, 10));
        Assert.Equal(0, pixels.GetPixel((center + 20) % 100, 10).Alpha);
        Assert.Equal(0, pixels.GetPixel((center + 80) % 100, 10).Alpha);
    }
}

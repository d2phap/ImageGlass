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
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Animators;


public class AnimatorImplTests
{
    /// <summary>
    /// Delays of one GIF tick or less use the legacy 100 ms fallback.
    /// </summary>
    [Theory]
    [InlineData(-1, 100)]
    [InlineData(0, 100)]
    [InlineData(1, 100)]
    [InlineData(10, 100)]
    [InlineData(11, 11)]
    [InlineData(250, 250)]
    public void GetFrameDelay_NormalizesShortDurations(int duration, int delay)
    {
        using var animator = new ManualAnimator(duration);

        Assert.Equal(TimeSpan.FromMilliseconds(delay), animator.Delay(0));
    }


    /// <summary>
    /// Frame zero appears immediately and each frame owns its own delay.
    /// </summary>
    [Fact]
    public void Play_HoldsEachFrameForItsOwnDuration()
    {
        using var animator = new ManualAnimator(40, 120, 60) { Loops = 2 };
        Assert.False(animator.IsPlaying);
        animator.Tick(0);
        Assert.Empty(animator.Changes);

        animator.Play();
        animator.Play();
        Assert.True(animator.IsPlaying);
        Assert.Equal(1, animator.TimerStarts);
        var first = Assert.Single(animator.Changes);
        Assert.Equal((0u, 3u, 0u, 2u), (first.CurrentFrame, first.FrameCount, first.CurrentLoop, first.LoopCount));
        Assert.Equal(3, animator.Frames.Length);
        Assert.Equal(2u, animator.LoopCount);

        animator.Tick(39);
        Assert.Equal(0u, animator.CurrentFrame);
        animator.Tick(40);
        Assert.Equal(1u, animator.CurrentFrame);
        animator.Tick(159);
        Assert.Equal(1u, animator.CurrentFrame);
        animator.Tick(160);
        Assert.Equal(2u, animator.CurrentFrame);
        animator.Tick(220);
        Assert.Equal(1u, animator.CurrentLoop);
        Assert.Equal(0u, animator.CurrentFrame);
        Assert.Equal(1u, animator.Changes[^1].CurrentLoop);
        Assert.Equal([0u, 1u, 2u, 0u], animator.FrameNumbers);
    }


    /// <summary>
    /// The tracker advances during each hold and wraps only after the final delay.
    /// </summary>
    [Fact]
    public void FramePosition_FollowsTheClockAcrossUnequalDelays()
    {
        using var animator = new ManualAnimator(10, 200);
        animator.Play();
        animator.Tick(25);
        Assert.Equal(0.25, animator.FramePosition);
        animator.Tick(125);
        Assert.Equal(1.125, animator.FramePosition);
        animator.Tick(250);
        Assert.Equal(1.75, animator.FramePosition);
        animator.Tick(300);
        Assert.Equal(0, animator.FramePosition);
        Assert.Equal([0u, 1u, 0u], animator.FrameNumbers);
    }


    /// <summary>
    /// Moving within a paused frame changes its remaining time without decoding it again.
    /// </summary>
    [Fact]
    public void SeekToPosition_ResumesFromTheFractionUnderThePointer()
    {
        using var animator = new ManualAnimator(100, 200, 100);
        animator.Play();
        animator.Tick(25);
        animator.Pause();
        animator.Tick(300);
        Assert.Equal(0.25, animator.FramePosition);

        animator.SeekToPosition(1.25, 0);
        animator.SeekToPosition(1.75, 1);
        animator.Tick(700);
        Assert.Equal(1.75, animator.FramePosition);
        Assert.Equal([0u, 1u], animator.FrameNumbers);

        animator.Play();
        animator.Tick(749);
        Assert.Equal(1u, animator.CurrentFrame);
        animator.Tick(750);
        Assert.Equal(2, animator.FramePosition);
        Assert.Equal([0u, 1u, 2u], animator.FrameNumbers);
    }


    /// <summary>
    /// The right endpoint belongs to the last frame, including after a finite loop ends.
    /// </summary>
    [Fact]
    public void SeekToPosition_HandlesBothEndpointsAndCompletedPlayback()
    {
        using var animator = new ManualAnimator(100, 100) { Loops = 1 };
        animator.Play();
        animator.Tick(100);
        animator.Tick(200);
        Assert.Equal(2, animator.FramePosition);
        Assert.False(animator.IsPlaying);

        animator.SeekToPosition(2);
        Assert.Equal(1u, animator.CurrentFrame);
        Assert.Equal(2, animator.FramePosition);
        animator.SeekToPosition(0);
        Assert.Equal(0u, animator.CurrentFrame);
        Assert.Equal(0, animator.FramePosition);
    }


    /// <summary>
    /// Late ticks must preserve fractional progress toward the next deadline.
    /// </summary>
    [Fact]
    public void Tick_AccumulatesDeadlinesAcrossUnevenPolls()
    {
        using var animator = new ManualAnimator(42, 42, 41);
        animator.Play();

        for (var now = 16; now <= 3_008; now += 16) animator.Tick(now);

        Assert.Equal(24u, animator.CurrentLoop);
        Assert.Equal(0u, animator.CurrentFrame);
        Assert.Equal(73, animator.Changes.Count);
        Assert.True(animator.IsPlaying);
    }


    /// <summary>
    /// A short delay gets one draw per tick while a backlog can skip intermediate frames.
    /// </summary>
    [Theory]
    [InlineData(19, 0)]
    [InlineData(20, 1)]
    [InlineData(119, 1)]
    [InlineData(120, 2)]
    [InlineData(140, 3)]
    [InlineData(160, 4)]
    [InlineData(800, 4)]
    public void Tick_SkipsOnlyWhenPlaybackIsFarBehind(int now, uint landed)
    {
        using var animator = new ManualAnimator(20, 20, 20, 20, 20, 20);
        animator.Play();
        animator.Changes.Clear();

        animator.Tick(now);

        Assert.Equal(landed, animator.CurrentFrame);
        if (landed == 0) Assert.Empty(animator.Changes);
        else Assert.Equal(landed, Assert.Single(animator.Changes).CurrentFrame);
    }


    /// <summary>
    /// A limited decode budget must still leave room for at least one frame.
    /// </summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    public void Tick_HonorsTheRendererBudget(int budget, uint expected)
    {
        using var animator = new ManualAnimator(20, 20, 20, 20) { Budget = budget };
        animator.Play();

        animator.Tick(350);

        Assert.Equal(expected, animator.CurrentFrame);
        Assert.Equal([0u, expected], animator.FrameNumbers);
    }


    /// <summary>
    /// A stall exceeding the catch-up window resets the next deadline to the landed frame.
    /// </summary>
    [Fact]
    public void Tick_DropsExcessBacklogAfterAStall()
    {
        using var animator = new ManualAnimator(30, 20, 40);
        animator.Play();

        animator.Tick(5_000);
        Assert.Equal((1u, 1u), (animator.CurrentFrame, animator.CurrentLoop));
        animator.Tick(5_019);
        Assert.Equal(1u, animator.CurrentFrame);
        animator.Tick(5_020);
        Assert.Equal([0u, 1u, 2u], animator.FrameNumbers);
    }


    /// <summary>
    /// A finite animation holds the final frame until playback starts again.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Play_ReplaysCompletedLoopsFromFrameZero(int loops)
    {
        using var animator = new ManualAnimator(20, 30) { Loops = loops };
        var stopped = 0;
        animator.Stopped += (sender, e) =>
        {
            Assert.Same(animator, sender);
            Assert.Same(EventArgs.Empty, e);
            Assert.False(animator.IsPlaying);
            stopped++;
        };

        animator.Play();
        for (var i = 0; i < loops; i++)
        {
            animator.Tick(i * 50 + 20);
            Assert.Equal(0, stopped);
            animator.Tick((i + 1) * 50);
        }

        animator.Tick(1_000);
        Assert.Equal(1, stopped);
        Assert.Equal(1u, animator.CurrentFrame);
        Assert.Equal((uint)loops, animator.CurrentLoop);
        var last = animator.Changes[^1];
        Assert.Equal((1u, (uint)loops), (last.CurrentFrame, last.CurrentLoop));

        animator.Play();
        Assert.True(animator.IsPlaying);
        Assert.Equal((0u, 0u), (animator.CurrentFrame, animator.CurrentLoop));
        animator.Tick(1_019);
        Assert.Equal(0u, animator.CurrentFrame);
        animator.Tick(1_020);
        Assert.Equal(1u, animator.CurrentFrame);
    }


    /// <summary>
    /// The last finite loop ends even if a tick could advance past several more frames.
    /// </summary>
    [Fact]
    public void Tick_StopsAtTheFinalLoopDuringCatchUp()
    {
        using var animator = new ManualAnimator(20, 20) { Loops = 1 };
        animator.Play();
        animator.Tick(500);

        Assert.False(animator.IsPlaying);
        Assert.Equal(1u, animator.CurrentLoop);
        Assert.Equal([0u, 1u], animator.FrameNumbers);
    }


    /// <summary>
    /// Pausing does not consume the unexpired portion of the displayed frame.
    /// </summary>
    [Fact]
    public void Pause_PreservesTheRemainingFrameTime()
    {
        using var animator = new ManualAnimator(100, 40);
        animator.Pause();
        animator.Play();
        animator.Tick(60);
        animator.Pause();
        animator.Tick(200);
        animator.Pause();
        animator.Tick(300);
        Assert.False(animator.TimerRunning);
        Assert.Single(animator.Changes);

        animator.Play();
        Assert.True(animator.TimerRunning);
        animator.Tick(339);
        Assert.Single(animator.Changes);
        animator.Tick(340);
        Assert.Equal([0u, 1u], animator.FrameNumbers);
    }


    /// <summary>
    /// A seek during a long pause gives the target exactly one full delay on resume.
    /// </summary>
    [Fact]
    public void SeekToFrame_WhilePausedStartsANewDeadline()
    {
        using var animator = new ManualAnimator(20, 40, 60);
        animator.Play();
        animator.Tick(10);
        animator.Pause();
        animator.Tick(500);
        animator.SeekToFrame(1);
        Assert.Equal(1u, animator.CurrentFrame);
        Assert.False(animator.IsPlaying);

        animator.Tick(800);
        animator.Play();
        animator.Tick(839);
        Assert.Equal(1u, animator.CurrentFrame);
        animator.Tick(840);
        Assert.Equal([0u, 1u, 2u], animator.FrameNumbers);
    }


    /// <summary>
    /// Seeking before playback suppresses the automatic first frame and ignores invalid indexes.
    /// </summary>
    [Fact]
    public void SeekToFrame_PreservesAValidInitialSelection()
    {
        using var animator = new ManualAnimator(50, 60, 70);
        animator.SeekToFrame(-1);
        animator.SeekToFrame(3);
        Assert.Empty(animator.Changes);
        animator.SeekToFrame(2);
        animator.Play();

        Assert.Equal(2u, Assert.Single(animator.Changes).CurrentFrame);
        animator.Tick(69);
        Assert.Equal(2u, animator.CurrentFrame);
        animator.Tick(70);
        Assert.Equal(0u, animator.CurrentFrame);
        Assert.Equal(1u, animator.CurrentLoop);
    }


    /// <summary>
    /// Restarting from pause resets both the loop counter and the frame deadline.
    /// </summary>
    [Fact]
    public void Restart_RewindsAndResumesPlayback()
    {
        using var animator = new ManualAnimator(25, 50);
        animator.Play();
        animator.Tick(25);
        animator.Tick(75);
        animator.Tick(100);
        animator.Pause();
        animator.Tick(900);

        animator.Restart();

        Assert.True(animator.IsPlaying);
        Assert.Equal((0u, 0u), (animator.CurrentFrame, animator.CurrentLoop));
        animator.Tick(924);
        Assert.Equal(0u, animator.CurrentFrame);
        animator.Tick(925);
        Assert.Equal(1u, animator.CurrentFrame);
    }


    /// <summary>
    /// An empty sequence has no first frame to publish or timer to run.
    /// </summary>
    [Fact]
    public void Play_LeavesAnEmptySequenceIdle()
    {
        using var animator = new ManualAnimator();
        animator.Play();
        animator.Tick(1_000);

        Assert.Empty(animator.Changes);
        Assert.False(animator.TimerRunning);
        Assert.False(animator.IsPlaying);
    }


    /// <summary>
    /// Late playback commands cannot restart a disposed timer.
    /// </summary>
    [Fact]
    public void Dispose_StopsPlaybackAndIgnoresLateCommands()
    {
        var animator = new ManualAnimator(20, 40);
        animator.Play();
        animator.Tick(20);
        animator.Dispose();
        animator.Dispose();

        Assert.False(animator.IsPlaying);
        Assert.False(animator.TimerRunning);
        Assert.Equal(0u, animator.CurrentFrame);
        animator.Play();
        animator.Restart();
        animator.SeekToFrame(0);
        animator.Tick(600);
        Assert.False(animator.TimerRunning);
        Assert.Equal([0u, 1u], animator.FrameNumbers);
    }


    private sealed class ManualAnimator(params int[] durations)
        : AnimatorImpl(durations.Select(ms => new SKCodecFrameInfo { Duration = ms }).ToArray())
    {
        public int Loops { init => _loopCount = value; }
        public int? Budget { get; init; }
        public bool TimerRunning { get; private set; }
        public int TimerStarts { get; private set; }
        public List<AnimatorFrameChangedEventArgs> Changes { get; } = [];
        public IEnumerable<uint> FrameNumbers => Changes.Select(change => change.CurrentFrame);

        private TimeSpan _now;
        internal override TimeSpan Elapsed => _now;
        protected override int MaxFramesPerTick => Budget ?? base.MaxFramesPerTick;


        /// <summary>
        /// Advances to an absolute timestamp without sleeping or pumping a dispatcher.
        /// </summary>
        public void Tick(int milliseconds)
        {
            _now = TimeSpan.FromMilliseconds(milliseconds);
            OnTimerTicked();
        }


        /// <summary>
        /// Exposes the normalized delay independently of loop handling.
        /// </summary>
        public TimeSpan Delay(int index) => GetFrameDelay(index);


        /// <summary>
        /// Records timer activation without starting background work.
        /// </summary>
        protected override void StartTimer()
        {
            TimerRunning = true;
            TimerStarts++;
        }


        /// <summary>
        /// Records when the playback clock is suspended.
        /// </summary>
        protected override void StopTimer() => TimerRunning = false;


        /// <summary>
        /// Captures the snapshots before UI dispatch.
        /// </summary>
        protected override void OnFrameChanged(AnimatorFrameChangedEventArgs e) => Changes.Add(e);


        /// <summary>
        /// The clock tests require no pixel data.
        /// </summary>
        public override SKImage? GetRenderedFrameBitmap(uint frameIndex) => null;
    }
}

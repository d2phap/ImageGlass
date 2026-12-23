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
along with this program.  If not, see <http://www.gnu.org/licenses/>.
*/
using Avalonia.Threading;
using ImageGlass.Common.Extensions;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace ImageGlass.Common.Photoing;

/// <summary>
/// A SkiaSharp-based animator that decodes and composites frames on demand.
/// Optimized for low memory usage by maintaining a single composite buffer
/// instead of caching all frames.
/// </summary>
public class SkiaAnimator : AnimatorImpl
{
    private const int MAX_CACHE_COUNT = 5;

    /// <summary>
    /// <c>SkCodec::kNoFrame</c>: no usable prior frame, so the codec rebuilds the chain itself.
    /// </summary>
    private const int NO_FRAME = -1;

    /// <summary>
    /// Decode time the catch-up steps of one tick may spend, in microseconds.
    /// </summary>
    private const int CATCH_UP_BUDGET_US = 8_000;

    /// <summary>
    /// Bounds on the timer poll interval, in milliseconds.
    /// </summary>
    private const int MIN_POLL_INTERVAL_MS = 2;
    private const int MAX_POLL_INTERVAL_MS = 16;

    private readonly SKCodec _codec;
    private readonly SKImage?[] _frameCache;
    private readonly Queue<uint> _cachedFramesQueue = new();
    private readonly Lock _syncLock = new();


    /// <summary>
    /// The canvas where frames are composed. 
    /// Keeps the current visual state of the animation.
    /// </summary>
    private SKBitmap? _compositeBitmap;

    private int _lastRenderedFrameIndex = -1;

    /// <summary>
    /// Rolling cost of one chained decode in microseconds; 0 until one has been measured.
    /// </summary>
    private int _chainedDecodeUs;
    private DispatcherTimer _timer;


    /// <summary>
    /// Initializes a new instance of the <see cref="SkiaAnimator"/> class.
    /// </summary>
    public SkiaAnimator(SKCodec? srcCodec, SKCodecFrameInfo[] frames) : base(frames)
    {
        _codec = srcCodec ?? throw new ArgumentNullException(nameof(srcCodec));
        _frameCache = new SKImage[frames.Length];


        // poll the base class clock; a fast animation needs a finer poll than a slow one
        _timer = new DispatcherTimer(DispatcherPriority.Render, Dispatcher.UIThread);
        _timer.Interval = TimeSpan.FromMilliseconds(GetPollIntervalMs(frames));
        _timer.Tick += Timer_Tick;
    }


    /// <summary>
    /// Picks the poll interval; a fixed 16 ms beats at 16 to 31 ms and caps playback near 48 FPS.
    /// </summary>
    internal static int GetPollIntervalMs(SKCodecFrameInfo[] frames)
    {
        var shortestDelayMs = int.MaxValue;
        foreach (var frame in frames)
        {
            if (frame.Duration > 0 && frame.Duration < shortestDelayMs) shortestDelayMs = frame.Duration;
        }

        if (shortestDelayMs == int.MaxValue) return MAX_POLL_INTERVAL_MS;

        return Math.Clamp(shortestDelayMs / 4, MIN_POLL_INTERVAL_MS, MAX_POLL_INTERVAL_MS);
    }


    /// <summary>
    /// <inheritdoc/>
    /// </summary>
    protected override void OnDisposing()
    {
        base.OnDisposing();

        lock (_syncLock)
        {
            StopTimer();
            _timer.Tick -= Timer_Tick;

            _compositeBitmap?.Dispose();
            _compositeBitmap = null;

            // Dispose caches
            for (int i = 0; i < _frameCache.Length; i++)
            {
                _frameCache[i]?.Dispose();
                _frameCache[i] = null;
            }
            _cachedFramesQueue.Clear();

            _codec.Dispose();
        }
    }


    /// <summary>
    /// <inheritdoc/> A skipped frame is still composed, so the budget bounds the skip.
    /// </summary>
    protected override int MaxFramesPerTick => GetFrameBudget(_chainedDecodeUs);


    /// <summary>
    /// Limits catch-up to the number of chained decodes that fit in the time budget.
    /// </summary>
    internal static int GetFrameBudget(int chainedDecodeUs)
    {
        if (chainedDecodeUs <= 0) return MAX_FRAMES_PER_TICK;

        return Math.Clamp(CATCH_UP_BUDGET_US / chainedDecodeUs, 1, MAX_FRAMES_PER_TICK);
    }


    /// <summary>
    /// Keeps high-bit-depth sources at native precision and uses BGRA for ordinary display frames.
    /// </summary>
    internal static SKImageInfo GetCompositeInfo(SKImageInfo source)
    {
        var colorType = SkiaCodec.IsHighBitDepthColorType(source.ColorType)
            ? source.ColorType
            : SKColorType.Bgra8888;

        return new SKImageInfo(source.Width, source.Height, colorType, SKAlphaType.Premul);
    }


    /// <summary>
    /// <inheritdoc/>
    /// </summary>
    protected override void StartTimer()
    {
        _timer.Start();
    }


    /// <summary>
    /// <inheritdoc/>
    /// </summary>
    protected override void StopTimer()
    {
        _timer.Stop();
    }


    private void Timer_Tick(object? sender, EventArgs e)
    {
        OnTimerTicked();
    }


    /// <summary>
    /// <inheritdoc/>
    /// </summary>
    public override SKImage? GetRenderedFrameBitmap(uint frameIndex)
    {
        lock (_syncLock)
        {
            // OnDisposing frees the codec before IsDisposed turns true
            if (IsDisposed || _codec.IsDisposed()) return null;
            if (frameIndex >= _frameCache.Length) return null;

            // 1. Return cached result if available
            var cached = _frameCache[frameIndex];
            if (!cached.IsDisposed()) return cached;

            // Clear stale entry (disposed externally by SKImageRef)
            _frameCache[frameIndex] = null;


            // 2. Initialize Composite Bitmap if needed (Lazy init)
            if (_compositeBitmap is null)
            {
                _compositeBitmap = new SKBitmap(GetCompositeInfo(_codec.Info));
                _lastRenderedFrameIndex = -1;
            }


            // 3. Compose the requested frame, walking any gap so every step stays chained.
            ComposeUpTo((int)frameIndex);
            if (_lastRenderedFrameIndex != frameIndex) return null;


            // 4. Return Snapshot
            // SKImage.FromBitmap creates a copy if the bitmap is mutable.
            // This copy is ESSENTIAL for thread safety, preventing the UI from reading 
            // the bitmap while the animator modifies it for the next frame.
            var frameImage = SKImage.FromBitmap(_compositeBitmap);
            _frameCache[frameIndex] = frameImage;


            // 5. Manage Cache: FIFO Eviction
            if (!_cachedFramesQueue.Contains(frameIndex))
            {
                _cachedFramesQueue.Enqueue(frameIndex);
            }

            while (_cachedFramesQueue.Count > MAX_CACHE_COUNT)
            {
                var evictedIndex = _cachedFramesQueue.Dequeue();

                // Ensure we don't dispose the one we just created (safety check)
                if (evictedIndex != frameIndex)
                {
                    _frameCache[evictedIndex]?.Dispose();
                    _frameCache[evictedIndex] = null;
                }
            }

            return frameImage;
        }
    }


    /// <summary>
    /// Replays any gap up to <paramref name="frameIndex"/> one chained frame at a time.
    /// </summary>
    private void ComposeUpTo(int frameIndex)
    {
        var from = _lastRenderedFrameIndex + 1;

        if (frameIndex > from && CanChainRange(from, frameIndex))
        {
            for (var i = from; i < frameIndex; i++)
            {
                RenderFrame(i);

                // a failed step leaves the buffer unusable, so hand the rest back to the codec
                if (_lastRenderedFrameIndex != i) break;
            }
        }

        RenderFrame(frameIndex);
    }


    /// <summary>
    /// Whether every frame in the range composes onto its immediate predecessor.
    /// </summary>
    private bool CanChainRange(int from, int to)
    {
        for (var i = from; i <= to; i++)
        {
            if (!_codec.GetFrameInfo(i, out var meta)) return false;
            if (meta.RequiredFrame < 0 || meta.RequiredFrame > i - 1) return false;
            if (!HasNoRestorePrevious(meta.RequiredFrame, i - 1)) return false;
        }

        return true;
    }


    /// <summary>
    /// Whether the skipped disposal in <paramref name="from"/>..<paramref name="to"/> is safe to skip.
    /// </summary>
    private bool HasNoRestorePrevious(int from, int to)
    {
        for (var i = from; i <= to; i++)
        {
            if (!_codec.GetFrameInfo(i, out var meta)) return false;
            if (meta.DisposalMethod == SKCodecAnimationDisposalMethod.RestorePrevious) return false;
        }

        return true;
    }


    /// <summary>
    /// Composes <paramref name="frameIndex"/> into <c>_compositeBitmap</c>.
    /// </summary>
    /// <remarks>
    /// The codec owns disposal and blending. Given a prior frame it applies that frame's disposal
    /// method and the current frame's blend itself, so doing either here corrupts the result.
    /// </remarks>
    private void RenderFrame(int frameIndex)
    {
        if (_compositeBitmap is null) return;
        if (frameIndex < 0 || frameIndex >= _frames.Length) return;

        var info = _compositeBitmap.Info;

        // ask the DECODING codec, not _frames: that array is built by a separate SKCodec whose
        // builder skips indexes it cannot read, which would shift every later entry
        var requiredFrame = _codec.GetFrameInfo(frameIndex, out var frameMeta)
            ? frameMeta.RequiredFrame
            : NO_FRAME;

        // the codec takes any prior frame at or after the required one, skipping the disposal between
        var canChainFromPrevious = frameIndex > 0
            && _lastRenderedFrameIndex == frameIndex - 1
            && requiredFrame >= 0
            && requiredFrame <= frameIndex - 1
            && HasNoRestorePrevious(requiredFrame, frameIndex - 1);

        var options = canChainFromPrevious
            ? new SKCodecOptions(frameIndex, frameIndex - 1)
            : new SKCodecOptions(frameIndex);

        // an independent decode paints only its own sub-rect, so the rest must start clear
        if (!canChainFromPrevious) _compositeBitmap.Erase(SKColors.Transparent);

        var frameInfo = new SKImageInfo(info.Width, info.Height, info.ColorType, info.AlphaType);
        var startedAt = Stopwatch.GetTimestamp();
        var result = _codec.GetPixels(frameInfo, _compositeBitmap.GetPixels(), _compositeBitmap.RowBytes, options);

        // a failed decode leaves the buffer in an unknown state, so the next frame must not chain onto it
        _lastRenderedFrameIndex = result == SKCodecResult.Success ? frameIndex : NO_FRAME;

        // only a chained decode measures what one catch-up step actually costs
        if (canChainFromPrevious && result == SKCodecResult.Success)
        {
            var costUs = (int)(Stopwatch.GetElapsedTime(startedAt).Ticks / TimeSpan.TicksPerMicrosecond);
            _chainedDecodeUs = _chainedDecodeUs <= 0 ? costUs : ((_chainedDecodeUs * 3) + costUs) / 4;
        }
    }


}

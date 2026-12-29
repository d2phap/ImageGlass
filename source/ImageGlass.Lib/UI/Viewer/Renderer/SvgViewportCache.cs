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
using ImageGlass.Common.Loggers;
using SkiaSharp;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace ImageGlass.UI.Viewer;


/// <summary>
/// Keeps the last detailed view of a slow static SVG while the next one renders.
/// </summary>
internal sealed class SvgViewportCache : IDisposable
{
    private const int REFINE_DELAY_MS = 100;

    // A single path can allocate hundreds of MB of temporary Skia storage.
    private static readonly SemaphoreSlim _rasterizer = new(1, 1);
    private static readonly SKSamplingOptions _sampling = new(SKFilterMode.Linear);
    private readonly Lock _lock = new();
    private readonly Action _invalidate;
    private readonly SKPicture _picture;
    private SKImage? _detail;
    private View _rendered;
    private View _requested;
    private long _due;
    private bool _running;
    private bool _disposed;


    internal SvgViewportCache(SKPicture picture, Action invalidate)
    {
        _invalidate = invalidate;

        // Keep native drawing commands alive if navigation disposes the document mid-render.
        using var recorder = new SKPictureRecorder();
        recorder.BeginRecording(picture.CullRect).DrawPicture(picture);
        _picture = recorder.EndRecording();
    }


    /// <summary>
    /// Draws the last raster at the current transform, filling uncovered areas from the fallback.
    /// </summary>
    internal void Draw(SKCanvas canvas, SKImage fallback, SKRect source, SKRect dest, float zoom)
    {
        if (source.IsEmpty || dest.IsEmpty || zoom <= 0) return;

        lock (_lock)
        {
            if (_disposed) return;

            var view = new View(source, zoom);
            if (_requested != view)
            {
                _requested = view;
                _due = Environment.TickCount64 + REFINE_DELAY_MS;
                if (!_running && !_rendered.Covers(view))
                {
                    _running = true;
                    _ = Task.Run(RenderAsync);
                }
            }

            var transform = ViewerControl.ComputeVectorTransform(source, dest);
            var area = transform.MapRect(_rendered.Source);
            canvas.Save();
            canvas.ClipRect(dest);

            if (_detail is not null && area.IntersectsWith(dest))
            {
                canvas.DrawImage(_detail, area, _sampling);
            }

            if (_detail is null || !area.Contains(dest))
            {
                // Never composite translucent detail over a second copy of the same shapes.
                if (_detail is not null) canvas.ClipRect(area, SKClipOperation.Difference);
                var bounds = _picture.CullRect;
                var scale = Math.Min(fallback.Width / bounds.Width, fallback.Height / bounds.Height);
                var pixels = SKRect.Create(source.Left * scale, source.Top * scale, source.Width * scale, source.Height * scale);
                canvas.DrawImage(fallback, pixels, dest, _sampling);
            }

            canvas.Restore();
        }
    }


    /// <summary>
    /// Coalesces viewport changes without holding a viewer lock during playback.
    /// </summary>
    private async Task RenderAsync()
    {
        while (true)
        {
            long delay;
            lock (_lock)
            {
                if (_disposed || _rendered.Covers(_requested))
                {
                    StopWorker();
                    return;
                }
                delay = _due - Environment.TickCount64;
            }

            if (delay > 0)
            {
                await Task.Delay((int)delay).ConfigureAwait(false);
                continue;
            }

            await _rasterizer.WaitAsync().ConfigureAwait(false);
            try
            {
                View request;
                lock (_lock)
                {
                    if (_disposed || _due > Environment.TickCount64 || _rendered.Covers(_requested)) continue;
                    request = _requested;
                }

                var region = request.Expand(_picture.CullRect);
                SKImage? image;
                try
                {
                    image = Rasterize(region);
                }
                catch (Exception ex)
                {
                    PhotoTrace.Mark("svg:viewport-error", detail: ex.Message);
                    image = null;
                }

                lock (_lock)
                {
                    if (_disposed || (request != _requested && !region.Covers(_requested)))
                    {
                        image?.Dispose();
                        continue;
                    }

                    StopWorker();
                    if (image is null) return;
                    _detail?.Dispose();
                    _detail = image;
                    _rendered = region;
                    if (PhotoTrace.Enabled) PhotoTrace.Mark("svg:viewport", detail: $"{image.Width}x{image.Height} @ {region.Zoom}");
                }

                _invalidate();
                return;
            }
            finally
            {
                _rasterizer.Release();
            }
        }
    }


    /// <summary>
    /// Replays the vector at device resolution into a transparent surface.
    /// </summary>
    private SKImage? Rasterize(View view)
    {
        var width = Math.Max(1, (int)MathF.Round(view.Source.Width * view.Zoom));
        var height = Math.Max(1, (int)MathF.Round(view.Source.Height * view.Zoom));
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
        if (surface is null) return null;

        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(view.Zoom);
        var bounds = _picture.CullRect;
        canvas.Translate(-bounds.Left - view.Source.Left, -bounds.Top - view.Source.Top);
        canvas.DrawPicture(_picture);
        return surface.Snapshot();
    }


    /// <summary>
    /// Releases the picture once the last native draw has returned.
    /// </summary>
    private void StopWorker()
    {
        _running = false;
        if (_disposed) _picture.Dispose();
    }


    /// <summary>
    /// Drops the cached image without waiting for an in-flight render.
    /// </summary>
    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _detail?.Dispose();
            _detail = null;
            if (!_running) _picture.Dispose();
        }
    }


    internal readonly record struct View(SKRect Source, float Zoom)
    {
        /// <summary>
        /// A pan inside the extra border can reuse detail at the same zoom.
        /// </summary>
        internal bool Covers(View view) => Zoom == view.Zoom && Source.Contains(view.Source);


        /// <summary>
        /// Adds a pan margin in device pixels and bounds the surface independently of document size.
        /// </summary>
        internal View Expand(SKRect bounds)
        {
            const int margin = 384;
            const int maxSide = 8192;
            const int maxPixels = 16 * 1024 * 1024;
            var width = MathF.Ceiling(Source.Width * Zoom);
            var height = MathF.Ceiling(Source.Height * Zoom);
            if (width > maxSide || height > maxSide || width * height > maxPixels)
            {
                // Reserve one row and column for rounding to whole pixels.
                var sideLimit = maxSide / Math.Max(Source.Width, Source.Height);
                var areaLimit = MathF.Sqrt((maxPixels - 2 * maxSide) / Source.Width / Source.Height);
                return new(Source, Math.Min(sideLimit, areaLimit));
            }

            var left = MathF.Min(margin, MathF.Floor(Source.Left * Zoom));
            var top = MathF.Min(margin, MathF.Floor(Source.Top * Zoom));
            width += left + Math.Clamp(MathF.Floor((bounds.Width - Source.Right) * Zoom), 0, margin);
            height += top + Math.Clamp(MathF.Floor((bounds.Height - Source.Bottom) * Zoom), 0, margin);
            if (width > maxSide || height > maxSide || width * height > maxPixels) return this;

            var x = Source.Left - left / Zoom;
            var y = Source.Top - top / Zoom;
            return new(SKRect.Create(x, y, width / Zoom, height / Zoom), Zoom);
        }
    }
}

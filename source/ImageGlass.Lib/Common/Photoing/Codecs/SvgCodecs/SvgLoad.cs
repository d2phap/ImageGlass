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
using ImageGlass.Common.Types;
using SkiaSharp;
using Svg.Skia;
using System;
using System.Diagnostics;
using System.Threading;

namespace ImageGlass.Common.Photoing;


/// <summary>
/// Shares a document only while the photo has overlapping SVG requests.
/// </summary>
internal sealed class SvgLoad(string filePath) : IDisposable
{
    private readonly bool _external = Core.Config.EnableSvgExternalResources;
    private readonly Lock _lifetime = new();
    private readonly Lock _render = new();
    private int _users = 1;
    private SKSvg? _document;
    private SkiaVectorSource? _vector;
    private SKImageRef.ImageLease? _fallback;


    /// <summary>
    /// Checks the source and resource policy before reusing a document.
    /// </summary>
    internal bool Matches(string path) => path == filePath && _external == Core.Config.EnableSvgExternalResources;


    /// <summary>
    /// Joins an active request without blocking the UI on parsing or rendering.
    /// </summary>
    internal static SvgLoad Acquire(string path, SvgLoad? active)
    {
        if (active is null || !active.Matches(path)) return new SvgLoad(path);

        lock (active._lifetime)
        {
            if (active._users == 0) return new SvgLoad(path);
            active._users++;
            return active;
        }
    }


    /// <summary>
    /// Checks for a concurrent viewer before preparing a full-size fallback.
    /// </summary>
    private bool HasOtherRequests()
    {
        lock (_lifetime)
        {
            return _users > 1;
        }
    }


    /// <summary>
    /// Reads the intrinsic bounds and animation state from the same document used for drawing.
    /// </summary>
    internal void ReadMetadata(PhotoMetadata meta)
    {
        lock (_render)
        {
            _document ??= SvgCodec.LoadSvg(filePath);
            if (_document.Picture is { } picture)
            {
                var size = SvgCodec.GetIntrinsicSize(picture);
                meta.OriginalWidth = meta.Width = (uint)size.Width;
                meta.OriginalHeight = meta.Height = (uint)size.Height;
            }

            meta.CanAnimate = _document.HasAnimations;
        }
    }


    /// <summary>
    /// Transfers the live document to the viewer and keeps its first frame available to the gallery.
    /// </summary>
    internal SkiaVectorSource? TakeVector()
    {
        lock (_render)
        {
            PrepareVector();
            var source = _vector;
            _vector = null;
            return source;
        }
    }


    /// <summary>
    /// Returns an independently owned thumbnail even when the fallback needs no resizing.
    /// </summary>
    internal SKImage? GetThumbnail(double size)
    {
        lock (_render)
        {
            if (_fallback is null)
            {
                if (!HasOtherRequests())
                {
                    _document ??= SvgCodec.LoadSvg(filePath);
                    return _document.Picture is { } picture
                        ? SvgCodec.RasterizeThumbnail(picture, (int)size) : null;
                }

                PrepareVector();
            }

            return ScaleFallback(_fallback?.Image, size);
        }
    }


    /// <summary>
    /// Gives the thumbnail cache its own pixels while the viewer retains the fallback.
    /// </summary>
    internal static SKImage? ScaleFallback(SKImage? image, double size)
        => SkiaCodec.ScaleDown(image, size) ?? SkiaCodec.CopyImage(image);


    /// <summary>
    /// Rasterizes the initial frame before an animator can change the picture.
    /// </summary>
    private void PrepareVector()
    {
        if (_vector is not null) return;

        _document ??= SvgCodec.LoadSvg(filePath);
        if (_document.Picture is not { } picture) return;

        var size = SvgCodec.GetIntrinsicSize(picture);
        PhotoTrace.Mark("svg:fallback", filePath);
        var start = Stopwatch.GetTimestamp();
        var fallback = SvgCodec.RasterizeThumbnail(picture, 1024);
        _vector = new SkiaVectorSource(_document, size, fallback)
        {
            FallbackRenderTime = Stopwatch.GetElapsedTime(start),
        };
        _document = null;
        _fallback?.Dispose();
        _fallback = _vector.FallbackRef?.Acquire();
    }


    /// <summary>
    /// Releases any unclaimed document and the gallery lease after the last request.
    /// </summary>
    public void Dispose()
    {
        lock (_lifetime)
        {
            if (--_users != 0) return;
        }

        _document?.Dispose();
        _document = null;
        _vector?.Dispose();
        _vector = null;
        _fallback?.Dispose();
        _fallback = null;
    }
}

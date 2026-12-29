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
using Avalonia.Controls;
using Avalonia.Threading;
using ImageGlass.Common.Extensions;
using ImageGlass.Common.Types;
using ImageGlass.UI.Viewer.Transitions;
using SkiaSharp;
using Svg.Skia;
using System;

namespace ImageGlass.UI.Viewer;

public partial class ViewerControl
{
    // the source image the mirror's own tile cache was built from; the cache holds it alive
    private SKImageRef? _mirrorTileSource;

    // the tile cache of the source, drawn from while both tile the same image; read by PhotoRenderer
    internal MipmapTileCache? _mirrorSharedTileCache;

    // an image the source did not tile yet, which the mirror tiles itself if it still does not on the next draw
    private SKImageRef? _pendingTileSource;

    // the vector document the mirror's viewport was computed for; read by PhotoRenderer
    internal SKSvg? _mirrorSvgDocument;
    internal SvgViewportCache? _mirrorSvgCache;

    // the mirror pans just enough to keep the reveal point this share of its shorter side inside its edges
    private const double REVEAL_MARGIN_RATIO = 0.1;

    // the pan eases this long as the reveal point shows up or goes away
    private const double REVEAL_EASE_MS = 200;

    // how far the mirror is panned past the source as last drawn, as a share of the photo on each axis
    private Vector _revealOffset;

    // an ease from this offset to the live one, done at 1, from which the pan follows the point exactly
    private Vector _revealEaseFrom;
    private double _revealEase = 1;
    private TimeSpan? _revealEaseStart;
    private bool _isRevealEasing;


    /// <summary>
    /// Occurs when what the viewer draws, or where it draws it, may have changed.
    /// </summary>
    internal event TEventHandler<ViewerControl, EventArgs>? RenderStateChanged;


    /// <summary>
    /// Occurs inside the viewer lock right before its photo unloads for another, with the transition it plays or <c>null</c>.
    /// </summary>
    internal event TEventHandler<ViewerControl, TransitionRequest?>? TransitionStarting;



    #region Public Properties

    /// <summary>
    /// Gets, sets the viewer whose photo this viewer shows; while set, this viewer is a mirror with its own viewport.
    /// </summary>
    public ViewerControl? MirrorSource
    {
        get => GetValue(MirrorSourceProperty);
        set => SetValue(MirrorSourceProperty, value);
    }
    public static readonly StyledProperty<ViewerControl?> MirrorSourceProperty =
        AvaloniaProperty.Register<ViewerControl, ViewerControl?>(nameof(MirrorSource));


    /// <summary>
    /// Gets, sets whether a mirror follows the zoom, pan and transforms of <see cref="MirrorSource"/>, else it fits the photo by its own <see cref="ZoomMode"/>.
    /// </summary>
    public bool EnableMirrorSync
    {
        get => GetValue(EnableMirrorSyncProperty);
        set => SetValue(EnableMirrorSyncProperty, value);
    }
    public static readonly StyledProperty<bool> EnableMirrorSyncProperty =
        AvaloniaProperty.Register<ViewerControl, bool>(nameof(EnableMirrorSync), true);


    /// <summary>
    /// Gets, sets the point a mirror pans to keep in view, where 0 to 1 spans the photo on each axis; <c>null</c> for none.
    /// </summary>
    internal Point? MirrorRevealPoint
    {
        get;
        set
        {
            if (field == value) return;

            var isToggled = field.HasValue != value.HasValue;
            field = value;

            // only redrawn when the view moves: eased as the point shows up or goes away, then followed exactly
            var mustPan = MustPanForReveal(value);
            if (!mustPan) return;

            if (isToggled) StartRevealEase();
            InvalidateVisual();
        }
    }

    #endregion // Public Properties



    #region Source Side

    /// <summary>
    /// Raises <see cref="RenderStateChanged"/>.
    /// </summary>
    private void OnRenderStateChanged()
    {
        RenderStateChanged?.Invoke(this, EventArgs.Empty);
    }


    /// <summary>
    /// Gets the image point in the middle of the viewport, in <see cref="BitmapSize"/> coordinates.
    /// </summary>
    internal Point GetViewportCenter()
    {
        var imageCenter = new Point(BitmapSize.Width / 2, BitmapSize.Height / 2);
        var zoomFactor = _zooming.Factor / Dpi;
        if (zoomFactor <= 0 || DestRect.IsEmpty) return imageCenter;

        var viewportCenter = DrawingArea.Center;
        var x = SrcRect.X + (viewportCenter.X - DestRect.X) / zoomFactor;
        var y = SrcRect.Y + (viewportCenter.Y - DestRect.Y) / zoomFactor;

        return new Point(
            Math.Clamp(x, 0, BitmapSize.Width),
            Math.Clamp(y, 0, BitmapSize.Height));
    }

    #endregion // Source Side



    #region Mirror Side

    /// <summary>
    /// Swaps the source the mirror listens to.
    /// </summary>
    private void OnMirrorSourceChanged(ViewerControl? oldSource, ViewerControl? newSource)
    {
        if (IsLoaded)
        {
            DetachMirrorSource(oldSource);
            AttachMirrorSource(newSource);
        }

        InvalidateVisual();
    }


    /// <summary>
    /// Starts redrawing whenever the source changes.
    /// </summary>
    private void AttachMirrorSource(ViewerControl? source)
    {
        if (source is null) return;

        source.RenderStateChanged -= MirrorSource_RenderStateChanged;
        source.RenderStateChanged += MirrorSource_RenderStateChanged;
        source.TransitionStarting -= MirrorSource_TransitionStarting;
        source.TransitionStarting += MirrorSource_TransitionStarting;
    }


    /// <summary>
    /// Stops listening to the source and drops what was built from it.
    /// </summary>
    private void DetachMirrorSource(ViewerControl? source)
    {
        source?.RenderStateChanged -= MirrorSource_RenderStateChanged;
        source?.TransitionStarting -= MirrorSource_TransitionStarting;

        // under the lock of that source, which the renderer read it with, not of a new one
        CompleteTransition(source?._lock ?? _lock);

        SetSharedTileCache(null);
        DisposeOwnTileCache();
        _pendingTileSource = null;
        _mirrorSvgCache?.Dispose();
        _mirrorSvgCache = null;
        _mirrorSvgDocument = null;
    }


    private void MirrorSource_RenderStateChanged(ViewerControl sender, EventArgs e)
    {
        // the viewport is taken from the source on render, so a redraw is the whole sync
        if (Dispatcher.UIThread.CheckAccess())
        {
            InvalidateVisual();
        }
        else
        {
            Dispatcher.UIThread.Post(InvalidateVisual, DispatcherPriority.Render);
        }
    }


    private void MirrorSource_TransitionStarting(ViewerControl sender, TransitionRequest? request)
    {
        // a copy, as only the request of the source tells the slideshow when its effect ended
        var ownRequest = request is null
            ? null
            : new TransitionRequest(request.Effect, request.DurationMs, request.Direction);

        BeginTransition(ownRequest);
    }


    /// <summary>
    /// Records the photo of <paramref name="source"/> as the mirror shows it now; <c>null</c> if there is nothing to transition from.
    /// </summary>
    private SKPicture? CaptureMirrorFrame(ViewerControl source)
    {
        // the last draw may have taken its viewport from an image the source replaced since
        SyncFromMirrorSource();

        lock (source._lock)
        {
            var hasImage = source._imgRender is not null || source._imgSource is not null;
            var hasVector = _mirrorSvgDocument is not null;
            if (!hasImage && !hasVector) return null;
            if (DrawingArea.Width < 1 || DrawingArea.Height < 1) return null;

            using var renderer = new PhotoRenderer(this, source, EnableMirrorSync);
            return renderer.RecordFrame();
        }
    }


    /// <summary>
    /// Takes the viewport from <see cref="MirrorSource"/>; runs right before each draw, so it always matches what is drawn.
    /// </summary>
    private void SyncFromMirrorSource()
    {
        var source = MirrorSource;
        if (source is null) return;

        DrawingArea = Bounds.Deflate(Padding);
        var showTransforms = EnableMirrorSync;


        // 1. snapshot what the source shows; the image is only read while the source cannot free it
        SKSvg? svgDocument;
        Size bitmapSize;
        lock (source._lock)
        {
            svgDocument = source.IsVectorSource() ? source._svgDocument : null;
            if (!ReferenceEquals(_mirrorSvgDocument, svgDocument))
            {
                _mirrorSvgCache?.Dispose();
                _mirrorSvgCache = svgDocument is not null && source._svgCache is not null
                    ? new SvgViewportCache(source._svgPicture!, InvalidateSvgViewport)
                    : null;
            }
            var drawnImage = showTransforms
                ? source._imgRender ?? source._imgSource
                : source._imgSource;
            var image = drawnImage?.Image;
            var hasImage = image is not null && !image.IsDisposed();

            if (svgDocument is not null)
            {
                bitmapSize = source.BitmapSize;
            }
            else if (hasImage)
            {
                bitmapSize = new Size(image!.Width, image.Height);
            }
            else
            {
                bitmapSize = new Size();
            }

            // vector and animated photos are never tiled
            var canTile = svgDocument is null && source._animator is null;
            UpdateMirrorTileCache(source, canTile ? drawnImage : null);
        }

        _mirrorSvgDocument = svgDocument;
        BitmapSize = bitmapSize;

        if (bitmapSize.IsEmpty || DrawingArea.IsEmpty)
        {
            CalculateDrawingRegion();
            return;
        }


        // 2. a preview is drawn over the footprint of the full image, same as in the source
        var (fullSize, previewScale) = source.GetZoomSource(bitmapSize);


        // 3. not following the source: fit the photo by the mirror's own zoom mode
        var canFollowSource = showTransforms && !source.DrawingArea.IsEmpty && !source.BitmapSize.IsEmpty;
        if (!canFollowSource)
        {
            var ownZoom = CalculateZoomFactor(ZoomMode, fullSize.Width, fullSize.Height);
            var imageCenter = new Point(bitmapSize.Width / 2, bitmapSize.Height / 2);

            SetMirrorViewport(ownZoom * previewScale, imageCenter, false);
            return;
        }


        // 4. following the source: an auto mode zooms on the mirror's own size, a manual zoom keeps its ratio to the fit zoom
        var sourceMode = source.ZoomMode;
        var isSourceZoomFixed = source.IsManualZoom || sourceMode == ZoomMode.LockZoom;
        double fullZoom;

        if (isSourceZoomFixed)
        {
            var sourceFullZoom = source.ZoomFactor / previewScale;
            var sourceFitZoom = source.CalculateZoomFactor(ZoomMode.ScaleToFit, fullSize.Width, fullSize.Height);
            var mirrorFitZoom = CalculateZoomFactor(ZoomMode.ScaleToFit, fullSize.Width, fullSize.Height);

            fullZoom = sourceFitZoom > 0
                ? sourceFullZoom * mirrorFitZoom / sourceFitZoom
                : mirrorFitZoom;
        }
        else
        {
            fullZoom = CalculateZoomFactor(sourceMode, fullSize.Width, fullSize.Height);
        }

        var sourceCenter = source.GetViewportCenter();
        SetMirrorViewport(fullZoom * previewScale, sourceCenter, isSourceZoomFixed);
    }


    /// <summary>
    /// Picks the tiles the mirror draws: those of the source when it tiles the same image, else its own; the caller holds the source lock.
    /// </summary>
    private void UpdateMirrorTileCache(ViewerControl source, SKImageRef? tileSource)
    {
        // 1. nothing to tile: no photo, or one too small to need tiles
        var needsTiles = MipmapTileCache.NeedsTiles(tileSource?.Image);
        if (!needsTiles)
        {
            SetSharedTileCache(null);
            DisposeOwnTileCache();
            _pendingTileSource = null;
            return;
        }


        // 2. one proxy, one set of tiles and of their GPU textures for both viewers
        var sourceCache = source._mipmapCache;
        var isSourceTilingIt = ReferenceEquals(sourceCache?.SourceRef, tileSource);
        if (isSourceTilingIt)
        {
            SetSharedTileCache(sourceCache);
            DisposeOwnTileCache();
            _pendingTileSource = null;
            return;
        }

        SetSharedTileCache(null);

        var hasOwnTiles = ReferenceEquals(_mirrorTileSource, tileSource);
        if (hasOwnTiles) return;


        // 3. the source tiles a new image right after its first draw, so give it a moment rather than tile twice
        var isFirstSeen = !ReferenceEquals(_pendingTileSource, tileSource);
        if (isFirstSeen)
        {
            DisposeOwnTileCache();
            _pendingTileSource = tileSource;
            Dispatcher.UIThread.Post(InvalidateVisual, DispatcherPriority.Background);
            return;
        }


        // 4. its own tiles, e.g. of the decoded image while the source shows a rotated one, or is minimized
        _pendingTileSource = null;
        _mirrorTileSource = tileSource;
        _mipmapCache = MipmapTileCache.Create(tileSource, InvalidateVisual);
    }


    /// <summary>
    /// Starts or stops drawing from the tile cache of the source.
    /// </summary>
    private void SetSharedTileCache(MipmapTileCache? cache)
    {
        var isSameCache = ReferenceEquals(_mirrorSharedTileCache, cache);
        if (isSameCache) return;

        // the source disposes its cache by itself; a disposed one just ignores this
        _mirrorSharedTileCache?.RemoveViewer();
        cache?.AddViewer();
        _mirrorSharedTileCache = cache;
    }


    /// <summary>
    /// Disposes the tile cache the mirror built for itself.
    /// </summary>
    private void DisposeOwnTileCache()
    {
        _mipmapCache?.Dispose();
        _mipmapCache = null;
        _mirrorTileSource = null;
    }


    /// <summary>
    /// Zooms to <paramref name="factor"/> with <paramref name="imageCenter"/> in the middle of the viewport.
    /// </summary>
    private void SetMirrorViewport(double factor, Point imageCenter, bool isManualZoom)
    {
        var isValidFactor = double.IsFinite(factor) && factor > 0;
        if (isValidFactor)
        {
            _zooming.Factor = Math.Clamp(factor, MinZoom, MaxZoom);
        }

        // no anchor: the region is placed by the pan state below
        _zooming.OldFactor = _zooming.Factor;
        _zooming.ZoomedPoint = new();
        _zooming.IsManual = isManualZoom;

        // CalculateDrawingRegion centers an axis that fits, and keeps an overflowing one inside the photo
        var zoomFactor = _zooming.Factor / Dpi;
        var viewport = DrawingArea.Size / zoomFactor;
        var center = GetRevealedCenter(imageCenter, viewport);
        _logicalSrcPoint = new Point(
            center.X - viewport.Width / 2,
            center.Y - viewport.Height / 2);

        CalculateDrawingRegion();
    }

    #endregion // Mirror Side



    #region Reveal Pan

    /// <summary>
    /// Gets <paramref name="center"/> moved just enough for a viewport of <paramref name="viewport"/> to show <see cref="MirrorRevealPoint"/>.
    /// </summary>
    private Point GetRevealedCenter(Point center, Size viewport)
    {
        // 1. the center as drawn, as CalculateDrawingRegion keeps the viewport inside the photo
        var bitmapSize = BitmapSize;
        var drawnCenter = new Point(
            GetDrawnCenter(center.X, viewport.Width, bitmapSize.Width),
            GetDrawnCenter(center.Y, viewport.Height, bitmapSize.Height));


        // 2. eased toward the pan that shows the point
        var targetOffset = MirrorRevealPoint is { } point
            ? GetRevealOffset(drawnCenter, viewport, point)
            : new Vector();
        _revealOffset = _revealEaseFrom + (targetOffset - _revealEaseFrom) * _revealEase;

        return new Point(
            drawnCenter.X + _revealOffset.X * bitmapSize.Width,
            drawnCenter.Y + _revealOffset.Y * bitmapSize.Height);
    }


    /// <summary>
    /// Gets the least pan of a viewport of <paramref name="viewport"/> around <paramref name="center"/> that shows <paramref name="relativePoint"/> inside its margins.
    /// </summary>
    private Vector GetRevealOffset(Point center, Size viewport, Point relativePoint)
    {
        var bitmapSize = BitmapSize;
        var margin = Math.Min(viewport.Width, viewport.Height) * REVEAL_MARGIN_RATIO;
        var shiftX = GetRevealShift(center.X, viewport.Width, bitmapSize.Width, relativePoint.X * bitmapSize.Width, margin);
        var shiftY = GetRevealShift(center.Y, viewport.Height, bitmapSize.Height, relativePoint.Y * bitmapSize.Height, margin);

        // as a share of the photo, so it holds when the full image replaces its preview
        return new Vector(shiftX / bitmapSize.Width, shiftY / bitmapSize.Height);
    }


    /// <summary>
    /// Checks whether the view must move for <paramref name="relativePoint"/>: it is panned past the source, or the point is out of view.
    /// </summary>
    private bool MustPanForReveal(Point? relativePoint)
    {
        // a pan past the source shrinks or grows as the point moves
        var isPanned = _revealOffset != default;
        if (isPanned) return true;
        if (relativePoint is not { } point) return false;

        var zoomFactor = _zooming.Factor / Dpi;
        var hasView = zoomFactor > 0 && !BitmapSize.IsEmpty && !DrawingArea.IsEmpty;
        if (!hasView) return false;

        var viewport = DrawingArea.Size / zoomFactor;
        var offset = GetRevealOffset(SrcRect.Center, viewport, point);

        return offset != default;
    }


    /// <summary>
    /// Gets the center of a viewport of <paramref name="viewportLength"/> around <paramref name="center"/> once kept inside an image of <paramref name="imageLength"/>, on one axis.
    /// </summary>
    private static double GetDrawnCenter(double center, double viewportLength, double imageLength)
    {
        // the whole axis is in view, and centered
        var maxStart = imageLength - viewportLength;
        if (maxStart <= 0) return imageLength / 2;

        var start = Math.Clamp(center - viewportLength / 2, 0, maxStart);
        return start + viewportLength / 2;
    }


    /// <summary>
    /// Gets the least pan of a viewport around <paramref name="center"/> that puts <paramref name="point"/> at least <paramref name="margin"/> inside it, on one axis.
    /// </summary>
    private static double GetRevealShift(double center, double viewportLength, double imageLength, double point, double margin)
    {
        // the whole axis is in view, so there is nowhere to pan
        var maxStart = imageLength - viewportLength;
        if (maxStart <= 0) return 0;

        // the starts that keep the point inside the margins, then those that keep the viewport inside the photo
        var start = center - viewportLength / 2;
        var revealedStart = Math.Clamp(start, point + margin - viewportLength, point - margin);
        revealedStart = Math.Clamp(revealedStart, 0, maxStart);

        return revealedStart - start;
    }


    /// <summary>
    /// Eases the pan from where it is drawn to where <see cref="MirrorRevealPoint"/> wants it.
    /// </summary>
    private void StartRevealEase()
    {
        _revealEaseFrom = _revealOffset;
        _revealEase = 0;
        _revealEaseStart = null;
        if (_isRevealEasing) return;

        // off screen there is nothing to see move, so it lands at once
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null)
        {
            _revealEase = 1;
            return;
        }

        _isRevealEasing = true;
        topLevel.RequestAnimationFrame(OnRevealEaseFrame);
    }


    private void OnRevealEaseFrame(TimeSpan time)
    {
        _revealEaseStart ??= time;

        var progress = Math.Clamp((time - _revealEaseStart.Value).TotalMilliseconds / REVEAL_EASE_MS, 0, 1);
        _revealEase = 1 - Math.Pow(1 - progress, 3);
        InvalidateVisual();

        // on to the next frame until it lands
        var isLanded = progress >= 1;
        if (isLanded)
        {
            _isRevealEasing = false;
            return;
        }

        // taken off screen while easing, so it lands at once
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null)
        {
            _revealEase = 1;
            _isRevealEasing = false;
            return;
        }

        topLevel.RequestAnimationFrame(OnRevealEaseFrame);
    }

    #endregion // Reveal Pan

}

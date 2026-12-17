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
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.VisualTree;
using ImageGlass.Common;
using ImageGlass.Common.ServiceProviders;
using ImageGlass.Common.Types;
using ImageGlass.UI.Viewer.ZoomAndPan;
using System;

namespace ImageGlass.UI.Viewer;

public partial class ViewerControl
{
    /// <summary>
    /// Tracks the action selected by the first movement of a touchpad gesture.
    /// </summary>
    private enum TouchpadScroll
    {
        None,
        Started,
        Pan,
        Zoom,
    }


    private IDisposable? _nativePinch;
    private TouchpadScroll _touchpadScroll;
    private TouchpadScroll _momentumScroll;
    private readonly PhPinchGestureRecognizer _pinchGesture = new()
    {
        CanHorizontallyScroll = true,
        CanVerticallyScroll = true,
        IsScrollInertiaEnabled = true,
    };


    /// <summary>
    /// Registers touch gestures.
    /// </summary>
    private void RegisterTouchGestures()
    {
        // touch screen gestures
        _pinchGesture.Pinch += OnTouchPinched; // pinch gesture

        // panning
        ScrollGesture += ViewerControl_ScrollGesture; // panning
        ScrollGestureEnded += ViewerControl_ScrollGestureEnded;

        // touchpad gestures
        if (IsInteractive && TopLevel.GetTopLevel(this)?.TryGetPlatformHandle() is { } handle)
        {
            _nativePinch = Core.ShellProvider?.WatchTouchpadPinch(handle, OnNativeTouchpadPinch);
        }

        PointerTouchPadGestureMagnify += ViewerControl_PointerTouchPadGestureMagnify; // pinch
        PointerTouchPadWheelGestureStarted += ViewerControl_PointerTouchPadWheelGestureStarted;
        PointerTouchPadWheelGestureEnded += ViewerControl_PointerTouchPadWheelGestureEnded;
    }


    /// <summary>
    /// Removes the touch gestures.
    /// </summary>
    private void UnregisterTouchGestures()
    {
        // touch screen gestures
        _pinchGesture.Pinch -= OnTouchPinched; // pinch

        // panning
        ScrollGesture -= ViewerControl_ScrollGesture;
        ScrollGestureEnded -= ViewerControl_ScrollGestureEnded;

        // touchpad gestures
        _nativePinch?.Dispose();
        _nativePinch = null;
        PointerTouchPadGestureMagnify -= ViewerControl_PointerTouchPadGestureMagnify; // pinch
        PointerTouchPadWheelGestureStarted -= ViewerControl_PointerTouchPadWheelGestureStarted;
        PointerTouchPadWheelGestureEnded -= ViewerControl_PointerTouchPadWheelGestureEnded;
        _touchpadScroll = TouchpadScroll.None;
        _momentumScroll = TouchpadScroll.None;
    }


    /// <summary>
    /// Handles panning event for touch screen.
    /// </summary>
    private void ViewerControl_ScrollGesture(object? sender, ScrollGestureEventArgs e)
    {
        var args = (ScrollGestureEventArgs)e;

        if (EnableSelection && CurrentSelectionAction != SelectionAction.None)
        {
            // TODO:
            // OnSelectionUpdating(position);
        }
        else
        {
            if (!_enablePanningVelocity) args.ShouldEndScrollGesture = true;

            // perform panning (touch path skips the RunApiAsync lock gate, so honor the pan lock)
            if (!FeatureManager.IsPanLocked()) _ = PanTo(args.Delta.X, args.Delta.Y, null);
        }

        e.Handled = true;
    }


    private void ViewerControl_ScrollGestureEnded(object? sender, ScrollGestureEndedEventArgs e)
    {
        _enablePanningVelocity = true;
    }


    /// <summary>
    /// Handles pinch event for touch screen.
    /// </summary>
    private void OnTouchPinched(object? sender, PhPinchEventArgs e)
    {
        // 1. normalize expansion value to delta
        var delta = e.Expansion * ZoomInfo.MAX_ZOOM_SPEED;


        // 2. check if the manipulation is a pinch gesture
        var isPintching = delta != 0;
        if (!isPintching) return;


        // 3. perform panning (honor the pan lock; this touch path skips the RunApiAsync gate)
        if (!FeatureManager.IsPanLocked())
            PanTo(-e.Translation.X, -e.Translation.Y, e.Position, !isPintching);


        // 4. perform zooming for Pinch gesture
        if (isPintching && !FeatureManager.IsZoomLocked())
        {
            _ = ZoomByDeltaToPoint(delta, e.Position);
        }

        e.Handled = true;
    }


    /// <summary>
    /// Resets the wheel step and waits for the first scroll delta to determine the gesture.
    /// </summary>
    private void ViewerControl_PointerTouchPadWheelGestureStarted(object? sender, PointerTouchPadWheelGestureStartedEventArgs e)
    {
        // Some platforms start a separate gesture for the momentum phase.
        _touchpadScroll = e.IsInertial && _momentumScroll != TouchpadScroll.None
            ? _momentumScroll
            : TouchpadScroll.Started;
        _momentumScroll = TouchpadScroll.None;
        _wheelRemainder = 0;
    }


    /// <summary>
    /// Clears the selected action when the touchpad gesture ends or is canceled.
    /// </summary>
    private void ViewerControl_PointerTouchPadWheelGestureEnded(object? sender, PointerTouchPadWheelGestureEndedEventArgs e)
    {
        _momentumScroll = e.IsCanceled || e.IsInertial ? TouchpadScroll.None : _touchpadScroll;
        _touchpadScroll = TouchpadScroll.None;
    }


    private static bool IsX11DeviceScroll(PointerWheelEventArgs e)
        => e.PlatformDeltaInfo is { Format: "X11", Unit: PointerWheelPlatformDeltaUnit.DeviceUnits };


    /// <summary>
    /// Pans on horizontal swipes and zooms on vertical swipes. Returns <c>false</c> for mouse wheel input.
    /// </summary>
    private bool TryHandleTouchpadScroll(PointerWheelEventArgs e, Point position)
    {
        var delta = e.Delta;
        var isHorizontal = Math.Abs(delta.X) > Math.Abs(delta.Y) * 1.5;

        // Keep the same action through diagonal movement when the platform reports gesture boundaries.
        if (_touchpadScroll == TouchpadScroll.Started)
        {
            _touchpadScroll = isHorizontal ? TouchpadScroll.Pan : TouchpadScroll.Zoom;
        }

        if (_touchpadScroll == TouchpadScroll.Pan
            || (_touchpadScroll == TouchpadScroll.None && isHorizontal))
        {
            if (!FeatureManager.IsPanLocked())
            {
                _ = PanTo(delta.X * -50, delta.Y * -50, position);
            }

            return true;
        }


        if (e.PlatformDeltaInfo.Format == KnownPointerWheelPlatformDeltaFormats.Win32
            && e.PlatformDeltaInfo.Unit == PointerWheelPlatformDeltaUnit.Value120)
        {
            // Windows sends a pinch as Ctrl+wheel, so check the device before dispatching shortcuts.
            var isTouchpad = Core.ShellProvider?.IsTouchpadScroll()
                ?? (e.KeyModifiers == KeyModifiers.None && delta.Y != Math.Truncate(delta.Y));

            if (!isTouchpad) return e.IsInertial;

            if (!FeatureManager.IsZoomLocked())
            {
                _ = ZoomByDeltaToPoint(delta.Y * 70, position);
            }

            return true;
        }

        if (_touchpadScroll == TouchpadScroll.None)
        {
            var isContinuous = e.PlatformDeltaInfo.Unit switch
            {
                PointerWheelPlatformDeltaUnit.Pixels => true,
                PointerWheelPlatformDeltaUnit.Lines => false,
                PointerWheelPlatformDeltaUnit.Detents => false,
                PointerWheelPlatformDeltaUnit.Value120 => false,
                PointerWheelPlatformDeltaUnit.Pages => false,

                // XInput2 can deliver the same scroll as fractional or whole
                // notches. Route both through the configured wheel action.
                PointerWheelPlatformDeltaUnit.DeviceUnits when IsX11DeviceScroll(e) => false,

                // Older event sources do not identify the device.
                _ => delta.Y != Math.Truncate(delta.Y),
            };

            // Never dispatch momentum to a discrete mouse action such as browsing.
            if (!isContinuous) return e.IsInertial;
        }

        if (!FeatureManager.IsZoomLocked())
        {
            ZoomByScrollDistance(delta.Y, position);
        }

        return true;
    }


    private void OnNativeTouchpadPinch(Point pixels, double ratio)
    {
        if (!IsInteractive || !IsEffectivelyEnabled || FeatureManager.IsZoomLocked()) return;
        if (TopLevel.GetTopLevel(this) is not { } window) return;

        // A touchscreen contact can clear IsPointerOver until the mouse moves again.
        var point = pixels / window.RenderScaling;
        if (window.InputHitTest(point) is not Visual hit || (hit != this && !this.IsVisualAncestorOf(hit))) return;

        var position = window.TranslatePoint(point, this);
        if (position is null) return;

        // Convert a multiplicative scale to the symmetric steps used by smooth zoom.
        var step = ratio >= 1 ? ratio - 1 : 1 - 1 / ratio;
        ZoomByDeltaToPoint(step * ZoomInfo.MAX_ZOOM_SPEED, position);
    }


    /// <summary>
    /// Handles pinch event for touchpad.
    /// </summary>
    private void ViewerControl_PointerTouchPadGestureMagnify(object? sender, PointerDeltaEventArgs e)
    {
        var position = e.GetPosition(this);
        var delta = e.Delta.X;

        // macOS touchpad pinch gestures report a much smaller delta compared to Windows/Linux,
        // so we need to scale it up for better responsiveness
        if (BHelper.OS == OSType.Mac)
        {
            delta *= 1000;
        }

        // touchpad pinch skips the RunApiAsync lock gate, so honor the zoom lock here
        if (!FeatureManager.IsZoomLocked()) ZoomByDeltaToPoint(delta, position);
        e.Handled = true;
    }




}

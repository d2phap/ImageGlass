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
using Avalonia.Interactivity;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using ImageGlass.Common;
using ImageGlass.Common.Extensions;
using ImageGlass.Common.Photoing;
using ImageGlass.Common.ServiceProviders;
using ImageGlass.Common.Types;
using ImageGlass.Common.Windows;
using ImageGlass.UI.Viewer;
using ImageGlass.Win32.Common;
using ImageGlass.Win32.Common.ServiceProviders;
using System;
using System.Threading.Tasks;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace ImageGlass.Win32.Windows;

public partial class MainWindow32 : MainWindow
{
    private IDisposable? _revealTimeout;
    private bool _fullscreenStartup;
    private PixelPoint? _pendingFitPosition;

    public override bool UseCustomBackdrop => true; // use Win32 API for the backdrop


    /// <summary>
    /// Reveals the startup window with its first image already painted.
    /// </summary>
    public override void Show()
    {
        var expectsPhoto = !string.IsNullOrEmpty(Core.InputImagePathFromArgs)
            || Core.Config.EnableWelcomeImage
            || (Core.Config.EnableLastSeenImage && !string.IsNullOrEmpty(Core.Config.LastSeenImagePath));
        if (!IsVisible && Viewer.Photo is null && expectsPhoto)
        {
            // Avalonia can only switch to fullscreen on a visible HWND.
            _fullscreenStartup = Core.Config.EnableFullScreen;
            if (_fullscreenStartup) Win32WindowApi.SetCloaked(Handle, true);
            else Win32Properties.AddWndProcHookCallback(this, DeferFirstShow);
            Viewer.PhotoLoading += Viewer_PhotoLoading;

            // Slow files and empty folders still need a usable window.
            _revealTimeout = DispatcherTimer.RunOnce(RevealWindow, TimeSpan.FromMilliseconds(500));
        }

        base.Show();
    }


    /// <summary>
    /// Lets Avalonia render without starting the native opening animation.
    /// </summary>
    private unsafe nint DeferFirstShow(nint hwnd, uint msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == PInvoke.WM_WINDOWPOSCHANGING)
        {
            var pos = (WINDOWPOS*)lParam;
            pos->flags &= ~SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW;
        }
        return 0;
    }


    /// <summary>
    /// Waits for the first drawable preview, full image or error to reach the compositor.
    /// </summary>
    private async void Viewer_PhotoLoading(ViewerControl sender, PhotoLoadingEventArgs e)
    {
        if (e.State == PhotoState.Preview && sender.BitmapSize.IsEmpty && e.Photo.Error is null) return;
        Viewer.PhotoLoading -= Viewer_PhotoLoading;

        var compositor = ElementComposition.GetElementVisual(sender)?.Compositor;
        try
        {
            if (compositor is not null)
            {
                var resizing = Core.Config.EnableWindowFit && (Width != ClientSize.Width || Height != ClientSize.Height);
                await compositor.RequestCompositionBatchCommitAsync().Rendered;

                // Windows can still show the old surface as the native frame expands.
                if (resizing && _revealTimeout is not null)
                {
                    await compositor.RequestCompositionBatchCommitAsync().Processed;
                }
            }
        }
        finally
        {
            RevealWindow();
        }
    }


    /// <summary>
    /// Removes the startup hook before Windows shows or closes the window.
    /// </summary>
    private void EndStartup()
    {
        _revealTimeout?.Dispose();
        _revealTimeout = null;
        Viewer.PhotoLoading -= Viewer_PhotoLoading;
        if (_fullscreenStartup) Win32WindowApi.SetCloaked(Handle, false);
        else Win32Properties.RemoveWndProcHookCallback(this, DeferFirstShow);
    }


    /// <summary>
    /// Starts the native show animation with the first image in place.
    /// </summary>
    private void RevealWindow()
    {
        if (_revealTimeout is null) return;
        EndStartup();
        var hwnd = new HWND(Handle);
        if (!PInvoke.IsWindowVisible(hwnd))
        {
            PInvoke.ShowWindow(hwnd, ShowActivated ? SHOW_WINDOW_CMD.SW_SHOW : SHOW_WINDOW_CMD.SW_SHOWNA);
            if (ShowActivated) PInvoke.SetForegroundWindow(hwnd);
        }
    }


    /// <summary>
    /// Keeps the previous surface visible until the larger client area is painted.
    /// </summary>
    protected override async void SetWindowFitBounds(PixelPoint position, Size size, bool resetZoomMode)
    {
        if (IsFrameless && Core.Config.EnableCenterWindowFit)
        {
            // Window Fit centers the client, but Position includes the invisible resize border.
            position -= this.PointToScreen(default) - Position;
        }

        if (_pendingFitPosition is not null)
        {
            _pendingFitPosition = position;
            Width = size.Width;
            Height = size.Height;
            return;
        }

        var compositor = ElementComposition.GetElementVisual(this)?.Compositor;
        if (!resetZoomMode || _revealTimeout is not null || compositor is null
            || size.Width <= ClientSize.Width || !IsVisible || WindowState != WindowState.Normal
            || !Win32WindowApi.ClipToCurrentSize(Handle))
        {
            base.SetWindowFitBounds(position, size, resetZoomMode);
            return;
        }

        _pendingFitPosition = position;
        try
        {
            // DWM draws Mica outside the clipped region until the new surface arrives.
            Win32WindowApi.SetWindowBackdrop(Handle, SystemBackdropType.None);
            Width = size.Width;
            Height = size.Height;
            UpdateLayout();

            // Overlap the DWM present with Avalonia's render instead of waiting another frame.
            var frame = compositor.RequestCompositionBatchCommitAsync();
            await frame.Processed;
            var presented = Task.Run(static () => PInvoke.DwmFlush());
            await frame.Rendered;
            await presented;
        }
        finally
        {
            FinishWindowFit();
        }
    }


    /// <summary>
    /// Restores the full window region and the current backdrop together.
    /// </summary>
    private void FinishWindowFit()
    {
        if (_pendingFitPosition is not { } position) return;
        _pendingFitPosition = null;

        PInvoke.SetWindowRgn(new HWND(Handle), default, false);
        if (WindowState == WindowState.Normal) Position = position;
        Win32WindowApi.SetWindowBackdrop(Handle, GetBackdropType(BackdropStyle));
    }


    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);

        // initialize Windows color profile service
        Core.ColorProfileProvider = new Win32ColorProfileProvider();
        Core.ColorProfileProvider.Changed += ColorProfileProvider_Changed;
        Core.ColorProfileProvider.Initialize(this);
    }


    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_revealTimeout is not null) EndStartup();
        FinishWindowFit();
        base.OnClosing(e);

        Core.ColorProfileProvider?.Changed -= ColorProfileProvider_Changed;
    }


    protected override void OnIgBackdropStyleChanged(BackdropStyle style)
    {
        // check if we can apply window backdrop
        _canUseBackdrop = !BHelper.IsWindows10 && style != BackdropStyle.None;

        UpdateBackground(true);

        if (_pendingFitPosition is null) Win32WindowApi.SetWindowBackdrop(Handle, GetBackdropType(style));
    }


    /// <summary>
    /// Maps the configured backdrop to its native Windows type.
    /// </summary>
    private static SystemBackdropType GetBackdropType(BackdropStyle style)
    {
        return style switch
        {
            BackdropStyle.Mica => SystemBackdropType.Mica,
            BackdropStyle.MicaAlt => SystemBackdropType.MicaAlt,
            BackdropStyle.Acrylic => SystemBackdropType.Acrylic,
            BackdropStyle.None => SystemBackdropType.Auto,
            _ => SystemBackdropType.Auto,
        };
    }


    protected override void OnIgTitleBarIconVisibilityChanged(bool show)
    {
        Win32WindowApi.SetTitleBarIconVisible(Handle, show);
    }


    private void ColorProfileProvider_Changed(IWindowColorProfileProvider sender, ColorProfileChangedEventArgs e)
    {
        // Update the profile for later loads only. Re-decoding the on-screen photo here would
        // flash the viewer every time the window is dragged to another monitor.
        if (Core.Config.ColorProfile == nameof(ColorProfileOption.CurrentMonitorProfile))
        {
            Core.UpdateDestColorProfile(requiresPhotoReload: false);
        }
    }




}

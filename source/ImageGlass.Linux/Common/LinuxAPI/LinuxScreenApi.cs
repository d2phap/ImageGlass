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
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace ImageGlass.Linux.Common;

public static partial class LinuxScreenApi
{
    private const string LIB_X11 = "libX11.so.6";
    private const string LIB_XRANDR = "libXrandr.so.2";

    private static readonly Lock _lock = new();

    // Avalonia does not share its connection, so this is a second one, opened on first use
    private static nint _display;
    private static bool _isDisplayUnavailable;


    /// <summary>
    /// Gets the physical size of the monitor at <paramref name="screenBounds"/> in millimetres; <c>null</c> when it reports none.
    /// </summary>
    public static unsafe Size? GetPhysicalSize(PixelRect screenBounds)
    {
        lock (_lock)
        {
            try
            {
                var display = GetDisplay__();
                if (display == 0) return null;

                // Avalonia builds its screens from these same monitors, so the bounds match exactly
                var monitors = XRRGetMonitors(display, XDefaultRootWindow(display), getActive: 1, out var count);
                if (monitors == null) return null;

                try
                {
                    foreach (var monitor in new ReadOnlySpan<XRRMonitorInfo>(monitors, count))
                    {
                        var bounds = new PixelRect(monitor.X, monitor.Y, monitor.Width, monitor.Height);
                        if (bounds != screenBounds) continue;

                        // a projector reports no size
                        if (monitor.WidthMm <= 0 || monitor.HeightMm <= 0) return null;

                        return new Size(monitor.WidthMm, monitor.HeightMm);
                    }

                    return null;
                }
                finally
                {
                    XRRFreeMonitors(monitors);
                }
            }
            catch
            {
                // XRRGetMonitors requires XRandR 1.5.
                return null;
            }
        }
    }


    public static void Close()
    {
        lock (_lock)
        {
            if (_display == 0) return;

            _ = XCloseDisplay(_display);
            _display = 0;
        }
    }



    #region Private methods

    /// <summary>
    /// Gets the connection to the X server, opened on first use; <c>0</c> when there is none.
    /// </summary>
    private static nint GetDisplay__()
    {
        if (_display != 0 || _isDisplayUnavailable) return _display;

        // the server of $DISPLAY, the one Avalonia draws on
        _display = XOpenDisplay(0);
        _isDisplayUnavailable = _display == 0;

        return _display;
    }

    #endregion // Private methods



    #region Native methods

    [LibraryImport(LIB_X11)]
    private static partial nint XOpenDisplay(nint displayName);

    [LibraryImport(LIB_X11)]
    private static partial int XCloseDisplay(nint display);

    [LibraryImport(LIB_X11)]
    private static partial nint XDefaultRootWindow(nint display);

    [LibraryImport(LIB_XRANDR)]
    private static unsafe partial XRRMonitorInfo* XRRGetMonitors(nint display, nint window, int getActive, out int monitorCount);

    [LibraryImport(LIB_XRANDR)]
    private static unsafe partial void XRRFreeMonitors(XRRMonitorInfo* monitors);


    [StructLayout(LayoutKind.Sequential)]
    private struct XRRMonitorInfo
    {
        public nint Name;
        public int Primary;
        public int Automatic;
        public int OutputCount;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public int WidthMm;
        public int HeightMm;
        public nint Outputs;
    }

    #endregion // Native methods

}

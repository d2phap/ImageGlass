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
using Avalonia.Threading;
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace ImageGlass.Linux.Common;

/// <summary>
/// Avalonia 12.2.2 handles XI_Touch events but does not select XI_GesturePinch.
/// Use a dedicated connection so we never consume Avalonia's X11 events.
/// </summary>
internal sealed partial class X11PinchListener : IDisposable
{
    private const byte GenericEvent = 35;
    private const ushort AllMasterDevices = 1;
    private const int FixedPointOne = 1 << 16;
    private const ushort PinchBegin = 27, PinchUpdate = 28, PinchEnd = 29;
    private const string Xcb = "libxcb.so.1";
    private const string XInput = "libxcb-xinput.so.0";

    private readonly nint _connection;
    private readonly Action<Point, double> _onPinch;
    private readonly Thread _reader;
    private bool _disposed;


    private X11PinchListener(nint connection, Action<Point, double> onPinch)
    {
        _connection = connection;
        _onPinch = onPinch;
        _reader = new Thread(ReadEvents) { IsBackground = true, Name = "X11 touchpad pinch" };
        _reader.Start();
    }


    public static unsafe X11PinchListener? TryCreate(nint window, Action<Point, double> onPinch)
    {
        nint connection = 0;
        try
        {
            connection = xcb_connect(0, 0);
            if (connection == 0 || xcb_connection_has_error(connection) != 0) return null;

            var query = xcb_input_xi_query_version(connection, 2, 4);
            var version = xcb_input_xi_query_version_reply(connection, query, 0);
            if (version == null) return null;
            var supported = version->Major == 2 && version->Minor >= 4;
            NativeMemory.Free(version);
            if (!supported) return null;

            var mask = new EventMask
            {
                Device = AllMasterDevices,
                Length = 1,
                Bits = (1u << PinchBegin) | (1u << PinchUpdate) | (1u << PinchEnd),
            };
            var request = xcb_input_xi_select_events_checked(connection, (uint)window, 1, &mask);
            var error = xcb_request_check(connection, request);
            if (error != null)
            {
                NativeMemory.Free(error);
                return null;
            }

            var listener = new X11PinchListener(connection, onPinch);
            connection = 0; // ownership transferred
            return listener;
        }
        catch (DllNotFoundException) { return null; }
        catch (EntryPointNotFoundException) { return null; }
        finally
        {
            if (connection != 0) xcb_disconnect(connection);
        }
    }


    private unsafe void ReadEvents()
    {
        var previousScale = 0;
        PinchEvent* e;
        while ((e = xcb_wait_for_event(_connection)) != null)
        {
            try
            {
                // Only this window's XI2 pinch events are selected on the connection.
                if (e->Type != GenericEvent || e->Length < 9 || e->Fingers != 2) continue;
                if (e->Kind == PinchBegin) previousScale = FixedPointOne;
                else if (e->Kind == PinchEnd) previousScale = 0;
                else if (e->Kind == PinchUpdate && previousScale > 0 && e->Scale > 0 && e->Scale != previousScale)
                {
                    // XI reports scale relative to the start, not the last update.
                    var ratio = (double)e->Scale / previousScale;
                    previousScale = e->Scale;
                    var position = new Point((double)e->X / FixedPointOne, (double)e->Y / FixedPointOne);
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!_disposed) _onPinch(position, ratio);
                    }, DispatcherPriority.Input);
                }
            }
            finally
            {
                NativeMemory.Free(e);
            }
        }
    }


    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // Wake the blocking read before freeing its connection.
        shutdown(xcb_get_file_descriptor(_connection), 2);
        _reader.Join();
        xcb_disconnect(_connection);
    }


    [StructLayout(LayoutKind.Sequential)]
    private struct EventMask
    {
        public ushort Device, Length;
        public uint Bits;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct VersionReply
    {
        [FieldOffset(8)] public ushort Major;
        [FieldOffset(10)] public ushort Minor;
    }

    // xcb_input_gesture_pinch_begin_event_t includes full_sequence at offset 32.
    [StructLayout(LayoutKind.Explicit)]
    private struct PinchEvent
    {
        [FieldOffset(0)] public byte Type;
        [FieldOffset(4)] public uint Length;
        [FieldOffset(8)] public ushort Kind;
        [FieldOffset(16)] public uint Fingers;
        [FieldOffset(44)] public int X;
        [FieldOffset(48)] public int Y;
        [FieldOffset(68)] public int Scale;
    }

    [LibraryImport(Xcb)] private static partial nint xcb_connect(nint display, nint screen);
    [LibraryImport(Xcb)] private static partial int xcb_connection_has_error(nint connection);
    [LibraryImport(Xcb)] private static partial int xcb_get_file_descriptor(nint connection);
    [LibraryImport(Xcb)] private static unsafe partial PinchEvent* xcb_wait_for_event(nint connection);
    [LibraryImport(Xcb)] private static unsafe partial void* xcb_request_check(nint connection, uint cookie);
    [LibraryImport(Xcb)] private static partial void xcb_disconnect(nint connection);
    [LibraryImport(XInput)] private static partial uint xcb_input_xi_query_version(nint connection, ushort major, ushort minor);
    [LibraryImport(XInput)] private static unsafe partial VersionReply* xcb_input_xi_query_version_reply(nint connection, uint cookie, nint error);
    [LibraryImport(XInput)] private static unsafe partial uint xcb_input_xi_select_events_checked(nint connection, uint window, ushort count, EventMask* mask);
    [LibraryImport("libc")] private static partial int shutdown(int socket, int how);
}

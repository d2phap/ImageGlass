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

using Avalonia.Threading;
using System;
using System.Collections.Generic;
using System.Runtime;
using System.Threading;
using System.Threading.Tasks;

namespace ImageGlass.Common;

public partial class BHelper
{
    private static CancellationTokenSource? _cancelGcCollect;


    #region Debouncer

    // Key: The specific Action/Delegate instance.
    private static readonly Dictionary<object, CancellationTokenSource> _tokens = new();


    /// <summary>
    /// Debounces a parameterless action.
    /// <b>Note</b>: 'action' delegate must be the same instance (cached) to work correctly.
    /// </summary>
    public static void Debounce(int delayMs, Action action, bool runUIThread = false)
    {
        // Pass 'action' as both the dictionary key and the workload
        _ = DebounceInternal(action, delayMs, action, runUIThread);
    }


    /// <summary>
    /// Debounces an action with a parameter. 
    /// <b>Note</b>: 'action' delegate must be the same instance (cached) to work correctly.
    /// </summary>
    public static void Debounce<T>(int delayMs, Action<T?> action, T? param = default, bool runUIThread = false)
    {
        // Pass 'action' as the key to ensure we cancel previous calls to THIS method.
        // Create a lightweight closure for the workload to capture the new 'param'.
        _ = DebounceInternal(action, delayMs, () => action(param), runUIThread);
    }


    /// <summary>
    /// Core logic to handle cancellation, delay, and execution.
    /// </summary>
    internal static Task DebounceInternal(object key, int delayMs, Action workload, bool runUIThread)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(delayMs, Timeout.Infinite);
        var cts = new CancellationTokenSource();
        var delay = Task.Delay(delayMs, cts.Token);

        CancellationTokenSource? previous;
        lock (_tokens)
        {
            _tokens.TryGetValue(key, out previous);
            _tokens[key] = cts;
        }
        previous?.Cancel();
        previous?.Dispose();

        return delay.ContinueWith(_ =>
        {
            lock (_tokens)
            {
                // The delay may have completed before its replacement canceled it.
                if (!_tokens.TryGetValue(key, out var active) || active != cts) return;
                _tokens.Remove(key);
            }
            cts.Dispose();

            if (runUIThread)
            {
                // 'Post' is fire-and-forget and slightly faster than InvokeAsync for this case
                Dispatcher.UIThread.Post(workload, DispatcherPriority.Background);
            }
            else
            {
                workload();
            }
        },
        CancellationToken.None,
        TaskContinuationOptions.OnlyOnRanToCompletion,
        TaskScheduler.Default);
    }

    #endregion // Debouncer



    /// <summary>
    /// Delay calling <see cref="GC.Collect"/> for <paramref name="delayMs"/> milliseconds.
    /// </summary>
    public static void GcCollect(int delayMs = 500)
    {
        _ = ScheduleGcCollection(delayMs, CollectGarbage);
    }


    /// <summary>
    /// Replaces any pending collection before its delay expires.
    /// </summary>
    internal static Task ScheduleGcCollection(int delayMs, Action collect)
    {
        var newCts = new CancellationTokenSource();
        var token = newCts.Token;
        var oldCts = Interlocked.Exchange(ref _cancelGcCollect, newCts);

        oldCts?.Cancel();
        oldCts?.Dispose();

        return GCCollectAsync(delayMs, token, collect);
    }


    /// <summary>
    /// Runs the collection only if it is still pending after the delay.
    /// </summary>
    private static async Task GCCollectAsync(int delayMs, CancellationToken token, Action collect)
    {
        await Task.Delay(delayMs, token);
        token.ThrowIfCancellationRequested();
        collect();
    }


    /// <summary>
    /// Compacts the large object heap and reclaims finalized objects.
    /// </summary>
    private static void CollectGarbage()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }


}

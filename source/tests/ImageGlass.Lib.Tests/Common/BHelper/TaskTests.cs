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
using ImageGlass.Common;
using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Helpers;


public sealed class TaskTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(5);


    /// <summary>
    /// Replacing a pending timer cancels its task and leaves the same key reusable.
    /// </summary>
    [Fact]
    public async Task DebounceInternal_OnlyRunsTheLatestWorkload()
    {
        var key = new object();
        var calls = 0;
        var token = TestContext.Current.CancellationToken;
        var first = BHelper.DebounceInternal(key, Timeout.Infinite, () => calls += 100, false);
        var last = BHelper.DebounceInternal(key, 0, () => calls++, false);

        await last.WaitAsync(_timeout, token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(_timeout, token));
        Assert.Equal(1, calls);

        await BHelper.DebounceInternal(key, 0, () => calls++, false).WaitAsync(_timeout, token);
        Assert.Equal(2, calls);
    }


    /// <summary>
    /// Action identity keeps independent timers separate.
    /// </summary>
    [Fact]
    public async Task Debounce_IndependentActionsBothRun()
    {
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Action one = () => first.TrySetResult();
        Action two = () => second.TrySetResult();

        BHelper.Debounce(Timeout.Infinite, one);
        BHelper.Debounce(0, two);
        BHelper.Debounce(0, one);

        await Task.WhenAll(first.Task, second.Task).WaitAsync(_timeout, TestContext.Current.CancellationToken);
    }


    /// <summary>
    /// The delegate identifies a debounce group independently of its argument.
    /// </summary>
    [Theory]
    [InlineData("latest")]
    [InlineData(null)]
    public async Task Debounce_PassesLatestArgument(string? value)
    {
        var result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action<string?> action = item => result.TrySetResult(item);

        BHelper.Debounce(Timeout.Infinite, action, "stale");
        BHelper.Debounce(0, action, value);

        Assert.Equal(value, await result.Task.WaitAsync(_timeout, TestContext.Current.CancellationToken));
    }


    /// <summary>
    /// Every timer displaced by overlapping calls must complete as canceled.
    /// </summary>
    [Fact]
    public async Task DebounceInternal_CancelsAllConcurrentReplacements()
    {
        var key = new object();
        var token = TestContext.Current.CancellationToken;
        var pending = new Task[32];
        var calls = 0;

        Parallel.For(0, pending.Length, i =>
        {
            pending[i] = BHelper.DebounceInternal(key, Timeout.Infinite, () => Interlocked.Increment(ref calls), false);
        });
        await BHelper.DebounceInternal(key, 0, () => Interlocked.Increment(ref calls), false).WaitAsync(_timeout, token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.WhenAll(pending).WaitAsync(_timeout, token));
        Assert.All(pending, job => Assert.True(job.IsCanceled));
        Assert.Equal(1, calls);
    }


    /// <summary>
    /// The caller receives invalid delay errors synchronously.
    /// </summary>
    [Fact]
    public void Debounce_RejectsInvalidDelay()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BHelper.Debounce(-2, () => { }));
    }


    /// <summary>
    /// Repeated GC requests coalesce without forcing an actual collection in the test process.
    /// </summary>
    [Fact]
    public async Task ScheduleGcCollection_SupersedesPreviousDelay()
    {
        var calls = 0;
        var pending = BHelper.ScheduleGcCollection(Timeout.Infinite, () => calls += 100);
        await BHelper.ScheduleGcCollection(0, () => calls++);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            pending.WaitAsync(_timeout, TestContext.Current.CancellationToken));
        Assert.Equal(1, calls);
    }
}

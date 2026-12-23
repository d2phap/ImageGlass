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
using ImageGlass.Tools;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Tools.Builtins.LosslessCompression;


public class LosslessCompressionTests
{
    /// <summary>
    /// Transient file locks back off until the first completed codec result.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompressWithRetryAsync_StopsOnCodecResult(bool result)
    {
        var attempts = 0;
        var delays = new List<int>();

        var compressed = await LosslessCompressionWindow.CompressWithRetryAsync(
            () => ++attempts < 3 ? Task.FromException<bool>(new IOException()) : Task.FromResult(result),
            ms =>
            {
                delays.Add(ms);
                return Task.CompletedTask;
            }, TestContext.Current.CancellationToken);

        Assert.Equal(result, compressed);
        Assert.Equal(3, attempts);
        Assert.Equal([300, 600], delays);
    }


    /// <summary>
    /// The last I/O exception reaches the caller without an extra delay.
    /// </summary>
    [Fact]
    public async Task CompressWithRetryAsync_RethrowsLastFailure()
    {
        var errors = new List<IOException>();
        var delays = new List<int>();

        var error = await Assert.ThrowsAsync<IOException>(() => LosslessCompressionWindow.CompressWithRetryAsync(
            () =>
            {
                errors.Add(new IOException());
                throw errors[^1];
            },
            ms =>
            {
                delays.Add(ms);
                return Task.CompletedTask;
            }, TestContext.Current.CancellationToken));

        Assert.Equal(5, errors.Count);
        Assert.Same(errors[^1], error);
        Assert.Equal([300, 600, 900, 1200], delays);
    }


    /// <summary>
    /// A permanent failure must reach the dialog immediately.
    /// </summary>
    [Fact]
    public async Task CompressWithRetryAsync_PropagatesNonIoFailure()
    {
        await Assert.ThrowsAsync<NotSupportedException>(() => LosslessCompressionWindow.CompressWithRetryAsync(
            () => throw new NotSupportedException(),
            _ => throw new InvalidOperationException(), TestContext.Current.CancellationToken));
    }


    /// <summary>
    /// Cancellation before starting or during backoff prevents another codec call.
    /// </summary>
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public async Task CompressWithRetryAsync_ChecksCancellationBeforeEachAttempt(bool cancelFirst, int expectedCalls)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        if (cancelFirst) cancel.Cancel();
        var calls = 0;

        var error = await Assert.ThrowsAsync<OperationCanceledException>(() => LosslessCompressionWindow.CompressWithRetryAsync(
            () =>
            {
                calls++;
                throw new IOException();
            },
            _ =>
            {
                cancel.Cancel();
                return Task.CompletedTask;
            }, cancel.Token));

        Assert.Equal(cancel.Token, error.CancellationToken);
        Assert.Equal(expectedCalls, calls);
    }
}

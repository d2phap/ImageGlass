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
using ImageGlass.Common.Types;
using ImageGlass.Lib.Tests.Common.Extensions;
using System;
using System.IO;
using System.IO.Pipes;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Types;


[Collection<DrawingCollection>]
public sealed class AppInstanceTests(DrawingSession session) : IClassFixture<DrawingSession>, IDisposable
{
    private readonly string _id = $"ig-{Guid.NewGuid():N}";


    /// <summary>
    /// Remove only the lock file created for this test on Unix.
    /// </summary>
    public void Dispose()
    {
        if (!OperatingSystem.IsWindows()) File.Delete(Path.Combine(Path.GetTempPath(), $"{_id}-{Environment.UserName}.lock"));
    }


    /// <summary>
    /// Closing the Unix lock handle allows reuse of the same file.
    /// </summary>
    [Fact]
    public void LockFile_ExcludesOtherInstancesUntilClosed()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{_id}.lock");
        try
        {
            Assert.True(AppInstance.TryLockFile(_id, out var first));
            using (first)
            {
                Assert.NotNull(first);
                Assert.False(AppInstance.TryLockFile(_id, out var other));
                Assert.Null(other);
            }

            Assert.True(File.Exists(path));
            Assert.True(AppInstance.TryLockFile(_id, out var reopened));
            using (reopened) Assert.NotNull(reopened);
        }
        finally
        {
            File.Delete(path);
        }
    }


    /// <summary>
    /// Disposing both handles must release the instance name without waiting for GC.
    /// </summary>
    [Fact]
    public void Dispose_ReleasesNameForNextLaunch()
    {
        using (var first = new AppInstance(_id))
        using (var second = new AppInstance(_id))
        {
            Assert.True(first.IsFirstInstance);
            Assert.False(second.IsFirstInstance);
            Assert.False(first.SendArgsToExistingInstances("open"));
        }

        using var next = new AppInstance(_id);
        Assert.True(next.IsFirstInstance);
    }


    /// <summary>
    /// A new server can receive multiple messages after an idle server has shut down.
    /// </summary>
    [Fact]
    public async Task SendArgs_RoundTripsCommandsAfterRestart()
    {
        await session.RunAsync(async () =>
        {
            using (var previous = new AppInstance(_id)) Assert.True(previous.IsFirstInstance);
            using var server = new AppInstance(_id);
            using var client = new AppInstance(_id);
            var received = new TaskCompletionSource<InstanceInvokedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
            server.InstanceInvoked += (sender, args) =>
            {
                if (ReferenceEquals(sender, server)) received.TrySetResult(args);
            };

            string[] paths = ["a file.png", "", "D:\\写真\\夏.jpg"];
            Assert.True(client.SendArgsToExistingInstances(AppCmds.SINGLE_INSTANCE, paths));
            var message = await received.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal(_id, message.Id);
            Assert.Equal("--ig-single-instance", message.Command);
            Assert.Equal(paths, message.Arguments);

            received = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Assert.True(client.SendArgsToExistingInstances("activate"));
            message = await received.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal("activate", message.Command);
            Assert.Empty(message.Arguments);
            return true;
        });
    }


    /// <summary>
    /// A connected client that never sends a command must not hold up shutdown.
    /// </summary>
    [Fact]
    public async Task Dispose_CancelsIncompletePipeReadAndReleasesName()
    {
        var token = TestContext.Current.CancellationToken;
        var pipeName = OperatingSystem.IsWindows() ? _id : $"{_id}-{Environment.UserName}";
        using var server = new AppInstance(_id);
        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.Asynchronous);
        await client.ConnectAsync(5000, token);
        await client.WriteAsync("2\nopen\n"u8.ToArray(), token);
        await client.FlushAsync(token);

        await Task.Run(server.Dispose, token).WaitAsync(TimeSpan.FromSeconds(5), token);
        using var restarted = new AppInstance(_id);
        Assert.True(restarted.IsFirstInstance);
    }


    /// <summary>
    /// A broken frame must not launch a command with invented empty arguments.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("invalid\nopen\n")]
    [InlineData("-1\nopen\n")]
    [InlineData("0\n")]
    [InlineData("1\n")]
    [InlineData("3\nopen\none.png\n")]
    [InlineData("2147483647\nopen\n")]
    public async Task ReadInvocation_RejectsIncompleteMessages(string input)
    {
        using var reader = new StringReader(input);
        var message = await AppInstance.ReadInvocationAsync(_id, reader, TestContext.Current.CancellationToken);
        Assert.Null(message);
    }


    /// <summary>
    /// A line break would change the argument boundaries of the line-based protocol.
    /// </summary>
    [Fact]
    public void SendArgs_RejectsLineBreaksAndDisposedClients()
    {
        using var first = new AppInstance(_id);
        using var client = new AppInstance(_id);
        Assert.False(client.SendArgsToExistingInstances("open\nother"));
        Assert.False(client.SendArgsToExistingInstances("open", "a\rb"));
        client.Dispose();
        Assert.False(client.SendArgsToExistingInstances("open"));
    }
}

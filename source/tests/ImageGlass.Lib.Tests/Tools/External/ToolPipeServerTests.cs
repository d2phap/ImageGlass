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
using ImageGlass.SDK.Tools;
using ImageGlass.Tools;
using System;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Tools.External;


public class ToolPipeServerTests
{
    /// <summary>
    /// A tool awaiting ReleasePixelBufferAsync needs a reply even for a stale path (#2610).
    /// </summary>
    [Fact]
    public Task ReleasePixelBuffer_AcknowledgesEachRequest()
    {
        return RunSessionAsync(async session =>
        {
            var release = new ReleasePixelBufferRequest { MmfPath = "stale-buffer.bin" };

            Assert.Null(await session.RequestAsync(MessageTypes.RELEASE_PIXEL_BUFFER, 41, release));
            Assert.Null(await session.RequestAsync(MessageTypes.RELEASE_PIXEL_BUFFER, 42, release));
        });
    }


    /// <summary>
    /// Missing payloads still receive replies without clearing active subscriptions.
    /// </summary>
    [Fact]
    public Task MissingPayload_AcknowledgesRequestsAndKeepsSubscriptions()
    {
        return RunSessionAsync(async session =>
        {
            var subscriptions = new ToolEventSubscriptions { FrameChanged = true };
            Assert.Null(await session.RequestAsync(MessageTypes.SUBSCRIBE_EVENTS, 1, subscriptions));

            Assert.Null(await session.RequestAsync(MessageTypes.READ_PIXEL, 2));
            Assert.Null(await session.RequestAsync(MessageTypes.RELEASE_PIXEL_BUFFER, 3));
            Assert.Null(await session.RequestAsync(MessageTypes.SUBSCRIBE_EVENTS, 4));
            Assert.True(session.Host.Subscriptions.FrameChanged);
        });
    }


    /// <summary>
    /// Each subscription replaces the previous set before the host acknowledges it.
    /// </summary>
    [Fact]
    public Task SubscribeEvents_ReplacesPreviousSubscriptions()
    {
        return RunSessionAsync(async session =>
        {
            var first = new ToolEventSubscriptions { PointerMoved = true, PointerPressed = true };
            var second = new ToolEventSubscriptions { FrameChanged = true, SelectionChanged = true };

            Assert.Null(await session.RequestAsync(MessageTypes.SUBSCRIBE_EVENTS, 1, first));
            Assert.True(session.Host.Subscriptions.PointerMoved);
            Assert.True(session.Host.Subscriptions.PointerPressed);

            Assert.Null(await session.RequestAsync(MessageTypes.SUBSCRIBE_EVENTS, 2, second));
            var subscriptions = session.Host.Subscriptions;
            Assert.False(subscriptions.PointerMoved);
            Assert.False(subscriptions.PointerPressed);
            Assert.True(subscriptions.FrameChanged);
            Assert.True(subscriptions.SelectionChanged);
        });
    }


    /// <summary>
    /// A malformed line must not prevent the next request from receiving its error response.
    /// </summary>
    [Fact]
    public Task RunMessageLoopAsync_SkipsMalformedLines()
    {
        return RunSessionAsync(async session =>
        {
            await session.WriteLineAsync("{");
            await session.WriteLineAsync("null");

            var payload = await session.RequestAsync(MessageTypes.RUN_API, 7);

            var response = payload?.Deserialize(ToolJsonContext.Default.RunApiResponse);
            Assert.NotNull(response);
            Assert.False(response.Success);
            Assert.False(string.IsNullOrWhiteSpace(response.Error));
        });
    }


    /// <summary>
    /// Preserves event order and one-line framing when the payload contains a newline.
    /// </summary>
    [Fact]
    public Task SendEvent_WritesOrderedEventsWithoutRequestIds()
    {
        return RunSessionAsync(async session =>
        {
            var photo = new PhotoChangedEventArgs { FilePath = "first\nsecond.jpg" };
            session.Host.SendEvent(MessageTypes.PHOTO_CHANGED, photo);
            session.Host.SendEvent(MessageTypes.EXECUTE);

            var changed = await session.ReadMessageAsync();
            var execute = await session.ReadMessageAsync();

            Assert.Equal(MessageTypes.PHOTO_CHANGED, changed.Type);
            Assert.Null(changed.RequestId);
            Assert.Equal(photo.FilePath, changed.Payload?.Deserialize(ToolJsonContext.Default.PhotoChangedEventArgs)?.FilePath);
            Assert.Equal(MessageTypes.EXECUTE, execute.Type);
            Assert.Null(execute.RequestId);
            Assert.Null(execute.Payload);
        });
    }


    /// <summary>
    /// Runs both ends of a private pipe with a deadline for missing replies.
    /// </summary>
    private static async Task RunSessionAsync(Func<Session, Task> test)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var token = timeout.Token;

        var name = $"ig_test_{Guid.NewGuid():N}";
        const PipeOptions options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
        using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, options);
        using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, options);

        var connected = server.WaitForConnectionAsync(token);
        await client.ConnectAsync(token);
        await connected;

        using var host = new ToolPipeServer(server, "ext.test");
        using var reader = new StreamReader(client, leaveOpen: true);
        using var writer = new StreamWriter(client, leaveOpen: true) { AutoFlush = true };
        var loop = host.RunMessageLoopAsync(token);
        try
        {
            await test(new Session(host, reader, writer, token));
        }
        finally
        {
            await timeout.CancelAsync();
            await loop;
        }
    }


    private sealed record Session(ToolPipeServer Host, StreamReader Reader, StreamWriter Writer, CancellationToken Token)
    {
        /// <summary>
        /// Writes a single protocol line from the tool side.
        /// </summary>
        public Task WriteLineAsync(string line) => Writer.WriteLineAsync(line.AsMemory(), Token);


        /// <summary>
        /// Reads one host message using the SDK wire format.
        /// </summary>
        public async Task<ToolMessage> ReadMessageAsync()
        {
            var line = await Reader.ReadLineAsync(Token);
            Assert.NotNull(line);
            var message = JsonSerializer.Deserialize(line, ToolJsonContext.Default.ToolMessage);
            Assert.NotNull(message);
            return message;
        }


        /// <summary>
        /// Sends a tool request and checks that the host replies to the same request ID.
        /// </summary>
        public async Task<JsonElement?> RequestAsync(string type, int id, object? payload = null)
        {
            var request = new ToolMessage
            {
                Type = type,
                RequestId = id,
                Payload = payload is null ? null : JsonSerializer.SerializeToElement(payload, payload.GetType(), ToolJsonContext.Default),
            };
            await WriteLineAsync(JsonSerializer.Serialize(request, ToolJsonContext.Default.ToolMessage));

            var response = await ReadMessageAsync();
            Assert.Equal("RESPONSE", response.Type);
            Assert.Equal(id, response.RequestId);
            return response.Payload;
        }
    }
}

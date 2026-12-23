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
using System.IO.MemoryMappedFiles;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Tools.External;


public sealed class ToolPixelBufferTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("ig-pixels-");


    /// <summary>
    /// The SDK must finish both releases and be able to request another buffer on the same pipe (#2610).
    /// </summary>
    [Fact]
    public async Task ReleasePixelBufferAsync_DeletesFileAndAllowsFurtherRequests()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var token = timeout.Token;

        var name = $"ig_test_{Guid.NewGuid():N}";
        using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var tool = new PixelTool();
        var connected = server.WaitForConnectionAsync(token);
        var clientLoop = tool.RunAsync(["--pipe", name]);
        await connected;

        using var host = new ToolPipeServer(server, tool.ToolId, ExportPixelsAsync);
        var hostLoop = host.RunMessageLoopAsync(token);
        try
        {
            host.SendEvent(MessageTypes.INIT, new ToolInitPayload { ToolId = tool.ToolId, PipeName = name });
            await tool.Ready.Task.WaitAsync(token);
            var api = tool.HostApi;

            using var image = await api.GetPixelBufferAsync().WaitAsync(token);
            Assert.NotNull(image);
            Assert.True(File.Exists(image.FilePath));
            Assert.Equal(8, image.GetPixels().Length);

            await api.ReleasePixelBufferAsync(image).WaitAsync(token);
            Assert.False(File.Exists(image.FilePath));
            await api.ReleasePixelBufferAsync(image).WaitAsync(token);

            using var selection = await api.GetPixelBufferAsync(selectionOnly: true).WaitAsync(token);
            Assert.NotNull(selection);
            Assert.Equal(4, selection.GetPixels().Length);

            await api.ReleasePixelBufferAsync(selection).WaitAsync(token);
            Assert.False(File.Exists(selection.FilePath));
        }
        finally
        {
            host.SendEvent(MessageTypes.SHUTDOWN);
            await timeout.CancelAsync();
            await Task.WhenAll(hostLoop, clientLoop).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
    }


    /// <summary>
    /// Supplies a two-pixel image or a one-pixel selection without a viewer.
    /// </summary>
    private Task<ToolPipeServer.PixelBufferFile?> ExportPixelsAsync(bool selectionOnly)
    {
        var width = selectionOnly ? 1 : 2;
        var path = Path.Combine(_directory.FullName, selectionOnly ? "selection.bin" : "image.bin");
        var stride = width * 4;
        File.WriteAllBytes(path, new byte[stride]);
        var mapping = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, stride, MemoryMappedFileAccess.Read);
        var response = new GetPixelBufferResponse
        {
            MmfPath = path,
            Width = width,
            Height = 1,
            Stride = stride,
            ColorType = "Bgra8888",
        };
        return Task.FromResult<ToolPipeServer.PixelBufferFile?>(new(path, mapping, response));
    }


    /// <summary>
    /// Removes any backing files left by a failed test.
    /// </summary>
    public void Dispose() => _directory.Delete(recursive: true);


    private sealed class PixelTool : ToolBase
    {
        public override string ToolId => "ext.pixels";
        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);


        /// <summary>
        /// Signals when the SDK is ready to send requests.
        /// </summary>
        protected override Task OnInitializedAsync()
        {
            Ready.SetResult();
            return Task.CompletedTask;
        }
    }
}

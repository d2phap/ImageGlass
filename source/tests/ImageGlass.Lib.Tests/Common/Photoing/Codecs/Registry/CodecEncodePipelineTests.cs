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
using ImageGlass.Common.Extensions;
using ImageGlass.Common.Photoing;
using SkiaSharp;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Codecs.Registry;


public sealed partial class CodecEncodePipelineTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("ig-encode-");
    private readonly CodecRegistry _registry = new();
    private string Destination => Path.Combine(_directory.FullName, "saved.test");


    /// <summary>
    /// The caller handles an empty destination, an unknown format or the built-in Magick writer.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("image.no-such-image-format")]
    [InlineData("image.png")]
    public async Task TryEncodeAsync_LeavesBuiltInWritesToCaller(string name)
    {
        using var photo = new Photo(CreateImage());
        var path = name.Length == 0 ? name : Path.Combine(_directory.FullName, name);
        if (name == "image.png") Assert.Same(_registry.FallbackDecodeCodec, _registry.SelectEncodeCodec(path));

        var handled = await CodecEncodePipeline.TryEncodeAsync(_registry, photo, path, null, 80,
            TestContext.Current.CancellationToken);

        Assert.False(handled);
        Assert.Empty(_directory.GetFileSystemInfos());
    }


    /// <summary>
    /// A clipboard save borrows unmodified pixels and owns only the transformed copy.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TryEncodeAsync_StagesClipboardPixelsAndPreservesSource(bool rotate)
    {
        var token = TestContext.Current.CancellationToken;
        var image = CreateImage();
        using var photo = new Photo(image);
        photo.Metadata.FrameCount = 2;
        var transform = rotate ? new PhotoTransform { Rotation = 90 } : null;
        File.WriteAllText(Destination, "original");
        SKImage? encoded = null;
        _registry.Register(new TestCodec("writer")
        {
            MatchesMultiFrame = (_, _) => true,
            Encode = async (request, ct) =>
            {
                Assert.Equal(token, ct);
                Assert.True(SaveStaging.IsStagingFile(request.DestFilePath));
                Assert.Equal(".test", Path.GetExtension(request.DestFilePath));
                Assert.Equal(_directory.FullName, Path.GetDirectoryName(request.DestFilePath));
                Assert.Equal(85u, request.Quality);
                Assert.Null(request.SourceFilePath);
                Assert.Null(request.SourceIccProfile);
                encoded = request.Source;
                Assert.Equal(rotate ? (2, 3) : (3, 2), (encoded.Width, encoded.Height));
                if (!rotate) Assert.Same(image, encoded);

                await File.WriteAllTextAsync(request.DestFilePath, "encoded", ct);
                Assert.Equal("original", File.ReadAllText(Destination));
                return new CodecEncodeResult(true, false);
            },
        });

        Assert.True(await CodecEncodePipeline.TryEncodeAsync(_registry, photo, Destination, transform, 85, token));

        Assert.NotNull(encoded);
        Assert.Equal(rotate, encoded.IsDisposed());
        Assert.False(image.IsDisposed());
        Assert.Equal("encoded", File.ReadAllText(Destination));
        Assert.Equal(Destination, Assert.Single(Directory.GetFiles(_directory.FullName)));
    }


    /// <summary>
    /// A missing source image fails before the writer receives a request.
    /// </summary>
    [Fact]
    public async Task TryEncodeAsync_RejectsMissingPixels()
    {
        using var photo = new Photo();
        _registry.Register(new TestCodec("writer"));

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => CodecEncodePipeline.TryEncodeAsync(
            _registry, photo, Destination, null, 100, TestContext.Current.CancellationToken));

        Assert.Contains("no pixels", error.Message);
        Assert.Empty(_directory.GetFileSystemInfos());
    }


    /// <summary>
    /// Only an explicit decline lets the caller fall back to another writer.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TryEncodeAsync_DistinguishesUnsupportedFromFailure(bool unsupported)
    {
        using var photo = new Photo(CreateImage());
        File.WriteAllText(Destination, "original");
        var writer = new TestCodec("writer")
        {
            Encode = (request, _) =>
            {
                File.WriteAllText(request.DestFilePath, "partial");
                return Task.FromResult(new CodecEncodeResult(false, unsupported, "invalid format"));
            },
        };
        _registry.Register(writer);

        var save = CodecEncodePipeline.TryEncodeAsync(_registry, photo, Destination, null, 90,
            TestContext.Current.CancellationToken);
        if (unsupported) Assert.False(await save);
        else
        {
            var error = await Assert.ThrowsAsync<InvalidDataException>(() => save);
            Assert.Contains(writer.CodecName, error.Message);
            Assert.Contains("invalid format", error.Message);
        }

        Assert.Equal("original", File.ReadAllText(Destination));
        Assert.Equal(Destination, Assert.Single(Directory.GetFiles(_directory.FullName)));
    }


    /// <summary>
    /// A thrown error frees transformed pixels and removes incomplete output.
    /// </summary>
    [Fact]
    public async Task TryEncodeAsync_CleansUpOnWriterException()
    {
        var image = CreateImage();
        using var photo = new Photo(image);
        var failure = new IOException("write failed");
        SKImage? transformed = null;
        _registry.Register(new TestCodec("writer")
        {
            Encode = (request, _) =>
            {
                transformed = request.Source;
                File.WriteAllText(request.DestFilePath, "partial");
                return Task.FromException<CodecEncodeResult>(failure);
            },
        });

        var error = await Assert.ThrowsAsync<IOException>(() => CodecEncodePipeline.TryEncodeAsync(
            _registry, photo, Destination, new PhotoTransform { Rotation = 90 }, 100, TestContext.Current.CancellationToken));

        Assert.Same(failure, error);
        Assert.NotNull(transformed);
        Assert.True(transformed.IsDisposed());
        Assert.False(image.IsDisposed());
        Assert.Empty(_directory.GetFileSystemInfos());
    }


    /// <summary>
    /// A cancelled plugin may return success after writing only part of the image.
    /// </summary>
    [Fact]
    public async Task TryEncodeAsync_CancellationPreventsPromotion()
    {
        using var photo = new Photo(CreateImage());
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        File.WriteAllText(Destination, "original");
        _registry.Register(new TestCodec("writer")
        {
            Encode = (request, _) =>
            {
                File.WriteAllText(request.DestFilePath, "partial");
                cancel.Cancel();
                return Task.FromResult(new CodecEncodeResult(true, false));
            },
        });

        var error = await Assert.ThrowsAsync<OperationCanceledException>(() => CodecEncodePipeline.TryEncodeAsync(
            _registry, photo, Destination, null, 100, cancel.Token));

        Assert.Equal(cancel.Token, error.CancellationToken);
        Assert.Equal("original", File.ReadAllText(Destination));
        Assert.Equal(Destination, Assert.Single(Directory.GetFiles(_directory.FullName)));
    }


    /// <summary>
    /// A plugin can report success without having written a usable staging file.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TryEncodeAsync_InvalidSuccessfulWritePreservesOriginal(bool createEmpty)
    {
        File.WriteAllText(Destination, "original");
        using var photo = new Photo(CreateImage());
        _registry.Register(new TestCodec("empty")
        {
            Encode = (request, _) =>
            {
                if (createEmpty) File.WriteAllBytes(request.DestFilePath, []);
                return Task.FromResult(new CodecEncodeResult(true, false));
            },
        });

        var error = await Record.ExceptionAsync(() => CodecEncodePipeline.TryEncodeAsync(
            _registry, photo, Destination, null, 90, TestContext.Current.CancellationToken));

        Assert.True(File.Exists(Destination));
        Assert.Equal("original", File.ReadAllText(Destination));
        Assert.IsType<IOException>(error);
        Assert.Equal(Destination, Assert.Single(Directory.GetFiles(_directory.FullName)));
    }


    /// <summary>
    /// Creates a small non-square image so a quarter turn is observable.
    /// </summary>
    private static SKImage CreateImage()
    {
        using var bitmap = new SKBitmap(3, 2);
        bitmap.Erase(SKColors.Red);
        return SKImage.FromBitmap(bitmap);
    }


    /// <summary>
    /// Releases this test's registry and private output files.
    /// </summary>
    public void Dispose()
    {
        _registry.Dispose();
        _directory.Delete(recursive: true);
    }
}

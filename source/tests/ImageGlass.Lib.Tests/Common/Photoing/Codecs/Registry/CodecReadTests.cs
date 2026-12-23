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
using ImageGlass.Common.Photoing;
using ImageGlass.Common.ServiceProviders.FileSearchService;
using SkiaSharp;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Codecs.Registry;


public class CodecReadTests
{
    /// <summary>
    /// The same SVG can use vector rendering or fall back to raster decoding.
    /// </summary>
    [Fact]
    public void SelectDecodeCodec_RespectsVectorPreferenceForEachRequest()
    {
        using var registry = new CodecRegistry();
        using var metadata = Metadata("drawing.svg");
        metadata.IsVector = true;
        var svg = registry.SelectMetadataCodec(metadata.FilePath);
        Assert.NotNull(svg);
        Assert.Equal("svg.skia", svg.CodecId);

        Assert.NotSame(svg, registry.SelectDecodeCodec(metadata, new()));
        Assert.Same(svg, registry.SelectDecodeCodec(metadata, new() { EnableVectorRenderer = true }));
    }


    /// <summary>
    /// A preview or unsupported display profile changes the decoder for the same valid PNG.
    /// </summary>
    [Fact]
    public void SelectDecodeCodec_RespectsPreviewAndProfileRequirements()
    {
        using var registry = new CodecRegistry();
        var directory = Directory.CreateTempSubdirectory("ig-probe-");
        try
        {
            var path = Path.Combine(directory.FullName, "pixel.png");
            using var bitmap = new SKBitmap(1, 1);
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, png.ToArray());
            using var metadata = new PhotoMetadata(path) { FrameCount = 1 };

            var normal = new CodecSelectionContext { IsDestColorProfileSupported = true };
            var preview = new CodecSelectionContext { IsDestColorProfileSupported = true, LoadOtherThumbnailOnly = true };
            Assert.Same(registry.FallbackDecodeCodec, registry.SelectDecodeCodec(metadata, new()));
            Assert.Same(registry.FallbackDecodeCodec, registry.SelectDecodeCodec(metadata, preview));
            Assert.Equal("skiasharp", registry.SelectDecodeCodec(metadata, normal)?.CodecId);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }


    /// <summary>
    /// Two .raw files can belong to different codecs even when the first winner accepts both (#2505).
    /// </summary>
    [Fact]
    public async Task Read_ProbesEachFileWithTheSameExtension()
    {
        using var registry = new CodecRegistry();
        var specialized = new TestCodec("specialized")
        {
            MatchesMetadata = path => path == "camera.raw",
            MatchesDecode = (meta, _) => meta.FilePath == "camera.raw",
            ReadMetadata = (path, _, _) => Metadata(path, 2),
            Decode = (_, _, _, _) => new() { CodecId = "specialized" },
        };
        var generic = new TestCodec("generic")
        {
            ReadMetadata = (path, _, _) => Metadata(path, 1),
            Decode = (_, _, _, _) => new() { CodecId = "generic" },
        };
        registry.Register(specialized);
        registry.Register(generic);

        var token = TestContext.Current.CancellationToken;
        foreach (var path in new[] { "other.raw", "camera.raw", "other.raw" })
        {
            var expected = path == "camera.raw" ? specialized : generic;
            Assert.Same(expected, registry.SelectMetadataCodec(path));
            using var metadata = await registry.LoadMetadataAsync(path, token: token);
            Assert.NotNull(metadata);
            Assert.Equal(path == "camera.raw" ? 2u : 1u, metadata.FrameCount);

            Assert.Same(expected, registry.SelectDecodeCodec(metadata, new()));
            using var result = await registry.DecodeAsync(metadata, new(), new(), token);
            Assert.NotNull(result);
            Assert.Equal(expected.CodecId, result.CodecId);
            Assert.Same(expected, result.Codec);
        }
    }


    /// <summary>
    /// A decline after a successful probe passes the original inputs to the next codec (#2505).
    /// </summary>
    [Fact]
    public async Task Read_ExplicitDeclineFallsThroughAndRecordsActualDecoder()
    {
        using var registry = new CodecRegistry();
        var token = TestContext.Current.CancellationToken;
        var options = new PhotoReadOptions { FrameIndex = 3 };
        var context = new CodecSelectionContext { LoadRawThumbnailOnly = true, PreviewMinWidth = 200 };
        var declines = 0;
        registry.Register(new TestCodec("declines")
        {
            ReadMetadata = (_, _, _) =>
            {
                declines++;
                throw new CodecDeclinedException("Unsupported");
            },
            Decode = (_, _, _, _) =>
            {
                declines++;
                throw new CodecDeclinedException("NotImplemented");
            },
        });
        var winner = new TestCodec("winner")
        {
            ReadMetadata = (path, readOptions, ct) =>
            {
                Assert.Same(options, readOptions);
                Assert.Equal(token, ct);
                return Metadata(path, 4);
            },
            Decode = (meta, readOptions, selection, ct) =>
            {
                Assert.Equal("photo.raw", meta.FilePath);
                Assert.Same(options, readOptions);
                Assert.Same(context, selection);
                Assert.Equal(token, ct);
                return new CodecDecodeResult();
            },
        };
        registry.Register(winner);

        using var metadata = await registry.LoadMetadataAsync("photo.raw", options, token);
        Assert.NotNull(metadata);
        using var result = await registry.DecodeAsync(metadata, options, context, token);

        Assert.NotNull(result);
        Assert.Same(winner, result.Codec);
        Assert.Equal(2, declines);
    }


    /// <summary>
    /// A corrupt file or cancelled read must not be retried with another codec.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Read_PropagatesFailuresAndCancellation(bool cancelled)
    {
        using var registry = new CodecRegistry();
        using var metadata = Metadata("photo.raw");
        Exception error = cancelled ? new OperationCanceledException() : new InvalidDataException();
        registry.Register(new TestCodec("fails")
        {
            ReadMetadata = (_, _, _) => throw error,
            Decode = (_, _, _, _) => throw error,
        });
        registry.Register(new TestCodec("unexpected"));
        var token = TestContext.Current.CancellationToken;

        Assert.Same(error, await Record.ExceptionAsync(() => registry.LoadMetadataAsync("photo.raw", token: token)));
        Assert.Same(error, await Record.ExceptionAsync(() => registry.DecodeAsync(metadata, new(), new(), token)));
    }


    /// <summary>
    /// Cancellation during a decline stops the next probe.
    /// </summary>
    [Fact]
    public async Task DecodeAsync_ChecksCancellationBetweenCandidates()
    {
        using var registry = new CodecRegistry();
        using var metadata = Metadata("photo.raw");
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        registry.Register(new TestCodec("first")
        {
            Decode = (_, _, _, _) =>
            {
                cancel.Cancel();
                throw new CodecDeclinedException("Unsupported");
            },
        });
        registry.Register(new TestCodec("next"));

        var ex = await Assert.ThrowsAsync<OperationCanceledException>(
            () => registry.DecodeAsync(metadata, new(), new(), cancel.Token));
        Assert.Equal(cancel.Token, ex.CancellationToken);
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => registry.LoadMetadataAsync("photo.raw", token: cancel.Token));
    }


    /// <summary>
    /// No matching codec leaves the caller free to apply its fallback.
    /// </summary>
    [Fact]
    public async Task Read_NoMatchReturnsNull()
    {
        using var registry = new CodecRegistry();
        using var metadata = new PhotoMetadata();
        var token = TestContext.Current.CancellationToken;

        Assert.Null(registry.SelectMetadataCodec(string.Empty));
        Assert.Null(registry.SelectDecodeCodec(metadata, new()));
        Assert.Null(await registry.LoadMetadataAsync(string.Empty, token: token));
        Assert.Null(await registry.DecodeAsync(metadata, new(), new(), token));
    }


    /// <summary>
    /// Preview ownership requires both an advertised extension and a successful file probe.
    /// </summary>
    [Fact]
    public void IsDecodingFileOwnedByPlugin_ChecksExtensionThenFileAndContext()
    {
        using var registry = new CodecRegistry();
        using var camera = Metadata("camera.raw");
        using var other = Metadata("other.raw");
        using var png = Metadata("photo.png");
        var context = new CodecSelectionContext { PreviewMinHeight = 300, PreviewMinWidth = 400 };
        var probes = 0;
        var codec = new TestCodec("camera")
        {
            DecodingExtensions = [".RAW"],
            MatchesDecode = (meta, selection) =>
            {
                probes++;
                return meta == camera && selection == context;
            },
        };
        registry.Register(codec);

        Assert.False(registry.IsDecodingFileOwnedByPlugin(null, context));
        Assert.False(registry.IsDecodingFileOwnedByPlugin(png, context));
        Assert.Equal(0, probes);
        Assert.False(registry.IsDecodingFileOwnedByPlugin(other, context));
        Assert.False(registry.IsDecodingFileOwnedByPlugin(camera, new()));
        Assert.True(registry.IsDecodingFileOwnedByPlugin(camera, context));
        Assert.Equal(3, probes);

        registry.Unregister(codec);
        Assert.False(registry.IsDecodingFileOwnedByPlugin(camera, context));
    }


    /// <summary>
    /// Supplies an enumerated file without depending on the machine's sample images.
    /// </summary>
    private static PhotoMetadata Metadata(string path, uint count = 1)
    {
        var entry = new FileSearchEntry(path, 128, default, default, default, FileAttributes.Normal);
        return new PhotoMetadata(entry) { FrameCount = count };
    }
}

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
using ImageGlass.Common;
using ImageGlass.Common.Extensions;
using ImageGlass.Common.Photoing;
using ImageGlass.Common.ServiceProviders;
using ImageGlass.Common.Types;
using SkiaSharp;
using Svg;
using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Codecs.SvgCodecs;


[CollectionDefinition(DisableParallelization = true)]
public sealed class SvgSettingsCollection;


[Collection<SvgSettingsCollection>]
public class SvgCodecTests : IDisposable
{
    private readonly Config _originalConfig = Core.Config;


    /// <summary>
    /// Restore the application settings after each SVG policy test.
    /// </summary>
    public void Dispose() => Core.Config = _originalConfig;


    /// <summary>
    /// Only persisted settings and the Settings UI may opt into external resource loading.
    /// </summary>
    [Fact]
    public void ExternalResources_DefaultOffAndRequireExplicitOptIn()
    {
        var type = new ConfigJsonContext(BHelper.CreateJsonOptions()).Config;
        var config = JsonSerializer.Deserialize("{}", type)!;
        Assert.False(config.EnableSvgExternalResources);
        Config.ApplyCliOverrides(config, ["-p:EnableSvgExternalResources=true"]);
        Assert.Empty(Config.ApplyJsonOverrides(config, """{"enableSvgExternalResources":true}"""));
        Assert.Empty(Config.ApplyJsonOverrides(config, $$"""{"{{(int)ConfigId.EnableSvgExternalResources}}":true}"""));
        Assert.False(config.EnableSvgExternalResources);

        config.EnableSvgExternalResources = true;
        var saved = JsonSerializer.SerializeToElement(config, type);
        Assert.True(saved.Deserialize(type)!.EnableSvgExternalResources);
    }


    private const string Markup = """
        <svg xmlns="http://www.w3.org/2000/svg" width="80" height="30">
            <rect width="80" height="30" fill="red"/>
        </svg>
        """;


    /// <summary>
    /// Extension checks accept compressed and mixed-case SVG paths.
    /// </summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData(" ", false)]
    [InlineData("image.SvG", true)]
    [InlineData("image.svgZ", true)]
    [InlineData("image.svg.png", false)]
    [InlineData("folder.svg/image", false)]
    public void IsSvgFile_MatchesTheFinalExtension(string? path, bool expected)
    {
        using var codec = new SvgCodecAdapter();
        Assert.Equal(expected, SvgCodec.IsSvgFile(path));
        Assert.Equal(expected, codec.CanLoadMetadata(path!));
    }


    /// <summary>
    /// A raster preview rounds the shorter side up and never enlarges the vector.
    /// </summary>
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 1, 1)]
    [InlineData(25, 25, 10)]
    [InlineData(100, 80, 30)]
    public void RasterizeThumbnail_UsesIntrinsicBounds(int limit, int width, int height)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(Markup));
        using var svg = SvgCodec.LoadSvg(stream);
        Assert.Equal(new Size(80, 30), SvgCodec.GetIntrinsicSize(svg.Picture!));

        using var image = SvgCodec.RasterizeThumbnail(svg.Picture!, limit);
        if (limit == 0)
        {
            Assert.Null(image);
            return;
        }

        Assert.NotNull(image);
        Assert.Equal((width, height), (image.Width, image.Height));
        using var pixels = SKBitmap.FromImage(image);
        var corner = pixels.GetPixel(0, 0);
        Assert.Equal((255, 0, 0), ((int)corner.Red, (int)corner.Green, (int)corner.Blue));
        Assert.True(corner.Alpha > 0);
    }


    /// <summary>
    /// The opt-in affects linked images without changing embedded or same-document content.
    /// </summary>
    [Theory]
    [InlineData("svg", false)]
    [InlineData("svgz", false)]
    [InlineData("stream", false)]
    [InlineData("svg", true)]
    [InlineData("svgz", true)]
    [InlineData("stream", true)]
    public void LoadSvg_RespectsExternalResourceSetting(string input, bool enabled)
    {
        Core.Config = new Config { EnableSvgExternalResources = enabled };
        using var files = new PhotoTestFiles();
        var png = files.Png();
        var uri = new Uri(png).AbsoluteUri;
        var data = Convert.ToBase64String(File.ReadAllBytes(png));
        var markup = $"""
            <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="24" height="3">
                <defs><rect id="box" width="6" height="3" fill="blue"/></defs>
                <use href="#box"/>
                <image x="6" width="6" height="3" href="data:image/png;base64,{data}"/>
                <image x="12" width="6" height="3" href="{uri}"/>
                <image x="18" width="6" height="3" xlink:href="test.png"/>
            </svg>
            """;

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(markup));
        using var svg = input == "stream"
            ? SvgCodec.LoadSvg(stream)
            : SvgCodec.LoadSvg(WriteSvg(files, input, markup));
        var policy = enabled ? SvgExternalResourcePolicy.Enabled : SvgExternalResourcePolicy.SameDocumentAndDataOnly;
        Assert.Equal(policy, svg.SourceDocument!.LoadOptions.ExternalResources);
        using var image = SvgCodec.RasterizeThumbnail(svg.Picture!, 24);
        using var pixels = SKBitmap.FromImage(image);
        Assert.Equal(SKColors.Blue, pixels.GetPixel(2, 1));
        Assert.Equal(SKColors.Red, pixels.GetPixel(8, 1));
        // Svg.Skia may draw a broken-image placeholder for a blocked reference.
        Assert.Equal(enabled, pixels.GetPixel(14, 1) == SKColors.Red);
        if (input != "stream") Assert.Equal(enabled, pixels.GetPixel(20, 1) == SKColors.Red);
    }


    /// <summary>
    /// Metadata probes and rendering may contact external hosts only after opt-in.
    /// </summary>
    [Theory]
    [InlineData("svg", false)]
    [InlineData("svgz", false)]
    [InlineData("svg", true)]
    [InlineData("svgz", true)]
    public async Task LoadAsync_RespectsNetworkOptIn(string extension, bool enabled)
    {
        Core.Config = new Config { EnableSvgExternalResources = enabled };
        using var files = new PhotoTestFiles();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var host = $"http://{listener.LocalEndpoint}";
        var path = WriteSvg(files, extension, $"""
            <svg xmlns="http://www.w3.org/2000/svg" width="20" height="10">
                <image href="{host}/image.png" width="10" height="10"/>
                <use href="{host}/icons.svg#icon"/>
                <rect x="10" width="10" height="10" fill="blue"/>
            </svg>
            """);

        var token = TestContext.Current.CancellationToken;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var connections = CountConnectionsAsync(listener, stop.Token);
        try
        {
            using var meta = await SkiaCodec.LoadMetadataAsync(path, token: token);
            Assert.Equal((20u, 10u), (meta.Width, meta.Height));
            using var decoded = await SkiaCodec.LoadAsync(meta, new(), token);
            using var pixels = SKBitmap.FromImage(decoded.VectorSource!.RasterizedFallback!);
            Assert.Equal(SKColors.Blue, pixels.GetPixel(15, 5));
        }
        finally
        {
            await stop.CancelAsync();
        }
        Assert.Equal(enabled, await connections > 0);
    }


    /// <summary>
    /// Close unexpected connections immediately so a regression cannot stall the decoder.
    /// </summary>
    private static async Task<int> CountConnectionsAsync(TcpListener listener, CancellationToken token)
    {
        var count = 0;
        try
        {
            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync(token);
                count++;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return count; }
    }


    /// <summary>
    /// Writes the same drawing as plain or gzip-compressed SVG.
    /// </summary>
    private static string WriteSvg(PhotoTestFiles files, string extension, string markup)
    {
        var path = files.FileName($"drawing.{extension}");
        using var output = File.Create(path);
        using Stream? gzip = extension == "svgz" ? new GZipStream(output, CompressionMode.Compress) : null;
        (gzip ?? output).Write(Encoding.UTF8.GetBytes(markup));
        return path;
    }


    /// <summary>
    /// Nonzero picture origins are translated into the thumbnail's own coordinate space.
    /// </summary>
    [Fact]
    public void RasterizeThumbnail_HandlesOffsetBounds()
    {
        using var recorder = new SKPictureRecorder();
        var bounds = new SKRect(50, 60, 70, 70);
        var canvas = recorder.BeginRecording(bounds);
        using var paint = new SKPaint { Color = SKColors.Blue };
        canvas.DrawRect(bounds, paint);
        using var picture = recorder.EndRecording();

        using var image = SvgCodec.RasterizeThumbnail(picture, 10);
        using var bitmap = SKBitmap.FromImage(image);
        Assert.Equal((10, 5), (bitmap.Width, bitmap.Height));
        Assert.Equal(SKColors.Blue, bitmap.GetPixel(2, 2));
    }


    /// <summary>
    /// Vector rendering requires both the user's preference and metadata identifying an SVG.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DecodeAsync_RetainsTheVectorAndOwnsItsFallback(bool animated)
    {
        using var files = new PhotoTestFiles();
        var path = files.FileName("test.svg");
        var markup = animated
            ? Markup.Replace("/>", "><animate attributeName='x' from='0' to='10' dur='1s'/></rect>")
            : Markup;
        File.WriteAllText(path, markup);
        using var adapter = new SvgCodecAdapter();
        var token = TestContext.Current.CancellationToken;
        using var meta = await adapter.LoadMetadataAsync(path, cancellationToken: token);
        Assert.True(meta.IsVector);
        Assert.Equal(animated, meta.CanAnimate);
        Assert.True(meta.HasAlpha);
        Assert.Equal((80u, 30u), (meta.OriginalWidth, meta.OriginalHeight));
        var context = new CodecSelectionContext { EnableVectorRenderer = true };
        Assert.False(adapter.CanDecode(meta, new()));
        Assert.True(adapter.CanDecode(meta, context));

        using var decoded = await adapter.DecodeAsync(meta, new(), context, token);
        var source = Assert.IsType<SkiaVectorSource>(decoded.VectorSource);
        Assert.Equal(CodecContentKind.Vector, decoded.ContentKind);
        Assert.Equal(animated, source.HasAnimations);
        Assert.Equal(new Size(80, 30), source.IntrinsicSize);
        Assert.Same(source.SvgDocument!.Picture, source.VectorPicture);
        var fallback = Assert.IsType<SKImage>(source.RasterizedFallback);
        decoded.Dispose();
        Assert.True(fallback.IsDisposed());
        Assert.Null(source.SvgDocument);
        Assert.Null(source.VectorPicture);
    }


    /// <summary>
    /// Neither the viewer nor the gallery needs the file again after metadata was read.
    /// </summary>
    [Theory]
    [InlineData("svg", true, 40)]
    [InlineData("svgz", false, 120)]
    public async Task LoadAsync_SharesTheFirstFrameAcrossRequestOrder(string extension, bool galleryFirst, int size)
    {
        Core.Config = new Config { EnableVectorRenderer = true };
        using var files = new PhotoTestFiles();
        var path = WriteSvg(files, extension, Markup);
        using var photo = new Photo(path);
        var token = TestContext.Current.CancellationToken;
        SKImage? early = null;
        await photo.LoadAsync(true, async e =>
        {
            if (e.State != PhotoState.Preview) return;
            File.Delete(path);
            if (!galleryFirst) return;

            using var request = photo.BeginSvgLoad();
            early = await photo.GetThumbnailAsync(request, size, token, true);
        });

        Assert.Null(photo.Error);
        var source = Assert.IsType<SkiaVectorSource>(photo.Bitmap);
        Assert.Equal(new Size(80, 30), source.IntrinsicSize);
        var fallback = Assert.IsType<SKImage>(source.RasterizedFallback);
        Assert.Equal((80, 30), (fallback.Width, fallback.Height));
        using var document = source.SvgDocument;
        source.SvgDocument = null;
        SKImageRef? viewer = null;
        SKImageRef.Set(ref viewer, fallback, source.FallbackRef);
        try
        {
            using var request = photo.BeginSvgLoad();
            using var thumb = galleryFirst ? early : await photo.GetThumbnailAsync(request, size, token, true);
            Assert.NotNull(thumb);
            Assert.NotSame(fallback, thumb);
            Assert.Equal(galleryFirst ? (40, 15) : (80, 30), (thumb.Width, thumb.Height));
            photo.UnloadBitmap();
            Assert.False(fallback.IsDisposed());
            using var pixels = SKBitmap.FromImage(thumb);
            Assert.Equal(SKColors.Red, pixels.GetPixel(10, 5));
        }
        finally
        {
            SKImageRef.Set(ref viewer, null);
        }
        Assert.True(fallback.IsDisposed());
    }


    /// <summary>
    /// A gallery request can finish after navigation frees the viewer's vector source.
    /// </summary>
    [Fact]
    public async Task GetThumbnailAsync_KeepsTheFirstFrameUntilTheLastRequestEnds()
    {
        Core.Config = new Config { EnableVectorRenderer = true };
        using var files = new PhotoTestFiles();
        var path = WriteSvg(files, "svg", Markup);
        using var photo = new Photo(path);
        var token = TestContext.Current.CancellationToken;
        SKImage fallback;
        using (var gallery = photo.BeginSvgLoad())
        {
            await photo.LoadAsync(true);
            File.Delete(path);
            var source = Assert.IsType<SkiaVectorSource>(photo.Bitmap);
            fallback = Assert.IsType<SKImage>(source.RasterizedFallback);
            photo.UnloadBitmap();

            Assert.False(fallback.IsDisposed());
            using var thumb = await photo.GetThumbnailAsync(gallery, 40, token, true);
            Assert.NotNull(thumb);
            Assert.Equal((40, 15), (thumb.Width, thumb.Height));
        }
        Assert.True(fallback.IsDisposed());
    }


    /// <summary>
    /// A gallery-only request releases its document and a later load sees the changed file.
    /// </summary>
    [Fact]
    public async Task GetThumbnailAsync_ReleasesTheDocumentAfterThumbnailOnlyLoad()
    {
        Core.Config = new Config { EnableVectorRenderer = true };
        using var files = new PhotoTestFiles();
        var path = WriteSvg(files, "svg", Markup);
        using var photo = new Photo(path);
        var token = TestContext.Current.CancellationToken;
        var request = Assert.IsType<SvgLoad>(photo.BeginSvgLoad());
        using (request)
        {
            await photo.LoadMetadataAsync(true, token: token);
            File.Delete(path);
            using var thumb = await photo.GetThumbnailAsync(request, 40, token, true);
            Assert.NotNull(thumb);
            Assert.Equal((40, 15), (thumb.Width, thumb.Height));
        }
        using var next = photo.BeginSvgLoad();
        Assert.NotSame(request, next);
        Assert.Null(photo.Bitmap);

        File.WriteAllText(path, Markup.Replace("red", "blue"));
        await photo.LoadAsync(true);
        var source = Assert.IsType<SkiaVectorSource>(photo.Bitmap);
        using var pixels = SKBitmap.FromImage(source.RasterizedFallback);
        Assert.Equal(SKColors.Blue, pixels.GetPixel(10, 5));
    }


    /// <summary>
    /// A thumbnail requested directly from the provider survives disposal of the vector decode result.
    /// </summary>
    [Fact]
    public async Task GetThumbnailAsync_ReturnsVectorPixelsFromTheRegistry()
    {
        Core.Config = new Config { EnableVectorRenderer = true };
        using var files = new PhotoTestFiles();
        var path = WriteSvg(files, "svg", Markup);
        var token = TestContext.Current.CancellationToken;
        using var meta = await SvgCodec.LoadMetadataAsync(path, token);
        using var thumb = await new PhotoPreviewProvider().GetThumbnailAsync(meta, 40, token);
        Assert.NotNull(thumb);
        Assert.Equal((40, 15), (thumb.Width, thumb.Height));
        using var pixels = SKBitmap.FromImage(thumb);
        Assert.Equal(SKColors.Red, pixels.GetPixel(10, 5));
    }


    /// <summary>
    /// Changing resource permissions between metadata and decode invalidates the prepared document.
    /// </summary>
    [Fact]
    public async Task LoadAsync_DoesNotReuseAnOptedInDocumentAfterOptOut()
    {
        Core.Config = new Config { EnableSvgExternalResources = true };
        using var files = new PhotoTestFiles();
        using var photo = new Photo(WriteSvg(files, "svg", Markup));
        await photo.LoadAsync(true, e =>
        {
            if (e.State == PhotoState.Preview) Core.Config.EnableSvgExternalResources = false;
            return Task.CompletedTask;
        });
        var source = Assert.IsType<SkiaVectorSource>(photo.Bitmap);
        Assert.Equal(SvgExternalResourcePolicy.SameDocumentAndDataOnly,
            source.SvgDocument!.SourceDocument!.LoadOptions.ExternalResources);
    }


    /// <summary>
    /// Bad vector markup leaves an identifiable file without fabricated dimensions.
    /// </summary>
    [Fact]
    public async Task LoadMetadataAsync_HandlesMalformedMarkup()
    {
        using var files = new PhotoTestFiles();
        var path = files.FileName("broken.svg");
        File.WriteAllText(path, "<svg");
        using var meta = await SkiaCodec.LoadMetadataAsync(path, token: TestContext.Current.CancellationToken);
        Assert.True(meta.IsVector);
        Assert.Equal((0u, 0u), (meta.Width, meta.Height));
        Assert.False(meta.CanAnimate);
    }
}

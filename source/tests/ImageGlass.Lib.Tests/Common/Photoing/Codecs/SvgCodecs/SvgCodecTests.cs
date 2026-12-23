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
using ImageGlass.Common.Extensions;
using ImageGlass.Common.Photoing;
using SkiaSharp;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Codecs.SvgCodecs;


public class SvgCodecTests
{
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

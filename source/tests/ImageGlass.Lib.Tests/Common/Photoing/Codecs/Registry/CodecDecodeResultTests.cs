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
using Svg.Skia;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Codecs.Registry;


public class CodecDecodeResultTests
{
    /// <summary>
    /// An empty decoder output has no owned content or implicit display conversions.
    /// </summary>
    [Fact]
    public void FromSkiaOutput_EmptyResultHasNeutralDefaults()
    {
        using var metadata = new PhotoMetadata();
        using var output = new SkiaDecoderOutput();
        using var result = CodecDecodeResultFactory.FromSkiaOutput("empty", output, metadata);

        Assert.Equal(CodecContentKind.None, result.ContentKind);
        Assert.Equal(1, result.DecodeScale);
        Assert.False(result.IsHdr);
        Assert.False(result.HasEmbeddedColorProfile);
        Assert.False(result.HasBakedDisplayProfile);
        Assert.False(result.PreferDirectRender);
        Assert.Null(result.Codec);
    }


    /// <summary>
    /// Raster output transfers the decoded image and preserves scaling and color metadata.
    /// </summary>
    [Fact]
    public void FromSkiaOutput_TransfersRasterOwnership()
    {
        using var metadata = new PhotoMetadata
        {
            HdrTransferFn = HdrTransferFunction.PQ,
            SkiaColorSpace = SKColorSpace.CreateSrgb(),
        };
        using var bitmap = new SKBitmap(4, 2);
        var image = SKImage.FromBitmap(bitmap);
        using var output = new SkiaDecoderOutput { SingleFrame = image, Size = new Size(4, 2), DecodeScale = 0.5 };
        using var result = CodecDecodeResultFactory.FromSkiaOutput("raster", output, metadata);

        Assert.Null(output.SingleFrame);
        output.Dispose();
        Assert.False(image.IsDisposed());
        Assert.Same(image, result.SingleFrame);
        Assert.Equal("raster", result.CodecId);
        Assert.Equal(CodecContentKind.StaticRaster, result.ContentKind);
        Assert.Equal(new Size(4, 2), result.Size);
        Assert.Equal(0.5, result.DecodeScale);
        Assert.True(result.IsHdr);
        Assert.True(result.HasEmbeddedColorProfile);
        Assert.False(result.PreferDirectRender);

        result.Dispose();
        Assert.Null(result.SingleFrame);
        Assert.True(image.IsDisposed());
    }


    /// <summary>
    /// Vector content takes precedence while the original output retains its extra raster.
    /// </summary>
    [Fact]
    public void FromSkiaOutput_PrefersVectorAndReleasesFallbackWithIt()
    {
        using var bitmap = new SKBitmap(3, 2);
        var fallback = SKImage.FromBitmap(bitmap);
        var vector = new SkiaVectorSource(new SKSvg(), new Size(3, 2), fallback);
        using var metadata = new PhotoMetadata();
        using var output = new SkiaDecoderOutput { VectorSource = vector, SingleFrame = SKImage.FromBitmap(bitmap) };

        using var result = CodecDecodeResultFactory.FromSkiaOutput("svg", output, metadata);

        Assert.Equal(CodecContentKind.Vector, result.ContentKind);
        Assert.True(result.PreferDirectRender);
        Assert.Same(vector, result.VectorSource);
        Assert.Null(output.VectorSource);
        Assert.Null(result.SingleFrame);
        Assert.NotNull(output.SingleFrame);
        output.Dispose();
        Assert.False(vector.IsDisposed);
        result.Dispose();
        Assert.Null(result.VectorSource);
        Assert.True(vector.IsDisposed);
        Assert.True(fallback.IsDisposed());
    }


    /// <summary>
    /// The result owns the animator while the registry retains ownership of its codec.
    /// </summary>
    [Fact]
    public void FromSkiaOutput_TransfersAnimatorAndBorrowsCodec()
    {
        using var bitmap = new SKBitmap(2, 2);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var animator = new SkiaAnimator(SKCodec.Create(encoded), [new SKCodecFrameInfo { Duration = 50 }]);
        using var metadata = new PhotoMetadata();
        using var output = new SkiaDecoderOutput { Animator = animator, SingleFrame = SKImage.FromBitmap(bitmap) };
        using var codec = new TestCodec("animation");

        using var result = CodecDecodeResultFactory.FromSkiaOutput(codec.CodecId, output, metadata);
        result.Codec = codec;

        Assert.Equal(CodecContentKind.Animation, result.ContentKind);
        Assert.Null(output.Animator);
        Assert.NotNull(output.SingleFrame);
        output.Dispose();
        Assert.Same(animator, result.Animator);
        Assert.False(animator.IsDisposed);
        result.Dispose();
        Assert.True(animator.IsDisposed);
        Assert.Null(result.Animator);
        Assert.Equal(0, codec.DisposeCount);
    }
}

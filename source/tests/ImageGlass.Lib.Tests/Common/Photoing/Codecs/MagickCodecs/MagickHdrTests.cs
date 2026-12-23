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
using ImageMagick;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Codecs.MagickCodecs;


public class MagickHdrTests
{
    private static ReadOnlySpan<byte> PngSignature => [137, 80, 78, 71, 13, 10, 26, 10];


    /// <summary>
    /// Lossy JXL drops the source HDR profile, while other encoders keep the requested quality.
    /// </summary>
    [Theory]
    [InlineData(".JxL", HdrTransferFunction.PQ, 80, 100)]
    [InlineData(".jxl", HdrTransferFunction.HLG, 100, 100)]
    [InlineData(".jxl", HdrTransferFunction.None, 75, 75)]
    [InlineData(".avif", HdrTransferFunction.PQ, 80, 80)]
    public void ResolveHdrSafeQuality_PreservesJxlColorEncoding(string extension, HdrTransferFunction fn, uint quality, uint expected)
    {
        using var meta = new PhotoMetadata { HdrTransferFn = fn };
        Assert.Equal(expected, MagickCodec.ResolveHdrSafeQuality__(meta, extension, quality));
    }


    /// <summary>
    /// Floating-point image formats default to a wide linear encoding.
    /// </summary>
    [Theory]
    [InlineData("a.exr")]
    [InlineData("a.HDR")]
    [InlineData("a.jxr")]
    [InlineData("a.wdp")]
    public void DetectHdrInfo_RecognizesLinearFormats(string name)
    {
        using var files = new PhotoTestFiles();
        using var meta = Detect(files, name, []);
        Assert.Equal(HdrTransferFunction.Linear, meta.HdrTransferFn);
        Assert.True(meta.IsWideGamut);
    }


    /// <summary>
    /// Gain maps on an SDR base must bypass tone mapping.
    /// </summary>
    [Theory]
    [InlineData("hdrgm:Version='1.0'", true)]
    [InlineData("HDRGainMap", true)]
    [InlineData("hdrgm:Version='1.0' hdrgm:BaseRenditionIsHDR='False'", true)]
    [InlineData("hdrgm:Version='1.0' hdrgm:BaseRenditionIsHDR='True'", false)]
    [InlineData("hdrgm:Version='1.0' <hdrgm:BaseRendition>HDR", false)]
    [InlineData("ordinary image", false)]
    public void DetectHdrInfo_DistinguishesGainMapBaseLayers(string xmp, bool gainMap)
    {
        using var files = new PhotoTestFiles();
        using var meta = Detect(files, "base.jpg", System.Text.Encoding.UTF8.GetBytes(xmp));
        Assert.Equal(gainMap ? HdrTransferFunction.GainMap : HdrTransferFunction.None, meta.HdrTransferFn);
    }


    /// <summary>
    /// PNG color primaries are independent of the transfer characteristics.
    /// </summary>
    [Theory]
    [InlineData(9, 16, HdrTransferFunction.PQ, true)]
    [InlineData(1, 18, HdrTransferFunction.HLG, false)]
    [InlineData(11, 13, HdrTransferFunction.None, true)]
    [InlineData(1, 13, HdrTransferFunction.None, false)]
    public void DetectHdrInfo_ReadsPngColorEncoding(byte primaries, byte transfer, HdrTransferFunction expected, bool wide)
    {
        using var files = new PhotoTestFiles();
        using var meta = Detect(files, "colors.png", [.. PngSignature, .. Chunk("cICP"u8, [primaries, transfer, 0, 1])]);
        Assert.Equal(expected, meta.HdrTransferFn);
        Assert.Equal(wide, meta.IsWideGamut);
    }


    /// <summary>
    /// A plausible MaxCLL wins over mastering luminance regardless of chunk order.
    /// </summary>
    [Theory]
    [InlineData("cLLi", 100, 100)]
    [InlineData("cLLI", 1200, 1200)]
    [InlineData("cLLi", 99, 800)]
    [InlineData("cLLi", 10000, 800)]
    public void DetectHdrInfo_UsesPngPeakInNits(string chunk, uint maxCll, double expected)
    {
        using var files = new PhotoTestFiles();
        using var meta = Detect(files, "peak.png",
            [.. PngSignature, .. Chunk("cICP"u8, [9, 16, 0, 1]),
                .. Chunk("mDCV"u8, [.. new byte[16], .. BigEndian(800 * 10000), 0, 0, 0, 0]),
                .. Chunk(System.Text.Encoding.ASCII.GetBytes(chunk), [.. BigEndian(maxCll * 10000), 0, 0, 0, 0])]);
        Assert.Equal(expected, meta.ContentPeakNits);
    }


    /// <summary>
    /// Truncated or undersized PNG chunks must not read into the CRC or the next chunk.
    /// </summary>
    [Fact]
    public void DetectHdrInfo_IgnoresMalformedPngChunks()
    {
        using var files = new PhotoTestFiles();
        using var truncated = Detect(files, "truncated.png", [.. PngSignature, 0, 0, 0, 4, .. "cICP"u8, 9, 16, 0, 1]);
        using var shortData = Detect(files, "short.png", [.. PngSignature, .. Chunk("cICP"u8, [9, 16])]);
        using var shortPeak = Detect(files, "peak.png",
            [.. PngSignature, .. Chunk("cICP"u8, [9, 16, 0, 1]), .. Chunk("cLLi"u8, BigEndian(500 * 10000))]);
        Assert.False(truncated.IsHdr);
        Assert.False(shortData.IsHdr);
        Assert.True(shortPeak.IsHdr);
        Assert.Equal(0, shortPeak.ContentPeakNits);
    }


    /// <summary>
    /// ISO BMFF stores MaxCLL in whole nits and mastering luminance in ten-thousandths.
    /// </summary>
    [Theory]
    [InlineData("a.avif", 16, 12, HdrTransferFunction.PQ, 1000)]
    [InlineData("a.heif", 18, 12, HdrTransferFunction.HLG, 1000)]
    [InlineData("a.heic", 16, 11, HdrTransferFunction.PQ, 600)]
    [InlineData("a.hif", 13, 12, HdrTransferFunction.None, 0)]
    public void DetectHdrInfo_ValidatesIsoBoxSizes(string name, byte transfer, byte clliSize, HdrTransferFunction expected, double peak)
    {
        using var files = new PhotoTestFiles();
        using var meta = Detect(files, name,
            [.. "colrnclx"u8, 0, 12, 0, transfer, 0, 0, 0, clliSize, .. "clli"u8, 3, 232, 0, 0,
                0, 0, 0, 32, .. "mdcv"u8, .. new byte[16], .. BigEndian(600 * 10000), 0, 0, 0, 0]);
        Assert.True(meta.IsWideGamut);
        Assert.Equal(expected, meta.HdrTransferFn);
        Assert.Equal(peak, meta.ContentPeakNits);
    }


    /// <summary>
    /// The same 8x8 Rec. 2020 header works in a bare JXL codestream and both container layouts.
    /// </summary>
    [Theory]
    [InlineData("", 30, 29, HdrTransferFunction.PQ)]
    [InlineData("ftypjxl jxlc", 158, 1, HdrTransferFunction.HLG)]
    [InlineData("ftypJXL jxlp0000", 30, 13, HdrTransferFunction.Linear)]
    public void DetectHdrInfo_ReadsJxlColorEncoding(string prefix, byte first, byte last, HdrTransferFunction expected)
    {
        using var files = new PhotoTestFiles();
        using var meta = Detect(files, "a.jxl",
            [.. System.Text.Encoding.ASCII.GetBytes(prefix), 0xff, 0x0a, 65, 64, 64, first, last]);
        Assert.Equal(expected, meta.HdrTransferFn);
        Assert.True(meta.IsWideGamut);
    }


    /// <summary>
    /// Without a named transfer function, a deep JXL still needs evidence of a wide gamut.
    /// </summary>
    [Theory]
    [InlineData(8, true, false)]
    [InlineData(10, false, false)]
    [InlineData(12, true, true)]
    public void DetectHdrInfo_RequiresDepthAndGamutForJxlFallback(int depth, bool wide, bool hdr)
    {
        using var files = new PhotoTestFiles();
        var path = files.FileName("a.jxl");
        File.WriteAllBytes(path, [0xff, 0x0a]);
        using var meta = new PhotoMetadata(path) { BitsPerChannel = depth, IsWideGamut = wide };
        MagickCodec.DetectHdrInfo(meta);
        Assert.Equal(hdr, meta.IsHdr);
    }


    /// <summary>
    /// A missing image has no pixel pointer and a valid region exposes a native address.
    /// </summary>
    [Fact]
    public void GetPixelsPointer_SupportsSubregions()
    {
        using var image = new MagickImage(MagickColors.Red, 2, 2);
        Assert.Equal(nint.Zero, MagickCodec.GetPixelsPointer(null));
        Assert.NotEqual(nint.Zero, MagickCodec.GetPixelsPointer(image, x: 1, y: 1, width: 1, height: 1));
    }


    /// <summary>
    /// Q16 quantum values are exported as normalized RGBA floats with opaque alpha by default.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ExportHdrPixels_NormalizesColorAndAlpha(bool grayscale, bool alpha)
    {
        using var image = new MagickImage(grayscale ? MagickColors.White : MagickColors.Red, 2, 1);
        if (grayscale) image.ColorSpace = ColorSpace.Gray;
        if (alpha) image.Alpha(AlphaAction.Transparent);
        using var pixels = image.GetPixelsUnsafe();
        using var buffer = MagickCodec.ExportHdrPixels(image, pixels);
        Assert.NotNull(buffer);
        var values = MemoryMarshal.Cast<byte, float>(buffer.AsSpan());
        float[] expected = [1, grayscale ? 1 : 0, grayscale ? 1 : 0, alpha ? 0 : 1];
        Assert.Equal(8, values.Length);
        Assert.Equal(expected, values[..4].ToArray());
        Assert.Equal(expected, values[4..].ToArray());
    }


    /// <summary>
    /// Runs the metadata probe without asking a decoder to parse a partial file.
    /// </summary>
    private static PhotoMetadata Detect(PhotoTestFiles files, string name, byte[] bytes)
    {
        var path = files.FileName(name);
        File.WriteAllBytes(path, bytes);
        var meta = new PhotoMetadata(path);
        MagickCodec.DetectHdrInfo(meta);
        return meta;
    }


    /// <summary>
    /// The header probe skips the four-byte CRC.
    /// </summary>
    private static byte[] Chunk(ReadOnlySpan<byte> type, byte[] data)
        => [.. BigEndian((uint)data.Length), .. type, .. data, 0, 0, 0, 0];


    /// <summary>
    /// Encodes an unsigned field in PNG and ISO box byte order.
    /// </summary>
    private static byte[] BigEndian(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }
}

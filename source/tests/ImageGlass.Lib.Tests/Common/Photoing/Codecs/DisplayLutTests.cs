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
using ImageGlass.Common;
using ImageGlass.Common.Photoing;
using ImageGlass.Common.Printing;
using ImageGlass.Lib.Tests.Common.Extensions;
using ImageGlass.UI.Viewer;
using ImageMagick;
using SkiaSharp;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Codecs;


[Collection<DrawingCollection>]
public sealed class DisplayLutTests(DrawingSession session) : IClassFixture<DrawingSession>, IDisposable
{
    private readonly Config _originalConfig = Core.Config;
    private readonly PhotoTestFiles _files = new();


    /// <summary>
    /// Restores the display settings and removes the test profiles.
    /// </summary>
    public void Dispose()
    {
        Core.Config = _originalConfig;
        Core.UpdateDestColorProfile();
        _files.Dispose();
    }


    /// <summary>
    /// The output table must belong to a valid RGB monitor tag directory.
    /// </summary>
    [Fact]
    public void HasDisplayLut_RejectsUnrelatedTagsAndBrokenOffsets()
    {
        Assert.False(PhotoColorProfile.HasDisplayLut(ColorProfiles.SRGB.ToReadOnlySpan()));
        Assert.False(PhotoColorProfile.HasDisplayLut(ColorProfiles.USWebCoatedSWOP.ToReadOnlySpan()));
        var data = CreateProfile();
        Assert.True(PhotoColorProfile.HasDisplayLut(data));
        Assert.False(PhotoColorProfile.HasDisplayLut(data.AsSpan(0, data.Length - 1)));
        "A2B0"u8.CopyTo(data.AsSpan(132));
        "A2B1"u8.CopyTo(data.AsSpan(144));
        Assert.False(PhotoColorProfile.HasDisplayLut(data));
        "B2A2"u8.CopyTo(data.AsSpan(144));
        Assert.True(PhotoColorProfile.HasDisplayLut(data));
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(148), uint.MaxValue);
        Assert.False(PhotoColorProfile.HasDisplayLut(data));
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(128), uint.MaxValue);
        Assert.False(PhotoColorProfile.HasDisplayLut(data));
    }


    /// <summary>
    /// Only managed SDR stills get the relative table, including untagged stills on explicit opt-in.
    /// </summary>
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public async Task LoadAsync_SelectsRelativeTableOnce(bool tagged, bool always, bool convert)
    {
        SetProfile(always);
        using var photo = new Photo(WriteImage(tagged));
        await photo.LoadAsync(false);
        Assert.Null(photo.Error);
        Assert.Equal(convert ? "magick.net" : "skiasharp", photo.CodecId);
        Assert.Equal(convert, photo.HasBakedDisplayProfile);
        var image = Assert.IsType<SKImage>(photo.Bitmap);
        Assert.Equal(convert ? SKColors.Black : Shadow, Pixel(image));

        var pass = DisplayColorPass.For(photo.Metadata, true);
        await photo.PrepareDisplayFrameAsync(pass, TestContext.Current.CancellationToken);
        Assert.Equal(0, photo.DisplayFrameBytes);
        Assert.Null(await photo.TakeDisplayFrameAsync(image, pass));
    }


    /// <summary>
    /// A photo prefetched for another monitor must be decoded again.
    /// </summary>
    [Fact]
    public async Task LoadAsync_DiscardsBakedPixelsOnProfileChange()
    {
        SetProfile(false);
        using var photo = new Photo(WriteImage(true));
        await photo.LoadAsync(true);
        Assert.Equal(SKColors.Black, Pixel(Assert.IsType<SKImage>(photo.Bitmap)));

        Core.Config.ColorProfile = "sRGB";
        Core.UpdateDestColorProfile();
        using var state = await ShowAsync(photo);
        Assert.Equal("skiasharp", photo.CodecId);
        Assert.True(state.HasExactColorTag);
        Assert.Equal(Shadow, Pixel(state.Image!));
    }


    /// <summary>
    /// Saving and printing must take the source pixels even after a display conversion.
    /// </summary>
    [Fact]
    public async Task DisplayLut_DoesNotReachSaveOrPrint()
    {
        SetProfile(false);
        var token = TestContext.Current.CancellationToken;
        using var photo = new Photo(WriteImage(true));
        await photo.LoadAsync(false);
        var shown = Assert.IsType<SKImage>(photo.Bitmap);
        Assert.Equal(SKColors.Black, Pixel(shown));

        var path = _files.FileName("saved.tif");
        await photo.SaveAsAsync(path, new PhotoTransform(), 100, token: token);
        using var saved = new MagickImage(path);
        Assert.Equal(photo.Metadata.MagickColorProfile!.ToByteArray(), saved.GetColorProfile()?.ToByteArray());
        using var pixels = SkiaCodec.FromMagick(saved);
        Assert.Equal(Shadow, Pixel(pixels!));
        using var export = await photo.DecodeStaticFrameAsync(0, token);
        Assert.Equal(Shadow, Pixel(export!));

        using var print = new PrintSession(await ShowAsync(photo));
        Assert.False(print.State.HasExactColorTag);
        Assert.Equal(SKColors.Black, Pixel(print.State.Image!));
        using var printed = await print.BuildFullImageAsync(0, PrintRegion.WholeImage, token);
        Assert.True(printed?.ColorSpace?.IsSrgb);
        Assert.Equal(Shadow, Pixel(printed!));
    }


    /// <summary>
    /// A second print at a smaller size uses the same resampling as a tagged viewer frame.
    /// </summary>
    [Fact]
    public async Task PrintSession_ResamplesBakedFrameAtRequestedSize()
    {
        SetProfile(false);
        var token = TestContext.Current.CancellationToken;
        using var photo = new Photo(WriteImage(true, 500));
        await photo.LoadAsync(false);
        using var print = new PrintSession(await ShowAsync(photo));
        print.SetItems([0], PrintRegion.WholeImage);
        using var full = await print.BuildFullImageAsync(0, PrintRegion.WholeImage, token);
        Assert.Equal(500, full?.Width);
        using var scaled = await print.GetImageAsync(0, 256, token);
        Assert.Equal(256, scaled?.Image.Width);
    }


    /// <summary>
    /// ISO gain maps without Adobe XMP must stay on the HDR path.
    /// </summary>
    [Theory]
    [InlineData(HdrTransferFunction.None, HdrTransferFunction.GainMap)]
    [InlineData(HdrTransferFunction.PQ, HdrTransferFunction.PQ)]
    public void DetectHdrInfo_RecognizesIsoGainMapJpeg(HdrTransferFunction source, HdrTransferFunction expected)
    {
        var path = _files.FileName("gain-map.jpg");
        File.WriteAllBytes(path, [0xff, 0xd8, 0xff, 0xe2, 0, 34, .. "urn:iso:std:iso:ts:21496:-1\0"u8, 0, 0, 0, 0, 0xff, 0xd9]);
        using var meta = new PhotoMetadata(path) { HdrTransferFn = source };
        MagickCodec.DetectHdrInfo(meta);
        Assert.Equal(expected, meta.HdrTransferFn);
        Assert.False(meta.CanUseDisplayLut);
    }


    /// <summary>
    /// HDR, gain maps and animations retain the monitor's Skia fallback.
    /// </summary>
    [Theory]
    [InlineData(HdrTransferFunction.PQ, 1, false)]
    [InlineData(HdrTransferFunction.HLG, 1, false)]
    [InlineData(HdrTransferFunction.GainMap, 1, false)]
    [InlineData(HdrTransferFunction.None, 2, true)]
    [InlineData(HdrTransferFunction.None, 2, false)]
    public void DisplayLut_LeavesHdrAndMultiFrameAlone(HdrTransferFunction transfer, uint count, bool animated)
    {
        SetProfile(true);
        using var meta = new PhotoMetadata { HdrTransferFn = transfer, FrameCount = count, CanAnimate = animated };
        Assert.False(meta.CanUseDisplayLut);
        Assert.NotNull(Core.DestColorProfile);
        Assert.Same(Core.DestColorProfile, DisplayColorPass.For(meta, true).DestProfile);
    }


    private static SKColor Shadow => new(2, 2, 2);


    /// <summary>
    /// Captures the frame and color tag used by the print window.
    /// </summary>
    private Task<ViewerImageState> ShowAsync(Photo photo) => session.RunAsync(async () =>
    {
        var viewer = new ViewerControl { IsWindowFitMode = true };
        await viewer.SetPhotoAsync(photo);
        var state = viewer.CaptureImageState();
        viewer.UnloadPhoto();
        return Assert.IsType<ViewerImageState>(state);
    });


    /// <summary>
    /// Reads a pixel without converting it to another color space.
    /// </summary>
    private static SKColor Pixel(SKImage image)
    {
        using var pixels = image.PeekPixels();
        return pixels.GetPixelColor(0, 0);
    }


    /// <summary>
    /// Selects an RGB monitor profile accepted by both Skia and LittleCMS.
    /// </summary>
    private void SetProfile(bool always)
    {
        var path = _files.FileName("monitor.icc");
        File.WriteAllBytes(path, CreateProfile());
        Core.Config = new Config { ColorProfile = path, EnableAlwaysApplyColorProfile = always };
        Core.UpdateDestColorProfile();
        Assert.True(Core.IsDestColorProfileSupported);
        Assert.NotNull(Core.DestColorLut);
    }


    /// <summary>
    /// Creates a near-black still with an optional sRGB tag.
    /// </summary>
    private string WriteImage(bool tagged, uint width = 8)
    {
        var path = _files.FileName("shadow.jpg");
        using var image = new MagickImage(new MagickColor("#020202"), width, 8);
        if (tagged) image.SetProfile(ColorProfiles.SRGB);
        image.Write(path);
        return path;
    }


    /// <summary>
    /// Adds separate perceptual and relative tables to a matrix profile.
    /// </summary>
    private static byte[] CreateProfile()
    {
        var source = ColorProfiles.AdobeRGB1998.ToReadOnlySpan();
        var count = BinaryPrimitives.ReadUInt32BigEndian(source[128..]);
        const int tableSize = 124;
        var firstTable = (source.Length + 24 + 3) & ~3;
        var data = new byte[firstTable + 2 * tableSize];
        source[..128].CopyTo(data);
        source[132..].CopyTo(data.AsSpan(156));
        BinaryPrimitives.WriteUInt32BigEndian(data, (uint)data.Length);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(128), count + 2);
        for (var i = 0; i < count; i++)
        {
            var offset = data.AsSpan(160 + 12 * i);
            BinaryPrimitives.WriteUInt32BigEndian(offset, BinaryPrimitives.ReadUInt32BigEndian(offset) + 24);
        }

        for (var i = 0; i < 2; i++)
        {
            var entry = data.AsSpan(132 + 12 * i);
            var offset = firstTable + i * tableSize;
            (i == 0 ? "B2A0"u8 : "B2A1"u8).CopyTo(entry);
            BinaryPrimitives.WriteUInt32BigEndian(entry[4..], (uint)offset);
            BinaryPrimitives.WriteUInt32BigEndian(entry[8..], tableSize);

            // Two-point identity curves around a 2x2x2 CLUT: white for perceptual, black for relative.
            var table = data.AsSpan(offset, tableSize);
            "mft2"u8.CopyTo(table);
            table[8] = table[9] = 3;
            table[10] = 2;
            table[13] = table[29] = table[45] = 1;
            table[49] = table[51] = 2;
            for (var c = 0; c < 3; c++)
            {
                table.Slice(54 + 4 * c, 2).Fill(255);
                table.Slice(114 + 4 * c, 2).Fill(255);
            }
            if (i == 0) table.Slice(64, 48).Fill(255);
        }

        return data;
    }
}

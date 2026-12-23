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
using SkiaSharp;
using System;
using System.Runtime.InteropServices;
using System.Text.Json;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Codecs.SkiaCodecs;


public class HdrToneMapperTests
{
    /// <summary>
    /// The destination needs both platform support and a tagged image or an explicit override.
    /// </summary>
    [Theory]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, true)]
    public void CanApplyDestProfile_ChecksSupportAndSourceTag(bool supported, bool always, bool tagged, bool expected)
    {
        using var meta = new PhotoMetadata { SkiaColorSpace = tagged ? SKColorSpace.CreateSrgb() : null };
        Assert.Equal(expected, DisplayColorPass.CanApplyDestProfile(meta, supported, always));
    }


    /// <summary>
    /// A cached pass captures the original settings and falls back to defaults without custom tuning.
    /// </summary>
    [Fact]
    public void DisplayColorPass_ForSnapshotsHdrMetadataAndOptions()
    {
        using var meta = new PhotoMetadata { HdrTransferFn = HdrTransferFunction.PQ, ContentPeakNits = 800 };
        using var profile = SKColorSpace.CreateSrgb();
        var settings = new HdrToneMappingOptions { Exposure = 1 };
        var pass = DisplayColorPass.For(meta, true, profile, settings);
        settings.Exposure = 2;
        Assert.True(pass.IsHdr);
        Assert.Equal(HdrTransferFunction.PQ, pass.TransferFn);
        Assert.Equal(800, pass.ContentPeakNits);
        Assert.Same(profile, pass.DestProfile);
        Assert.Equal(1d, pass.Options?.Exposure);
        Assert.Equal(new HdrToneMappingOptions(), DisplayColorPass.For(meta, true, null, null).Options);
        Assert.Equal(new DisplayColorPass(false, HdrTransferFunction.None, 0, null, profile),
            DisplayColorPass.For(meta, false, profile, settings));
        Assert.True(DisplayColorPass.For(null, true, null, settings).IsNoOp);
    }


    /// <summary>
    /// Deserialization preserves defaults for omitted settings and round-trips the chosen curve by name.
    /// </summary>
    [Fact]
    public void Options_RoundTripThroughGeneratedContext()
    {
        var type = HdrToneMappingOptionsJsonContext.Default.HdrToneMappingOptions;
        var defaults = JsonSerializer.Deserialize("{}", type);
        Assert.NotNull(defaults);
        Assert.Equal(HdrToneMappingMode.BT2408, defaults.Mode);
        Assert.Equal(203d, defaults.ReferenceWhiteNits);
        Assert.Equal(1d, defaults.Saturation);

        var options = defaults with
        {
            Mode = HdrToneMappingMode.ACES,
            Exposure = -1.5,
            ReferenceWhiteNits = 100,
            HighlightCompression = 0.5,
            Saturation = 0.75,
        };
        var json = JsonSerializer.Serialize(options, type);
        Assert.Contains("ACES", json);
        Assert.Equal(options, JsonSerializer.Deserialize(json, type));
    }


    /// <summary>
    /// No conversion is possible for missing, disposed or disabled input.
    /// </summary>
    [Fact]
    public void ToneMapToSdr_ValidatesInputAndOptions()
    {
        var options = new HdrToneMappingOptions();
        Assert.Throws<ArgumentNullException>(() => HdrToneMapper.ToneMapToSdr(null, HdrTransferFunction.PQ, null!));
        Assert.Null(HdrToneMapper.ToneMapToSdr(null, HdrTransferFunction.PQ, options));
        using var source = FloatImage(4, 2, 1);
        Assert.Null(HdrToneMapper.ToneMapToSdr(source, HdrTransferFunction.GainMap, options));
        Assert.Null(HdrToneMapper.ToneMapToSdr(source, HdrTransferFunction.Linear, options with { Mode = HdrToneMappingMode.None }));
        source.Dispose();
        Assert.Null(HdrToneMapper.ToneMapToSdr(source, HdrTransferFunction.Linear, options));
    }


    /// <summary>
    /// Linear SDR values, including small rounding errors around white, do not need tone mapping.
    /// </summary>
    [Theory]
    [InlineData(HdrTransferFunction.None)]
    [InlineData(HdrTransferFunction.Linear)]
    [InlineData(HdrTransferFunction.ScRgb)]
    public void ToneMapToSdr_SkipsDiffuseWhite(HdrTransferFunction transfer)
    {
        using var source = FloatImage(1.0005f, 0.5f, 0.25f);
        Assert.Null(HdrToneMapper.ToneMapToSdr(source, transfer, new()));
    }


    /// <summary>
    /// Each curve keeps shadow detail, preserves alpha, and treats vector and trailing pixels consistently.
    /// </summary>
    [Theory]
    [InlineData(HdrToneMappingMode.BT2408)]
    [InlineData(HdrToneMappingMode.Reinhard)]
    [InlineData(HdrToneMappingMode.ACES)]
    public void ToneMapToSdr_ConvertsExtendedRangeToTaggedSrgb(HdrToneMappingMode mode)
    {
        using var source = FloatImage(4f, 0.25f, -0.1f, 0.5f);
        using var result = HdrToneMapper.ToneMapToSdr(source, HdrTransferFunction.Linear, new() { Mode = mode });
        Assert.NotNull(result);
        Assert.Equal((7, 2), (result.Width, result.Height));
        Assert.Equal(SKColorType.Rgba8888, result.ColorType);
        Assert.Equal(SKAlphaType.Premul, result.AlphaType);
        Assert.True(result.ColorSpace?.IsSrgb);
        using var pixels = SKBitmap.FromImage(result);
        var first = pixels.GetPixel(0, 0);
        Assert.InRange(first.Alpha, 127, 128);
        Assert.True(first.Red > first.Green);
        Assert.True(first.Green > 0);
        Assert.Equal(0, first.Blue);
        Assert.Equal(first, pixels.GetPixel(6, 1));
        Assert.Equal(SKColorType.RgbaF32, source.ColorType);
    }


    /// <summary>
    /// PQ and HLG are recognized in tagged images and can also be supplied by container metadata.
    /// </summary>
    [Theory]
    [InlineData(HdrTransferFunction.PQ, true)]
    [InlineData(HdrTransferFunction.HLG, true)]
    [InlineData(HdrTransferFunction.PQ, false)]
    [InlineData(HdrTransferFunction.HLG, false)]
    public void ToneMapToSdr_HandlesEncodedSamples(HdrTransferFunction transfer, bool tagged)
    {
        var fn = transfer == HdrTransferFunction.PQ ? SKColorSpaceTransferFn.Pq : SKColorSpaceTransferFn.Hlg;
        using var profile = tagged ? SKColorSpace.CreateRgb(fn, SKColorSpaceXyz.Rec2020) : SKColorSpace.CreateSrgb();
        Assert.Equal(tagged, HdrToneMapper.IsHdrColorSpace(profile));
        using var source = FloatImage(0.6f, 0.4f, 0.2f, profile: profile);
        using var mapped = HdrToneMapper.ToneMapToSdr(source, transfer, new(), 1000);
        Assert.NotNull(mapped);
        using var pixels = SKBitmap.FromImage(mapped);
        var first = pixels.GetPixel(0, 0);
        Assert.True(first.Red > first.Blue);
        Assert.Equal(first, pixels.GetPixel(6, 1));
        Assert.Equal(255, first.Alpha);
    }


    /// <summary>
    /// Exposure brightens midtones and scRGB uses its lower reference white.
    /// </summary>
    [Fact]
    public void ToneMapToSdr_UsesExposureAndEncodingWhite()
    {
        using var source = FloatImage(2, 0.25f, 0.25f);
        var normal = Map(source, new());
        var brighter = Map(source, new() { Exposure = 1 });
        var scRgb = Map(source, new(), HdrTransferFunction.ScRgb);
        Assert.True(brighter.Green > normal.Green);
        Assert.True(scRgb.Green < normal.Green);
    }


    /// <summary>
    /// Saturation, compression and reference white are bounded before the curve is applied.
    /// </summary>
    [Fact]
    public void ToneMapToSdr_ClampsControlsAndSupportsMonochrome()
    {
        using var source = FloatImage(2, 0.5f, 0.05f);
        var gray = Map(source, new() { Saturation = 0 });
        Assert.Equal(gray.Red, gray.Green);
        Assert.Equal(gray.Green, gray.Blue);
        Assert.Equal(gray, Map(source, new() { Saturation = -1 }));
        var high = new HdrToneMappingOptions { ReferenceWhiteNits = 1000, HighlightCompression = 1, Saturation = 2 };
        Assert.Equal(Map(source, high), Map(source, new() { ReferenceWhiteNits = 2000, HighlightCompression = 2, Saturation = 3 }));
        Assert.Equal(Map(source, new() { ReferenceWhiteNits = 50 }), Map(source, new() { ReferenceWhiteNits = -1 }));
    }


    /// <summary>
    /// A brighter declared peak leaves headroom for highlights above the measured maximum.
    /// </summary>
    [Fact]
    public void ToneMapToSdr_PrefersContentPeakAndCompressesHighlights()
    {
        using var source = FloatImage(2, 1, 1);
        var measured = Map(source, new());
        var declared = Map(source, new(), peak: 1500);
        var compressed = Map(source, new() { HighlightCompression = 1 });
        Assert.True(declared.Red < measured.Red);
        Assert.True(compressed.Red < measured.Red);
    }


    /// <summary>
    /// A display pass skips absent or matching destinations and never takes ownership of its source.
    /// </summary>
    [Fact]
    public void DisplayColorPass_SkipsRedundantConversion()
    {
        using var source = FloatImage(1, 0, 0);
        var pass = new DisplayColorPass(false, HdrTransferFunction.None, 0, null, null);
        Assert.True(pass.IsNoOp);
        Assert.Null(pass.Apply(source));
        var matching = pass with { DestProfile = source.ColorSpace };
        Assert.False(matching.IsNoOp);
        Assert.Null(matching.Apply(source));
        Assert.False(HdrToneMapper.IsHdrColorSpace(source.ColorSpace));
        Assert.False(HdrToneMapper.IsHdrColorSpace(null));
    }


    /// <summary>
    /// Destination conversion follows tone mapping and still runs when tone mapping is skipped.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void DisplayColorPass_AppliesProfileAfterOptionalToneMapping(bool map, bool convert)
    {
        using var source = FloatImage(2, 0.5f, 0.1f);
        using var profile = SKColorSpace.CreateRgb(SKColorSpaceTransferFn.Srgb, SKColorSpaceXyz.DisplayP3);
        var pass = new DisplayColorPass(true, map ? HdrTransferFunction.Linear : HdrTransferFunction.GainMap,
            1000, new(), convert ? profile : null);

        using var output = pass.Apply(source);
        Assert.NotNull(output);
        Assert.Equal(map ? SKColorType.Rgba8888 : SKColorType.RgbaF32, output.ColorType);
        if (convert) Assert.True(SKColorSpace.Equal(profile, output.ColorSpace));
        else Assert.True(output.ColorSpace?.IsSrgb);
        Assert.Equal(7, source.Width);
    }


    /// <summary>
    /// Reads a mapped pixel while keeping the caller's source alive.
    /// </summary>
    private static SKColor Map(SKImage source, HdrToneMappingOptions options,
        HdrTransferFunction transfer = HdrTransferFunction.Linear, double peak = 0)
    {
        using var mapped = HdrToneMapper.ToneMapToSdr(source, transfer, options, peak);
        Assert.NotNull(mapped);
        using var pixels = SKBitmap.FromImage(mapped);
        return pixels.GetPixel(0, 0);
    }


    /// <summary>
    /// Seven pixels per row exercises both the four-pixel loop and its scalar tail.
    /// </summary>
    private static SKImage FloatImage(float r, float g, float b, float a = 1, SKColorSpace? profile = null)
    {
        using var linear = profile is null ? SKColorSpace.CreateSrgbLinear() : null;
        var info = new SKImageInfo(7, 2, SKColorType.RgbaF32, SKAlphaType.Unpremul, profile ?? linear);
        using var bitmap = new SKBitmap(info);
        var values = MemoryMarshal.Cast<byte, float>(bitmap.GetPixelSpan());
        for (var i = 0; i < values.Length; i += 4)
        {
            values[i] = r;
            values[i + 1] = g;
            values[i + 2] = b;
            values[i + 3] = a;
        }
        return SKImage.FromBitmap(bitmap);
    }
}

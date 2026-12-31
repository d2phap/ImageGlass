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
using ImageGlass.Common.Localization;
using ImageGlass.Common.Photoing;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static ImageGlass.Common.AppStatusInfo;

namespace ImageGlass.Lib.Tests.Common.Types;


public sealed class AppStatusInfoTests
{
    private readonly Lang _language = new()
    {
        Items = new Dictionary<LangId, string>
        {
            [LangId._ClipboardImage] = "Pasted",
            [LangId._ImageInfo_FrameCount] = "Frame {0}",
            [LangId._ImageInfo_ListCount] = "File {0}",
        },
    };


    /// <summary>
    /// Status items follow the configured order, including repeated labels.
    /// </summary>
    [Fact]
    public void GetItems_FormatsFileAndViewerState()
    {
        using var meta = new PhotoMetadata { FrameCount = 6, Width = 800, Height = 600 };
        var state = new ImageInfoState(_language)
        {
            FilePath = "photos/sea.png",
            HasChanges = true,
            Metadata = meta,
            PhotoIndex = 3,
            PhotoCount = 9,
            FrameIndex = 1,
            BitmapSize = new Size(400, 300),
            DecodeScale = 0.5,
            ZoomFactor = 1.25123,
        };
        var items = state.GetItems(["Name", "Unknown", "FrameCount", "ListCount", "Zoom",
            "Dimension", "FileSize", "Path", "AppName", "Name"]);

        Assert.Equal(new[] { "sea.png*", "Frame 2/6", "File 4/9", $"{125.12:n2}%",
            "400×300 (800×600) – 50%", meta.FileSizeFormatted, "photos/sea.png*", BHelper.AppDisplayName, "sea.png*" },
            items.Select(item => item.Value));
        Assert.Equal("Name", items[0].Tag);
        Assert.Equal("sea.png*   |   Frame 2/6", ToText(items.GetRange(0, 2)));
    }


    /// <summary>
    /// Clipboard dimensions take precedence and file metadata stays hidden.
    /// </summary>
    [Fact]
    public void GetItems_ClipboardHidesFileDetails()
    {
        using var meta = new PhotoMetadata { FrameCount = 2, DpiX = 96, DpiY = 96 };
        var state = new ImageInfoState(_language)
        {
            ClipboardSize = new Size(120, 80),
            BitmapSize = new Size(50, 60),
            FilePath = "other.png",
            Metadata = meta,
            PhotoCount = 1,
        };
        var items = state.GetItems(["Name", "Path", "FrameCount", "DPI", "Dimension",
            "ListCount", "ModifiedDateTime", "FileSize", "AppName"]);

        Assert.Equal(new ImageInfoItem("ClipboardImage", "Pasted"), items[0]);
        Assert.Equal(new ImageInfoItem("Dimension", "120×80"), items[1]);
        Assert.Equal(new ImageInfoItem("AppName", BHelper.AppDisplayName), items[2]);
        Assert.Equal(3, items.Count);
    }


    /// <summary>
    /// Empty and unavailable metadata do not produce separators.
    /// </summary>
    [Fact]
    public void GetItems_OmitsUnavailableTags()
    {
        string[] tags = ["Name", "Path", "Dimension", "ListCount", "Zoom", "ColorSpace", "DPI", "HdrInfo",
            "ExifRating", "ExifDateTime", "ExifDateTimeOriginal", "FrameCount", "Unknown"];
        var state = new ImageInfoState(_language);
        Assert.Empty(state.GetItems(tags));
        using var meta = new PhotoMetadata { DpiX = 72, FrameCount = 1 };
        Assert.Empty((state with { Metadata = meta }).GetItems(tags));
        Assert.Equal("", ToText([]));
        Assert.Equal("20×30", ToText((state with { BitmapSize = new Size(20, 30) }).GetItems(tags)));
    }


    /// <summary>
    /// Automatic dates prefer camera capture time, then EXIF modification time, then file time.
    /// </summary>
    [Fact]
    public void GetItems_SelectsDateByAvailability()
    {
        using var meta = new PhotoMetadata();
        var state = new ImageInfoState(_language) { Metadata = meta };
        var file = meta.FileLastWriteTimeFormatted + " (m)";
        Assert.Equal(file, ToText(state.GetItems(["DateTimeAuto"])));

        meta.ExifDateTime = new DateTime(2024, 8, 5, 17, 0, 1);
        var edited = BHelper.FormatDateTime(meta.ExifDateTime) + " (e)";
        Assert.Equal(edited, ToText(state.GetItems(["DateTimeAuto"])));

        meta.ExifDateTimeOriginal = new DateTime(2020, 1, 1, 6, 0, 1);
        var original = BHelper.FormatDateTime(meta.ExifDateTimeOriginal) + " (o)";
        Assert.Equal(original, ToText(state.GetItems(["DateTimeAuto"])));
        var items = state.GetItems(["ExifDateTime", "ModifiedDateTime", "ExifDateTimeOriginal"]);
        Assert.Equal(new[] { edited, file, original }, items.Select(i => i.Value));
    }


    /// <summary>
    /// Only HDR includes peak luminance, and eight-bit data needs no depth label.
    /// </summary>
    [Theory]
    [InlineData(HdrTransferFunction.PQ, 10, 900, "HDR PQ, 900 nits, 10-bit")]
    [InlineData(HdrTransferFunction.HLG, 8, 0, "HDR HLG")]
    [InlineData(HdrTransferFunction.GainMap, 8, 800, "HDR Gain Map, 800 nits")]
    [InlineData(HdrTransferFunction.ScRgb, 16, 0, "HDR scRGB, 16-bit")]
    [InlineData(HdrTransferFunction.None, 12, 400, "Wide Gamut, 12-bit")]
    [InlineData((HdrTransferFunction)100, 8, 0, "HDR")]
    public void GetItems_FormatsDynamicRange(HdrTransferFunction transfer, int bits, int peak, string expected)
    {
        using var meta = new PhotoMetadata
        {
            HdrTransferFn = transfer,
            IsWideGamut = true,
            BitsPerChannel = bits,
            ContentPeakNits = peak,
        };
        var state = new ImageInfoState(_language) { Metadata = meta };
        Assert.Equal(expected, ToText(state.GetItems(["HdrInfo"])));
    }


    /// <summary>
    /// Profiles that repeat the color space are displayed once.
    /// </summary>
    [Theory]
    [InlineData("SRGB", "sRGB")]
    [InlineData("", "sRGB/-")]
    [InlineData("Display P3", "sRGB/Display P3")]
    public void GetItems_FormatsColorResolutionAndRating(string profile, string expected)
    {
        using var meta = new PhotoMetadata
        {
            ColorSpace = ImageMagick.ColorSpace.sRGB,
            ColorProfileName = profile,
            DpiX = 300,
            DpiY = 150,
            ExifRatingPercent = 99,
        };
        var state = new ImageInfoState(_language) { Metadata = meta };
        var items = state.GetItems(["ColorSpace", "DPI", "ExifRating"]);
        Assert.Equal(new[] { expected, "300×150 DPI", "⭐⭐⭐⭐⭐" }, items.Select(item => item.Value));
    }
}

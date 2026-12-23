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
using System;
using System.Globalization;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Helpers;


public sealed class FormatTests
{
    /// <summary>
    /// Exact powers of 1024 start the next unit.
    /// </summary>
    [Theory]
    [InlineData(0, "0 bytes")]
    [InlineData(1023, "1023 bytes")]
    [InlineData(1024, "1 KB")]
    [InlineData(1L << 20, "1 MB")]
    [InlineData(1L << 30, "1 GB")]
    [InlineData(1L << 40, "1 TB")]
    [InlineData(1L << 50, "1 PB")]
    [InlineData(1L << 60, "1 EB")]
    [InlineData(long.MaxValue, "8 EB")]
    public void FormatSize_SelectsUnit(long bytes, string expected)
    {
        Assert.Equal(expected, BHelper.FormatSize(bytes));
    }


    /// <summary>
    /// Display sizes round to two decimals in the current culture.
    /// </summary>
    [Fact]
    public void FormatSize_UsesLocalDecimalSeparator()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.Equal("1,21 KB", BHelper.FormatSize(1234));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }


    /// <summary>
    /// Persistence preserves subsecond precision and the original instant.
    /// </summary>
    [Fact]
    public void FormatUtcRoundtrip_RoundTripsLocalTimeInUtc()
    {
        var instant = new DateTime(2026, 8, 30, 10, 8, 12, DateTimeKind.Utc).AddTicks(4924981);

        var text = BHelper.FormatUtcRoundtrip(instant.ToLocalTime());

        Assert.Equal("2026-08-30T10:08:12.4924981Z", text);
        Assert.True(BHelper.TryParseUtcRoundtrip(text, out var parsed));
        Assert.Equal(instant, parsed);
        Assert.Equal(DateTimeKind.Utc, parsed.Kind);
    }


    /// <summary>
    /// Legacy timestamps without an offset already represent UTC.
    /// </summary>
    [Theory]
    [InlineData("2024-02-29T01:30:00+02:00")]
    [InlineData("2024-02-28 23:30:00")]
    [InlineData("28.02.2024 23:30:00")]
    public void TryParseUtcRoundtrip_HandlesOffsetsAndLegacyDates(string value)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.True(BHelper.TryParseUtcRoundtrip(value, out var parsed));
            Assert.Equal(new DateTime(2024, 2, 28, 23, 30, 0), parsed);
            Assert.Equal(DateTimeKind.Utc, parsed.Kind);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }


    /// <summary>
    /// Invalid persistence values have a consistent sentinel.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("invalid")]
    public void TryParseUtcRoundtrip_RejectsInvalidValues(string? value)
    {
        Assert.False(BHelper.TryParseUtcRoundtrip(value, out var parsed));
        Assert.Equal(DateTime.MinValue, parsed);
    }


    /// <summary>
    /// Both display overloads use the same date and optional time for EXIF timestamps.
    /// </summary>
    [Fact]
    public void FormatDateTime_ParsesExifAndCanOmitTime()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            const string exif = "2024:02:29 03:04:05";
            var date = new DateTime(2024, 2, 29, 3, 4, 5);

            Assert.Equal(date, BHelper.ConvertDateTime(exif));
            Assert.Equal("2024/02/29 03:04:05", BHelper.FormatDateTime(exif));
            Assert.Equal("2024/02/29", BHelper.FormatDateTime(exif, false));
            Assert.Equal("2024/02/29", BHelper.FormatDateTime(date, false));
            Assert.Empty(BHelper.FormatDateTime((DateTime?)null));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }


    /// <summary>
    /// Only valid EXIF dates are displayed.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("2023:02:29 10:00:00")]
    [InlineData("2024-02-29T10:00:00")]
    public void ConvertDateTime_RejectsInvalidExif(string? value)
    {
        Assert.Null(BHelper.ConvertDateTime(value));
        Assert.Empty(BHelper.FormatDateTime(value));
    }


    /// <summary>
    /// Rating bands include both endpoints and leave unrated images blank.
    /// </summary>
    [Theory]
    [InlineData(-1, 0, "")]
    [InlineData(0, 0, "")]
    [InlineData(1, 1, "⭐ ✰ ✰ ✰ ✰")]
    [InlineData(12, 1, "⭐ ✰ ✰ ✰ ✰")]
    [InlineData(13, 2, "⭐⭐ ✰ ✰ ✰")]
    [InlineData(37, 2, "⭐⭐ ✰ ✰ ✰")]
    [InlineData(38, 3, "⭐⭐⭐ ✰ ✰")]
    [InlineData(62, 3, "⭐⭐⭐ ✰ ✰")]
    [InlineData(63, 4, "⭐⭐⭐⭐ ✰")]
    [InlineData(87, 4, "⭐⭐⭐⭐ ✰")]
    [InlineData(88, 5, "⭐⭐⭐⭐⭐")]
    [InlineData(99, 5, "⭐⭐⭐⭐⭐")]
    [InlineData(100, 0, "")]
    public void FormatStarRating_MapsPercentageToStars(int rating, int stars, string text)
    {
        Assert.Equal(stars, BHelper.FormatStarRating(rating));
        Assert.Equal(text, BHelper.FormatStarRatingText(rating));
    }


    /// <summary>
    /// Crop ratios reduce by the common divisor of every dimension.
    /// </summary>
    [Theory]
    [InlineData(new[] { 1920, 1080 }, new[] { 16, 9 })]
    [InlineData(new[] { 12, 18, 20 }, new[] { 6, 9, 10 })]
    [InlineData(new[] { 0, 6 }, new[] { 0, 1 })]
    [InlineData(new[] { 6, -9 }, new[] { 2, -3 })]
    [InlineData(new[] { int.MinValue, 0 }, new[] { -1, 0 })]
    [InlineData(new[] { 0, 0 }, new[] { 0, 0 })]
    [InlineData(new int[0], new int[0])]
    public void SimplifyFractions_ReducesInPlace(int[] values, int[] expected)
    {
        Assert.Same(values, BHelper.SimplifyFractions(values));
        Assert.Equal(expected, values);
    }
}

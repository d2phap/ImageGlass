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
using System;
using System.Globalization;
using System.Text.Json;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Types.JsonTypeConverters;


public sealed class JsonDateTimeConverterTests
{
    /// <summary>
    /// Settings store Gregorian dates with second precision and no time zone.
    /// </summary>
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("th-TH")]
    public void RoundTrip_UsesFixedDateAndTimeSeparators(string culture)
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            var type = ConverterJsonContext.App.DateTime;
            var date = new DateTime(2024, 2, 29, 7, 8, 9, 456, DateTimeKind.Utc);

            var json = JsonSerializer.Serialize(date, type);
            Assert.Equal("\"2024/02/29 07:08:09\"", json);

            var restored = JsonSerializer.Deserialize(json, type);
            Assert.Equal(new DateTime(2024, 2, 29, 7, 8, 9), restored);
            Assert.Equal(DateTimeKind.Unspecified, restored.Kind);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }


    /// <summary>
    /// Invalid dates and missing time components cannot be silently normalized.
    /// </summary>
    [Theory]
    [InlineData("2023/02/29 00:00:00")]
    [InlineData("2024/02/29")]
    [InlineData("2024-02-29T07:08:09Z")]
    public void Read_RejectsInvalidDateTime(string text)
    {
        Assert.Throws<FormatException>(() => JsonSerializer.Deserialize($"\"{text}\"", ConverterJsonContext.App.DateTime));
    }
}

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
using ImageGlass.Common.Types.JsonTypeConverters;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Types.JsonTypeConverters;


public sealed class JsonNumberArrayConverterTests
{
    private static readonly JsonTypeInfo<int[]> _integers = ConverterJsonContext.For(new JsonArrayToIntConverter());
    private static readonly JsonTypeInfo<double[]> _doubles = ConverterJsonContext.For(new JsonArrayToDoubleConverter());
    private static readonly JsonTypeInfo<double[]> _zoom = ConverterJsonContext.For(new JsonArrayToZoomFactorConverter());


    /// <summary>
    /// Both integer limits are valid settings values.
    /// </summary>
    [Fact]
    public void Integers_RoundTripFullRange()
    {
        int[] values = [int.MinValue, -1, 0, 1, int.MaxValue];
        var json = JsonSerializer.Serialize(values, _integers);

        Assert.Equal("\"-2147483648;-1;0;1;2147483647\"", json);
        Assert.Equal(values, JsonSerializer.Deserialize(json, _integers));
    }


    /// <summary>
    /// Bad entries and overflows leave the remaining integers in order.
    /// </summary>
    [Fact]
    public void Integers_SkipInvalidFields()
    {
        var values = JsonSerializer.Deserialize("\" ; -4; ;1.2;2147483648;bad; 7;7;\"", _integers);

        Assert.Equal(new[] { -4, 7, 7 }, values);
    }


    /// <summary>
    /// Exponents and duplicate values survive parsing without a percentage conversion.
    /// </summary>
    [Fact]
    public void Doubles_KeepValidFieldsInOrder()
    {
        var values = JsonSerializer.Deserialize("\" -0.25; ;bad;NaN;Infinity;1e400;2e1;2e1;0;\"", _doubles);

        Assert.Equal(new[] { -0.25, 20, 20, 0 }, values);
        Assert.Equal("\"-0.25;20;20;0\"", JsonSerializer.Serialize(values!, _doubles));
    }


    /// <summary>
    /// The file stores percentages while the viewer consumes scale factors.
    /// </summary>
    [Fact]
    public void Zoom_ReadsPercentagesAndSkipsMalformedEntries()
    {
        var factors = JsonSerializer.Deserialize("\" ; 12.5;NaN;bad;1e400; 100;;250;\"", _zoom);

        Assert.Equal(new[] { 0.125, 1, 2.5 }, factors);
        Assert.Equal("\"12.5;100;250\"", JsonSerializer.Serialize(factors!, _zoom));
    }


    /// <summary>
    /// Empty lists stay empty in each delimited format.
    /// </summary>
    [Fact]
    public void EmptyArrays_RoundTripAsEmptyStrings()
    {
        Assert.Equal("\"\"", JsonSerializer.Serialize([], _integers));
        Assert.Equal("\"\"", JsonSerializer.Serialize([], _doubles));
        Assert.Equal("\"\"", JsonSerializer.Serialize([], _zoom));
        Assert.Empty(JsonSerializer.Deserialize("\"\"", _integers)!);
        Assert.Empty(JsonSerializer.Deserialize("\"\"", _doubles)!);
        Assert.Empty(JsonSerializer.Deserialize("\"\"", _zoom)!);
    }


    /// <summary>
    /// A decimal comma must not be interpreted as a thousands separator.
    /// </summary>
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    public void DecimalSeparators_ReadBothSpellingsAndWriteInvariantNumbers(string culture)
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            const string json = "\"12,5;12.5\"";

            Assert.Equal(new[] { 12.5, 12.5 }, JsonSerializer.Deserialize(json, _doubles));
            Assert.Equal(new[] { 0.125, 0.125 }, JsonSerializer.Deserialize(json, _zoom));
            Assert.Equal("\"12.5\"", JsonSerializer.Serialize([12.5], _doubles));
            Assert.Equal("\"12.5\"", JsonSerializer.Serialize([0.125], _zoom));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }


    /// <summary>
    /// Settings saved under a different locale retain fractional zoom and window bounds.
    /// </summary>
    [Fact]
    public void Config_RoundTripsZoomAndBoundsAcrossCultures()
    {
        var type = new ConfigJsonContext(BHelper.CreateJsonOptions()).Config;
        var config = new Config
        {
            ZoomLevels = [0.125, 1, 2.5],
            MainWindowBounds = new Rect(-10.5, 5.25, 800.5, 600),
        };

        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var saved = JsonSerializer.SerializeToElement(config, type);

            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var loaded = saved.Deserialize(type)!;

            Assert.Equal(config.ZoomLevels, loaded.ZoomLevels);
            Assert.Equal(config.MainWindowBounds, loaded.MainWindowBounds);
            Assert.Equal("12.5;100;250", saved.GetProperty(nameof(Config.ZoomLevels)).GetString());
            Assert.Equal("-10.5;5.25;800.5;600", saved.GetProperty(nameof(Config.MainWindowBounds)).GetString());
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}

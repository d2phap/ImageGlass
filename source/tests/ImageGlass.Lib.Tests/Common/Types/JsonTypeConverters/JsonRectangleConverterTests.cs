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
using ImageGlass.Common.Types.JsonTypeConverters;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Types.JsonTypeConverters;


public sealed class JsonRectangleConverterTests
{
    private static readonly JsonTypeInfo<Rect> _rect = ConverterJsonContext.For(new JsonArrayToRectConverter());
    private static readonly JsonTypeInfo<PixelRect> _pixels = ConverterJsonContext.For(new JsonArrayToPixelRectConverter());


    /// <summary>
    /// Both formats keep the same decimal point and minus sign across cultures.
    /// </summary>
    [Fact]
    public void Write_UsesInvariantCoordinatesForBothRectangleTypes()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            var culture = new CultureInfo("fr-FR");
            culture.NumberFormat.NegativeSign = "~";
            CultureInfo.CurrentCulture = culture;

            var rect = new Rect(-12.5, 7.25, 20, 100);
            var pixels = new PixelRect(-12, 7, 20, 100);
            Assert.Equal("-12.5;7.25;20;100", JsonSerializer.SerializeToElement(rect, _rect).GetString());
            Assert.Equal("-12;7;20;100", JsonSerializer.SerializeToElement(pixels, _pixels).GetString());
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }


    /// <summary>
    /// Rectangles store origin and size, including fractional and negative coordinates.
    /// </summary>
    [Fact]
    public void Rect_RoundTripsFractionalBounds()
    {
        var rect = new Rect(-12.5, 7.25, 20, 100.5);
        var json = JsonSerializer.Serialize(rect, _rect);

        Assert.Equal("\"-12.5;7.25;20;100.5\"", json);
        Assert.Equal(rect, JsonSerializer.Deserialize(json, _rect));
    }


    /// <summary>
    /// Pixel bounds truncate fractions towards zero without applying screen scaling.
    /// </summary>
    [Fact]
    public void PixelRect_TruncatesFractionalComponents()
    {
        var rect = JsonSerializer.Deserialize("\"-12.9;7.9;20.25;100.5\"", _pixels);

        Assert.Equal(new PixelRect(-12, 7, 20, 100), rect);
        var json = JsonSerializer.Serialize(rect, _pixels);
        Assert.Equal("\"-12;7;20;100\"", json);
        Assert.Equal(rect, JsonSerializer.Deserialize(json, _pixels));
    }


    /// <summary>
    /// Each invalid or missing component defaults independently, and sizes cannot be negative.
    /// </summary>
    [Theory]
    [InlineData("", 0, 0, 0, 0)]
    [InlineData(" -2 ; 5 ", -2, 5, 0, 0)]
    [InlineData("1;2;-10;-20", 1, 2, 0, 0)]
    [InlineData("-3;-4;5;6;7", -3, -4, 5, 6)]
    [InlineData(";;640;480", 0, 0, 640, 480)]
    [InlineData("bad;10;NaN;30", 0, 10, 0, 30)]
    [InlineData("Infinity;-Infinity;1e400;8", 0, 0, 0, 8)]
    public void Read_KeepsComponentPositions(string fields, int x, int y, int width, int height)
    {
        var json = $"\"{fields}\"";

        Assert.Equal(new Rect(x, y, width, height), JsonSerializer.Deserialize(json, _rect));
        Assert.Equal(new PixelRect(x, y, width, height), JsonSerializer.Deserialize(json, _pixels));
    }


    /// <summary>
    /// Old decimal-comma coordinates retain their magnitude.
    /// </summary>
    [Fact]
    public void Read_AcceptsDecimalCommas()
    {
        const string json = "\"-1,5;2,5;30,5;40,5\"";

        Assert.Equal(new Rect(-1.5, 2.5, 30.5, 40.5), JsonSerializer.Deserialize(json, _rect));
        Assert.Equal(new PixelRect(-1, 2, 30, 40), JsonSerializer.Deserialize(json, _pixels));
    }
}

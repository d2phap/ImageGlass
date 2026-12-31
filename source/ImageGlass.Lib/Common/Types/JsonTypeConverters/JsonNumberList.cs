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
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ImageGlass.Common.Types.JsonTypeConverters;


internal static class JsonNumberList
{
    /// <summary>
    /// Format scale factors as percentages when requested.
    /// </summary>
    internal static string Format(double[] values, double scale = 1)
        => string.Join(';', values.Select(value => (value * scale).ToString(CultureInfo.InvariantCulture)));


    /// <summary>
    /// Read a list of numbers, skipping invalid entries.
    /// </summary>
    internal static double[] Parse(string? text, double scale = 1)
    {
        if (string.IsNullOrEmpty(text)) return [];

        var values = new List<double>();
        foreach (var field in text.Split(';'))
        {
            if (TryParseNumber(field, out var value)) values.Add(value / scale);
        }

        return [.. values];
    }


    /// <summary>
    /// Keep missing coordinates in place so sizes cannot become positions.
    /// </summary>
    internal static Rect ParseRect(string? text)
    {
        var fields = text?.Split(';', 5) ?? [];
        var x = ReadComponent(fields, 0);
        var y = ReadComponent(fields, 1);
        var width = Math.Max(0, ReadComponent(fields, 2));
        var height = Math.Max(0, ReadComponent(fields, 3));

        return new Rect(x, y, width, height);
    }


    /// <summary>
    /// Default a missing or invalid rectangle component to zero.
    /// </summary>
    private static double ReadComponent(string[] fields, int index)
        => index < fields.Length && TryParseNumber(fields[index], out var value) ? value : 0;


    /// <summary>
    /// Older writers used the local decimal separator and never grouped digits.
    /// </summary>
    private static bool TryParseNumber(string field, out double value)
        => double.TryParse(field.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value);
}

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
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ImageGlass.Common.Types.JsonTypeConverters;


/// <summary>
/// Store integers as a semicolon-delimited string.
/// </summary>
public class JsonArrayToIntConverter : JsonConverter<int[]>
{
    public override void Write(Utf8JsonWriter writer, int[] arr, JsonSerializerOptions options)
    {
        writer.WriteStringValue(string.Join(';', arr.Select(value => value.ToString(CultureInfo.InvariantCulture))));
    }


    public override int[] Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.GetString();
        if (string.IsNullOrEmpty(text)) return [];

        var values = new List<int>();
        foreach (var field in text.Split(';'))
        {
            if (int.TryParse(field, CultureInfo.InvariantCulture, out var value)) values.Add(value);
        }

        return [.. values];
    }
}

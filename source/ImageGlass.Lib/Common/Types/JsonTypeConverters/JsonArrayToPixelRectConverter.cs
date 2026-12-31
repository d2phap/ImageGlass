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
using ImageGlass.Common.Extensions;
using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ImageGlass.Common.Types.JsonTypeConverters;


/// <summary>
/// Store pixel coordinates and dimensions as a semicolon-delimited string.
/// </summary>
public class JsonArrayToPixelRectConverter : JsonConverter<PixelRect>
{
    public override void Write(Utf8JsonWriter writer, PixelRect rect, JsonSerializerOptions options)
    {
        writer.WriteStringValue(rect.ToRect(1).ToStringDelimiter());
    }


    public override PixelRect Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var rect = JsonNumberList.ParseRect(reader.GetString());
        return new PixelRect((int)rect.X, (int)rect.Y, (int)rect.Width, (int)rect.Height);
    }
}

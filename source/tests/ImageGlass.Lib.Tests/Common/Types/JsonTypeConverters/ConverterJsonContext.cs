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
using ImageGlass.Common.Types;
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace ImageGlass.Lib.Tests.Common.Types.JsonTypeConverters;


[JsonSerializable(typeof(DateTime))]
[JsonSerializable(typeof(Hotkey))]
[JsonSerializable(typeof(Hotkey[]))]
[JsonSerializable(typeof(MouseWheelAction))]
[JsonSerializable(typeof(Dictionary<MouseWheelEvent, MouseWheelAction>), TypeInfoPropertyName = "WheelActions")]
internal partial class ConverterJsonContext : JsonSerializerContext
{
    internal static ConverterJsonContext App { get; } = new(BHelper.CreateJsonOptions());


    /// <summary>
    /// Bind a property-level converter to the root value for isolated tests.
    /// </summary>
    internal static JsonTypeInfo<T> For<T>(JsonConverter<T> converter)
        => JsonMetadataServices.CreateValueInfo<T>(App.Options, converter);
}

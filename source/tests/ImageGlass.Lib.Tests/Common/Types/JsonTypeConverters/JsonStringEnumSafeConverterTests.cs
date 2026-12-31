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
using System.Text.Json;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Types.JsonTypeConverters;


public sealed class JsonStringEnumSafeConverterTests
{
    private static readonly ConverterJsonContext _context = ConverterJsonContext.App;


    /// <summary>
    /// Legacy numeric and case-insensitive names write back as current member names.
    /// </summary>
    [Theory]
    [InlineData("\"zOoM\"", MouseWheelAction.Zoom)]
    [InlineData("2", MouseWheelAction.PanVertically)]
    [InlineData("-1", (MouseWheelAction)(-1))]
    [InlineData("\"4\"", MouseWheelAction.BrowseImages)]
    [InlineData("42", (MouseWheelAction)42)]
    public void Read_AcceptsNamesAndLegacyNumbers(string json, MouseWheelAction expected)
    {
        var action = JsonSerializer.Deserialize(json, _context.MouseWheelAction);

        Assert.Equal(expected, action);
        Assert.Equal($"\"{expected}\"", JsonSerializer.Serialize(action, _context.MouseWheelAction));
    }


    /// <summary>
    /// A bad entry cannot abort the rest of the wheel settings.
    /// </summary>
    [Theory]
    [InlineData("\"RemovedAction\"")]
    [InlineData("null")]
    [InlineData("false")]
    [InlineData("1.5")]
    [InlineData("4294967297")]
    [InlineData("9223372036854775808")]
    [InlineData("""{"old":"Zoom"}""")]
    [InlineData("""["Zoom"]""")]
    public void Read_UsesDefaultAndContinues(string value)
    {
        var json = $$"""{"Scroll":{{value}},"ShiftAndScroll":"Zoom"}""";
        var actions = JsonSerializer.Deserialize(json, _context.WheelActions)!;

        Assert.Equal(MouseWheelAction.DoNothing, actions[MouseWheelEvent.Scroll]);
        Assert.Equal(MouseWheelAction.Zoom, actions[MouseWheelEvent.ShiftAndScroll]);
    }


    /// <summary>
    /// The fallback also applies to obsolete dictionary keys.
    /// </summary>
    [Fact]
    public void ReadAsPropertyName_HandlesCaseNumbersAndUnknownNames()
    {
        const string json = """{"ctrlAndScroll":"Zoom","3":"PanVertically","obsolete":"BrowseImages"}""";
        var actions = JsonSerializer.Deserialize(json, _context.WheelActions)!;

        Assert.Equal(MouseWheelAction.Zoom, actions[MouseWheelEvent.CtrlAndScroll]);
        Assert.Equal(MouseWheelAction.PanVertically, actions[MouseWheelEvent.ShiftAndScroll]);
        Assert.Equal(MouseWheelAction.BrowseImages, actions[default]);
    }


    /// <summary>
    /// Nonempty settings require enum support for both property names and values.
    /// </summary>
    [Fact]
    public void Config_RoundTripsWheelActionsByName()
    {
        var type = new ConfigJsonContext(BHelper.CreateJsonOptions()).Config;
        var config = new Config
        {
            MouseWheelActions = new() { [MouseWheelEvent.CtrlAndScroll] = MouseWheelAction.Zoom },
        };

        var saved = JsonSerializer.SerializeToElement(config, type);
        var actions = saved.GetProperty(nameof(Config.MouseWheelActions));
        Assert.Equal("Zoom", actions.GetProperty("CtrlAndScroll").GetString());
        var loaded = saved.Deserialize(type)!;
        Assert.Equal(MouseWheelAction.Zoom, loaded.MouseWheelActions[MouseWheelEvent.CtrlAndScroll]);
    }
}

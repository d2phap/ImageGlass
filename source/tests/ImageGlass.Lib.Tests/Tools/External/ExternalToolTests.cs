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
using Avalonia.Input;
using ImageGlass.Tools;
using System.Text.Json;
using Xunit;

namespace ImageGlass.Lib.Tests.Tools.External;


public class ExternalToolTests
{
    /// <summary>
    /// Rejects registrations that cannot be identified in the tool registry.
    /// </summary>
    [Fact]
    public void Deserialize_MissingToolIdThrows()
    {
        const string json = """{"Executable":"viewer"}""";

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(json, IgToolJsonContext.Default.ExternalTool));
    }


    /// <summary>
    /// Keeps minimal registrations detached until integration is explicitly enabled.
    /// </summary>
    [Fact]
    public void Deserialize_OnlyToolIdUsesDetachedDefaults()
    {
        const string json = """{"ToolId":"ext.viewer"}""";

        var tool = JsonSerializer.Deserialize(json, IgToolJsonContext.Default.ExternalTool);

        Assert.NotNull(tool);
        Assert.Equal("ext.viewer", tool.ToolId);
        Assert.False(tool.IsIntegrated);
        Assert.Empty(tool.Hotkeys);
        Assert.Empty(tool.Arguments);
        Assert.Empty(tool.Executable);
        Assert.Empty(tool.ToolName);
    }


    /// <summary>
    /// Preserves launch arguments and portable shortcut names across a settings save.
    /// </summary>
    [Fact]
    public void Serialize_IntegratedToolRoundTripsArgumentsAndHotkeys()
    {
        const string json = """
            {
              "ToolId": "ext.metadata",
              "ToolName": "Metadata",
              "Executable": "%TOOLS%/Metadata Viewer",
              "Arguments": "--open \"<file>\"",
              "IsIntegrated": true,
              "Hotkeys": ["Control+Shift+1", "X"]
            }
            """;
        var type = IgToolJsonContext.Default.ExternalTool;
        var tool = JsonSerializer.Deserialize(json, type);
        Assert.NotNull(tool);

        var saved = JsonSerializer.SerializeToElement(tool, type);
        var restored = saved.Deserialize(type);

        Assert.Equal("Ctrl+Shift+1", saved.GetProperty("Hotkeys")[0].GetString());
        Assert.NotNull(restored);
        Assert.Equal("ext.metadata", restored.ToolId);
        Assert.Equal("Metadata", restored.ToolName);
        Assert.Equal("%TOOLS%/Metadata Viewer", restored.Executable);
        Assert.Equal("--open \"<file>\"", restored.Arguments);
        Assert.True(restored.IsIntegrated);
        Assert.Collection(restored.Hotkeys,
            first =>
            {
                Assert.Equal(Key.D1, first.Key);
                Assert.Equal(KeyModifiers.Control | KeyModifiers.Shift, first.Modifiers);
            },
            second => Assert.Equal(Key.X, second.Key));
    }
}

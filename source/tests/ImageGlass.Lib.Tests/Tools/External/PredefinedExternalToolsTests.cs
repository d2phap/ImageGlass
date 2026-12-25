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
using ImageGlass.Common;
using ImageGlass.Tools;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace ImageGlass.Lib.Tests.Tools.External;


public class PredefinedExternalToolsTests
{
    /// <summary>
    /// Resolves the saved ExifGlass ID regardless of casing and uses the platform launcher.
    /// </summary>
    [Fact]
    public void Find_ExifGlassUsesPlatformDefaults()
    {
        var tool = PredefinedExternalTools.Find("tool_exifglass");

        Assert.NotNull(tool);
        Assert.Equal("Tool_ExifGlass", tool.ToolId);
        Assert.True(tool.IsIntegrated);
        var hotkey = Assert.Single(tool.Hotkeys);
        Assert.Equal(Key.X, hotkey.Key);
        Assert.Equal(KeyModifiers.None, hotkey.Modifiers);

        var executable = OperatingSystem.IsMacOS() ? "/Applications/ExifGlass.app"
            : OperatingSystem.IsLinux() ? "flatpak" : "exifglass";
        var arguments = OperatingSystem.IsLinux() ? "run io.github.d2phap.exifglass <file>" : "<file>";
        Assert.Equal(executable, tool.Executable);
        Assert.Equal(arguments, tool.Arguments);
    }


    /// <summary>
    /// Saving settings preserves the command and shortcut independently of the installation path.
    /// </summary>
    [Fact]
    public void Config_RoundTripsExifGlassRegistration()
    {
        var original = PredefinedExternalTools.Find(PredefinedExternalTools.EXIFGLASS_ID);
        Assert.NotNull(original);
        var config = new Config { Tools = [original] };
        var type = new ConfigJsonContext(BHelper.CreateJsonOptions()).Config;
        var saved = JsonSerializer.SerializeToElement(config, type);
        var restored = Assert.Single(saved.Deserialize(type)!.Tools);

        Assert.Equal(original.ToolId, restored.ToolId);
        Assert.Equal(original.Executable, restored.Executable);
        Assert.Equal(original.Arguments, restored.Arguments);
        Assert.True(restored.IsIntegrated);
        Assert.Equal(Key.X, Assert.Single(restored.Hotkeys).Key);
    }


    /// <summary>
    /// Leaves missing and user-defined tool IDs outside the predefined set.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ext.custom")]
    public void Find_UnrecognizedIdReturnsNull(string? id)
    {
        Assert.False(PredefinedExternalTools.IsPredefined(id));
        Assert.Null(PredefinedExternalTools.Find(id));
    }


    /// <summary>
    /// Editing a shortcut must leave the reset value intact.
    /// </summary>
    [Fact]
    public void Find_ReturnsIndependentHotkeys()
    {
        var tool = PredefinedExternalTools.Find(PredefinedExternalTools.EXIFGLASS_ID);
        Assert.NotNull(tool);
        Assert.Single(tool.Hotkeys).Key = Key.F1;

        var reset = PredefinedExternalTools.Find(tool.ToolId);

        Assert.NotNull(reset);
        Assert.Equal(Key.X, Assert.Single(reset.Hotkeys).Key);
    }


    /// <summary>
    /// Appends defaults in order once without moving custom tools.
    /// </summary>
    [Fact]
    public void Seed_AppendsMissingToolsOnlyOnce()
    {
        var custom = new ExternalTool { ToolId = "ext.custom" };
        var tools = new List<ExternalTool> { custom };

        Assert.True(PredefinedExternalTools.Seed(tools));
        Assert.False(PredefinedExternalTools.Seed(tools));

        Assert.Same(custom, tools[0]);
        Assert.Equal(PredefinedExternalTools.CreateAll().Select(t => t.ToolId),
            tools.Skip(1).Select(t => t.ToolId));
    }


    /// <summary>
    /// Preserves a customized registration even when the saved ID uses different casing.
    /// </summary>
    [Fact]
    public void Seed_PreservesCustomizedExifGlass()
    {
        var custom = new ExternalTool { ToolId = "TOOL_EXIFGLASS", Executable = "custom-viewer" };
        var tools = new List<ExternalTool> { custom };

        PredefinedExternalTools.Seed(tools);

        var exifGlass = Assert.Single(tools, t => string.Equals(
            t.ToolId, PredefinedExternalTools.EXIFGLASS_ID, StringComparison.OrdinalIgnoreCase));
        Assert.Same(custom, exifGlass);
    }
}

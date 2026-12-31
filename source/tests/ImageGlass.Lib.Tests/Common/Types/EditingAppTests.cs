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
using System.Collections.Generic;
using System.Text.Json;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Types;


public sealed class EditingAppTests
{
    /// <summary>
    /// Blank input cannot select the wildcard.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void GetFromExtension_RejectsBlankInput(string? extension)
    {
        Assert.Null(EditingApp.GetFromExtension(extension));
    }


    /// <summary>
    /// A specific association wins over a wildcard even when the file uses different casing.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GetFromExtension_PrefersExactMatch(bool wildcardFirst)
    {
        var fallback = new EditingApp("Fallback");
        var editor = new EditingApp("Editor");
        var apps = new Dictionary<string, EditingApp?> { [".jpeg"] = null };
        if (wildcardFirst) apps.Add(EditingApp.ALL_EXTENSIONS, fallback);
        apps.Add(" .jpg ;; .JPEG; ", editor);
        if (!wildcardFirst) apps.Add(EditingApp.ALL_EXTENSIONS, fallback);

        Assert.Same(editor, EditingApp.GetFromExtension(".jpeg", apps));
        Assert.Same(editor, EditingApp.GetFromExtension(".JPG", apps));
        Assert.Same(fallback, EditingApp.GetFromExtension(".jp", apps));
        apps.Remove(EditingApp.ALL_EXTENSIONS);
        Assert.Null(EditingApp.GetFromExtension(".png", apps));
    }


    /// <summary>
    /// The editing command preserves executable paths, quotes and macros.
    /// </summary>
    [Fact]
    public void Json_RoundTripsEditorAndDefaults()
    {
        var type = new EditingAppJsonContext(BHelper.CreateJsonOptions()).EditingApp;
        var empty = JsonSerializer.Deserialize("{}", type)!;
        Assert.Equal(("", "", ""), (empty.AppName, empty.Executable, empty.Argument));

        var editor = new EditingApp("Éditeur", @"C:\Program Files\Edit.exe", "--open \"<file>\"");
        var restored = JsonSerializer.SerializeToElement(editor, type).Deserialize(type)!;
        Assert.Equal(editor.AppName, restored.AppName);
        Assert.Equal(editor.Executable, restored.Executable);
        Assert.Equal(editor.Argument, restored.Argument);
        Assert.Contains(Const.FILE_MACRO, restored.Argument);
    }


    /// <summary>
    /// Only Windows offers Paint as a fallback.
    /// </summary>
    [Theory]
    [InlineData(OSType.Windows, "(Microsoft Paint)")]
    [InlineData(OSType.Mac, "")]
    [InlineData(OSType.Linux, "")]
    public void MenuLabel_UsesConfiguredEditorOrPlatformDefault(OSType os, string fallback)
    {
        Assert.Equal("(Editor)", EditingApp.GetMenuLabel(new EditingApp("Editor"), os));
        Assert.Equal(fallback, EditingApp.GetMenuLabel(null, os));
    }
}

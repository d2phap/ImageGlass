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
using System.IO;
using System.Linq;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Types;


public sealed class AppContractTests
{
    /// <summary>
    /// Launchers and shell integrations pass these switches verbatim.
    /// </summary>
    [Fact]
    public void Commands_KeepExternalSpellings()
    {
        Assert.Equal("--ig-single-instance", AppCmds.SINGLE_INSTANCE);
        Assert.Equal("--ig-startup-trace", AppCmds.STARTUP_TRACE);
        Assert.Equal("--ig-photo-trace", AppCmds.PHOTO_TRACE);
        Assert.Equal("--ig-no-quick-setup", AppCmds.NO_QUICK_SETUP);
        Assert.Equal("--ig-set-default-viewer", AppCmds.SET_DEFAULT_PHOTO_VIEWER);
        Assert.Equal("--ig-remove-default-viewer", AppCmds.REMOVE_DEFAULT_PHOTO_VIEWER);
        Assert.Equal("-p:MainWindowBounds=\"-10;20;800;600\"", BHelper.BuildConfigCmdLine("MainWindowBounds", "-10;20;800;600"));
        Assert.Equal(new[] { 0, 1, 2, 3 }, new[] { (int)IgExitCode.Done, (int)IgExitCode.AdminRequired,
            (int)IgExitCode.Error, (int)IgExitCode.Error_FileNotFound });
    }


    /// <summary>
    /// Each directory must stay a distinct child when combined with the config root.
    /// </summary>
    [Fact]
    public void Directories_AreDistinctRelativeNames()
    {
        string[] names = [Dir.Themes, Dir.ExtIcons, Dir.Language, Dir.Plugins, Dir.Credits,
            Dir.Cache, Dir.Cache_Thumbnails, Dir.Temporary, Dir.Logs, Dir.Transitions];

        Assert.Equal(names.Length, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var name in names)
        {
            Assert.StartsWith("_", name);
            Assert.Equal(name, Path.GetFileName(name));
            Assert.False(Path.IsPathRooted(name));
        }

        Assert.Equal("_plugins", Dir.Plugins);
        Assert.Equal("_lang", Dir.Language);
        Assert.Equal("_themes", Dir.Themes);
    }


    /// <summary>
    /// The built-in list can be used directly as file extensions without normalization.
    /// </summary>
    [Fact]
    public void ImageFormats_AreUniqueAndIncludeCommonFormats()
    {
        var extensions = Const.IMAGE_FORMATS.Split(';');
        Assert.Equal(extensions.Length, extensions.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(extensions, ext => Assert.Matches(@"^\.[a-z0-9]+$", ext));
        Assert.Contains(".png", extensions);
        Assert.Contains(".jpg", extensions);
        Assert.Contains(".avif", extensions);
        Assert.Contains(".jxl", extensions);
        Assert.Contains(".webp", extensions);
    }


    /// <summary>
    /// Presentation defaults preserve clear colors and the relative font hierarchy.
    /// </summary>
    [Fact]
    public void Defaults_UseTransparentEmptyColorAndOrderedTextSizes()
    {
        Assert.Equal(0u, Const.COLOR_EMPTY.ToUInt32());
        Assert.True(Const.FONT_SIZE_SMALL < Const.FONT_SIZE_BODY);
        Assert.True(Const.FONT_SIZE_BODY < Const.FONT_SIZE_SUBTITLE);
        Assert.True(Const.FONT_SIZE_SUBTITLE < Const.FONT_SIZE_TITLE);
        Assert.EndsWith("monospace", Const.FONT_CODE);
        Assert.Equal(120, Const.MOUSE_WHEEL_SCROLL_DELTA);
        Assert.Equal("imageglass", Const.APP_PROTOCOL);
        Assert.Equal("imageglass.org", Const.WEBSITE_HOST);
    }
}

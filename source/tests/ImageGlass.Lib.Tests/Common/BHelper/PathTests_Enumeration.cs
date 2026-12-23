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
using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Helpers;


public sealed partial class PathTests
{
    private static readonly HashSet<string> _extensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".png" };

    public static bool IsWindows => OperatingSystem.IsWindows();


    /// <summary>
    /// Hidden entries are optional, while system entries are always excluded.
    /// </summary>
    [Theory]
    [InlineData(false, false, FileAttributes.Hidden | FileAttributes.System)]
    [InlineData(true, true, FileAttributes.System)]
    public void GetEnumerationOptions_AppliesSearchFlags(bool includeHidden, bool recurse, FileAttributes expected)
    {
        var options = BHelper.GetEnumerationOptions(includeHidden, recurse);

        Assert.True(options.IgnoreInaccessible);
        Assert.Equal(recurse, options.RecurseSubdirectories);
        Assert.Equal(expected, BHelper.GetSkippedFileAttributes(includeHidden));
        Assert.Equal(expected, options.AttributesToSkip);
    }


    /// <summary>
    /// Sibling traversal accepts files and folders and skips nested-only or unsupported images.
    /// </summary>
    [Fact]
    public void GetSiblingDir_SearchesBothDirectionsWithoutWrapping()
    {
        var first = Path.GetDirectoryName(AddFile("a/first.JPG"));
        AddFile("b/nested/hidden.png");
        var current = AddFile("c/current.png");
        AddFile("d/readme.txt");
        var last = Path.GetDirectoryName(AddFile("e/last.jpg"));
        var currentDir = Path.GetDirectoryName(current) + Path.DirectorySeparatorChar;

        Assert.Equal(first, BHelper.GetSiblingDir(current, -1, _extensions, false));
        Assert.Equal(last, BHelper.GetSiblingDir(currentDir, 1, _extensions, false));
        Assert.Null(BHelper.GetSiblingDir(first, -1, _extensions, false));
        Assert.Null(BHelper.GetSiblingDir(last, 1, _extensions, false));
        Assert.Null(BHelper.GetSiblingDir(current, 0, _extensions, false));
        Assert.Null(BHelper.GetSiblingDir(null, 1, _extensions, false));
        Assert.Null(BHelper.GetSiblingDir(Path.Combine(_root.FullName, "missing"), 1, _extensions, false));
    }


    /// <summary>
    /// Only direct entries matching the configured extensions qualify.
    /// </summary>
    [Fact]
    public void DirContainsImage_DoesNotRecurseOrThrowOnMissingPaths()
    {
        AddFile("child/photo.png");
        AddFile("note.txt");
        Assert.False(BHelper.DirContainsImage(null, _extensions, true));
        Assert.False(BHelper.DirContainsImage(Path.Combine(_root.FullName, "missing"), _extensions, true));
        Assert.False(BHelper.DirContainsImage(_root.FullName, _extensions, true));

        AddFile("photo.JPG");
        Assert.True(BHelper.DirContainsImage(_root.FullName, _extensions, false));
    }


    /// <summary>
    /// Missing paths cannot be filtered by attributes.
    /// </summary>
    [Fact]
    public void IsPathSkippedByAttributes_AllowsUnknownPaths()
    {
        Assert.False(BHelper.IsPathSkippedByAttributes(null, false));
        Assert.False(BHelper.IsPathSkippedByAttributes(Path.Combine(_root.FullName, "gone"), false));
        Assert.False(BHelper.IsPathSkippedUnderRoot("", _root.FullName, false));
        Assert.False(BHelper.IsPathSkippedUnderRoot(AddFile("photo.jpg"), null, false));
    }


    /// <summary>
    /// Filtering stops at the selected root, even when that root is hidden.
    /// </summary>
    [Fact]
    public void IsPathSkippedUnderRoot_ChecksAncestorsOnlyBelowRoot()
    {
        var file = AddFile(".hidden/inner/file.jpg");
        var hidden = Path.Combine(_root.FullName, ".hidden");
        if (IsWindows) File.SetAttributes(hidden, FileAttributes.Hidden);

        Assert.False(BHelper.IsPathSkippedByAttributes(file, false));
        Assert.True(BHelper.IsPathSkippedUnderRoot(file, _root.FullName, false));
        Assert.False(BHelper.IsPathSkippedUnderRoot(file, _root.FullName, true));
        Assert.False(BHelper.IsPathSkippedUnderRoot(file, hidden + Path.DirectorySeparatorChar, false));
    }


    /// <summary>
    /// Navigation and direct enumeration must agree on hidden files and directories.
    /// </summary>
    [Fact(Skip = "Uses Windows file attributes.", SkipUnless = nameof(IsWindows))]
    public void GetSiblingDir_RespectsHiddenAndSystemAttributes()
    {
        var first = AddFile("a/first.jpg");
        var folder = Path.GetDirectoryName(AddFile("b/hidden-folder.jpg"))!;
        var hidden = AddFile("c/hidden.jpg");
        var system = AddFile("d/system.jpg");
        File.SetAttributes(folder, FileAttributes.Hidden);
        File.SetAttributes(hidden, FileAttributes.Hidden);
        File.SetAttributes(system, FileAttributes.System);

        Assert.Null(BHelper.GetSiblingDir(first, 1, _extensions, false));
        Assert.Equal(folder, BHelper.GetSiblingDir(first, 1, _extensions, true));
        Assert.False(BHelper.DirContainsImage(Path.GetDirectoryName(hidden), _extensions, false));
        Assert.True(BHelper.DirContainsImage(Path.GetDirectoryName(hidden), _extensions, true));
        Assert.True(BHelper.IsPathSkippedUnderRoot(hidden, _root.FullName, false));
        Assert.True(BHelper.IsPathSkippedByAttributes(system, true));
        Assert.False(BHelper.DirContainsImage(Path.GetDirectoryName(system), _extensions, true));
    }
}

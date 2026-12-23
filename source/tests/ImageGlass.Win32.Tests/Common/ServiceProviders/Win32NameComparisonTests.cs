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
using ImageGlass.Common.ServiceProviders.FileSearchService;
using ImageGlass.Common.Types;
using ImageGlass.Win32.Common.ServiceProviders;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Windows.Win32;
using Xunit;

namespace ImageGlass.Win32.Tests.Common.ServiceProviders;


public sealed class Win32NameComparisonTests
{
    /// <summary>
    /// Nulls sort before real names in ascending order and after them in descending order.
    /// </summary>
    [Theory]
    [InlineData(true, -1)]
    [InlineData(false, 1)]
    public void Compare_HandlesMissingAndEqualNames(bool ascending, int sign)
    {
        using var provider = new ComparisonProvider();
        var comparer = provider.Names(ascending, true);
        Assert.Equal(0, comparer.Compare(null, null));
        Assert.Equal(0, comparer.Compare("page.png", "page.png"));
        Assert.Equal(sign, comparer.Compare(null, ""));
        Assert.Equal(-sign, comparer.Compare("page.png", null));
    }


    /// <summary>
    /// Windows compares numbers by value and ignores differences in case.
    /// </summary>
    [Theory]
    [InlineData("file2.png", "file10.png", -1)]
    [InlineData("part12-frame10.jpg", "part12-frame9.jpg", 1)]
    [InlineData("photo.PNG", "PHOTO.png", 0)]
    [InlineData("写真3", "写真12", -1)]
    public void Compare_UsesWindowsLogicalNames(string x, string y, int sign)
    {
        using var provider = new ComparisonProvider();
        foreach (var isFile in new[] { false, true })
        {
            Assert.Equal(sign, Math.Sign(provider.Names(true, isFile).Compare(x, y)));
            Assert.Equal(-sign, Math.Sign(provider.Names(false, isFile).Compare(x, y)));
        }
    }


    /// <summary>
    /// Symbol and leading-zero ordering follows the running Windows version for files and folders.
    /// </summary>
    [Theory]
    [InlineData(ImageOrderType.Asc, true)]
    [InlineData(ImageOrderType.Desc, true)]
    [InlineData(ImageOrderType.Asc, false)]
    [InlineData(ImageOrderType.Desc, false)]
    public void SortFiles_MatchesShellOrderingForWatcherUpdates(ImageOrderType direction, bool group)
    {
        using var provider = new Win32FileSearchProvider();
        var options = new FileSearchOptions
        {
            GroupByDir = group,
            OrderType = direction,
            CompareMode = StringComparison.Ordinal,
        };
        string[] names = ["a1", "a01", "a_2", "a2", "a-2", "a10", "a(2)", "á1", "a.b", "[a]"];
        var paths = names.SelectMany(folder => names.Select(file => Path.Combine(folder, file + ".png"))).ToArray();
        var shell = Comparer<string>.Create((x, y) => direction == ImageOrderType.Asc
            ? PInvoke.StrCmpLogical(x, y)
            : PInvoke.StrCmpLogical(y, x));
        var expected = paths.OrderBy(path => group ? Path.GetDirectoryName(path)! : "", shell)
            .ThenBy(path => Path.GetFileName(path), shell);

        Assert.Equal(expected, provider.SortFiles(paths, options));
    }


    private sealed class ComparisonProvider : Win32FileSearchProvider
    {
        /// <summary>
        /// Exposes the comparer used for the requested path component.
        /// </summary>
        public IComparer<string?> Names(bool ascending, bool isFileName) => CreateNameComparer(ascending, isFileName);
    }
}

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
using System;
using System.Globalization;
using System.Linq;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.ServiceProviders.FileSearchService;


public class StringNaturalComparerTests
{
    /// <summary>
    /// Nulls precede empty strings in ascending order and follow them in descending order.
    /// </summary>
    [Theory]
    [InlineData(true, -1)]
    [InlineData(false, 1)]
    public void Compare_OrdersNullsAndEqualReferences(bool ascending, int expected)
    {
        var comparer = new StringNaturalComparer(ascending);
        var name = "page1.jpg";
        Assert.Equal(0, comparer.Compare((string?)null, null));
        Assert.Equal(0, comparer.Compare(name, name));
        Assert.Equal(expected, Math.Sign(comparer.Compare(null, "")));
        Assert.Equal(-expected, Math.Sign(comparer.Compare("", null)));
    }


    /// <summary>
    /// Every overload compares digit runs by value, including those larger than a machine integer.
    /// </summary>
    [Theory]
    [InlineData("", "a")]
    [InlineData("file", "file2")]
    [InlineData("file2", "file10")]
    [InlineData("file9a", "file10")]
    [InlineData("part2-frame9.png", "part2-frame11.png")]
    [InlineData("part2-frame10", "part3-frame2")]
    [InlineData("file12a", "file12b")]
    [InlineData("file000", "file00")]
    [InlineData("file00", "file0")]
    [InlineData("file033", "file33")]
    [InlineData("file7", "file008")]
    [InlineData("file010", "file011")]
    [InlineData("file184467440737095516159", "file184467440737095516160")]
    [InlineData("file999999999999999999999", "file1000000000000000000000")]
    [InlineData("写真2.jpg", "写真10.jpg")]
    public void Compare_OrdersStringsSpansAndMemoryConsistently(string earlier, string later)
    {
        var comparer = new StringNaturalComparer();
        var x = ("!" + earlier + "!").AsMemory(1, earlier.Length);
        var y = ("?" + later + "?").AsMemory(1, later.Length);
        Assert.True(StringNaturalComparer.Compare(x.Span, y.Span, StringComparison.Ordinal) < 0);

        foreach (var ascending in new[] { true, false })
        {
            comparer.OrderByAsc = ascending;
            var expected = ascending ? -1 : 1;
            Assert.Equal(expected, Math.Sign(comparer.Compare(earlier, later)));
            Assert.Equal(-expected, Math.Sign(comparer.Compare(later, earlier)));
            Assert.Equal(expected, Math.Sign(comparer.Compare(x.Span, y.Span)));
            Assert.Equal(expected, Math.Sign(comparer.Compare(x, y)));
            Assert.Equal(0, comparer.Compare(x.Span, earlier.AsSpan()));
        }
    }


    /// <summary>
    /// A case-insensitive comparison still orders the number after a case-only prefix difference.
    /// </summary>
    [Theory]
    [InlineData(StringComparison.OrdinalIgnoreCase)]
    [InlineData(StringComparison.CurrentCultureIgnoreCase)]
    [InlineData(StringComparison.InvariantCultureIgnoreCase)]
    public void Compare_RespectsCaseMode(StringComparison mode)
    {
        var comparer = new StringNaturalComparer();
        Assert.True(comparer.Compare("A10", "a2") < 0);
        comparer.CompareMode = mode;
        Assert.Equal(0, comparer.Compare("A2.JPG", "a2.jpg"));
        Assert.True(comparer.Compare("A10", "a2") > 0);
    }


    /// <summary>
    /// Numeric collation retains a deterministic order for equal numbers and case variants.
    /// </summary>
    [Fact]
    public void Compare_CollationBreaksTiesByOrdinalName()
    {
        var comparer = new StringNaturalComparer(compareMode: StringComparison.OrdinalIgnoreCase,
            collation: CultureInfo.InvariantCulture.CompareInfo);
        string[] names = ["page10", "page2", "Page1", "page02", "page1"];

        Assert.Equal(["Page1", "page1", "page02", "page2", "page10"], names.Order(comparer));
        comparer.OrderByAsc = false;
        Assert.Equal(["page10", "page2", "page02", "page1", "Page1"], names.Order(comparer));
    }


    /// <summary>
    /// The locale handles punctuation and accents while preserving numeric order.
    /// </summary>
    [Fact]
    public void Compare_UsesExplicitCollationWhenNumericOrderingIsAvailable()
    {
        var info = CultureInfo.InvariantCulture.CompareInfo;
        var comparer = new StringNaturalComparer(collation: info);
        var numeric = info.Compare("a2", "a10", CompareOptions.NumericOrdering) < 0;
        Assert.True(comparer.Compare("a2", "a10") < 0);
        Assert.Equal(numeric ? -1 : 1, Math.Sign(comparer.Compare("éa", "f")));
        Assert.True(comparer.Compare("a_b", "ab") < 0);
    }


    /// <summary>
    /// Only the last extension breaks base-name ties. Leading and decimal dots stay in the name.
    /// </summary>
    [Theory]
    [InlineData("photo.png", "photo-1.jpg", -1)]
    [InlineData("photo.jpg", "photo.png", -1)]
    [InlineData("photo", "photo.png", -1)]
    [InlineData("photo.", "photo", 1)]
    [InlineData("photo", "photo2", -1)]
    [InlineData("photo.v2.png", "photo.v10.jpg", -1)]
    [InlineData("photo.v2.z", "photo.v2-1.a", -1)]
    [InlineData("photo.raw2", "photo.raw10", -1)]
    [InlineData(".hidden", "!first", 1)]
    [InlineData(".hidden.png", ".hidden-1.bmp", -1)]
    [InlineData("frame1.25", "frame1-2", 1)]
    [InlineData("frame1.2.10", "frame1.2.3", 1)]
    [InlineData("file.JPG", "FILE.jpg", 0)]
    public void CompareFileName_SeparatesTheExtension(string left, string right, int expected)
    {
        var mode = StringComparison.OrdinalIgnoreCase;
        var comparer = new StringNaturalComparer(compareMode: mode, compareExtensionLast: true);
        Assert.Equal(expected, Math.Sign(StringNaturalComparer.CompareFileName(left, right, mode)));
        Assert.Equal(expected, Math.Sign(comparer.Compare(left, right)));
        comparer.OrderByAsc = false;
        Assert.Equal(-expected, Math.Sign(comparer.Compare(left, right)));
    }


    /// <summary>
    /// File names can prioritize the stem while directory components keep all their dots.
    /// </summary>
    [Fact]
    public void Compare_ExtensionPolicyCanBeChanged()
    {
        var comparer = new StringNaturalComparer();
        Assert.True(comparer.Compare("page.jpg", "page-2.jpg") > 0);
        comparer.CompareExtensionLast = true;
        Assert.True(comparer.Compare("page.jpg", "page-2.jpg") < 0);
    }
}

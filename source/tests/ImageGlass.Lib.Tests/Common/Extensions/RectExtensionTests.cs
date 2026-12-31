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
using SkiaSharp;
using System.Globalization;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Extensions;


public sealed class RectExtensionTests
{
    /// <summary>
    /// A rectangle needs two positive finite dimensions to have area.
    /// </summary>
    [Theory]
    [InlineData(1.5, 2.5, false)]
    [InlineData(0, 1, true)]
    [InlineData(1, 0, true)]
    [InlineData(-1, 4, true)]
    [InlineData(7, -3, true)]
    [InlineData(double.NaN, 5, true)]
    [InlineData(5, double.NaN, true)]
    [InlineData(double.PositiveInfinity, 5, true)]
    [InlineData(5, double.PositiveInfinity, true)]
    [InlineData(double.NegativeInfinity, 5, true)]
    [InlineData(5, double.NegativeInfinity, true)]
    public void IsEmpty_RectAndSizeAgree(double width, double height, bool empty)
    {
        var size = new Size(width, height);

        Assert.Equal(empty, size.IsEmpty);
        Assert.Equal(empty, new Rect(new Point(-2, 3), size).IsEmpty);
    }


    /// <summary>
    /// ImageGlass replaces only invalid components, preserving finite coordinates and dimensions.
    /// </summary>
    [Fact]
    public void Normalize_KeepsFiniteComponents()
    {
        var rect = new Rect(-4.25, 5, 8, 16.75);

        Assert.Equal(rect, Rect_Exts.Normalize(rect));
        Assert.Equal(new Rect(0, 5, 0, 16.75),
            Rect_Exts.Normalize(new Rect(double.NaN, 5, double.PositiveInfinity, 16.75)));
        Assert.Equal(new Rect(-4.25, 0, 8, 0),
            Rect_Exts.Normalize(new Rect(-4.25, double.NegativeInfinity, 8, double.NaN)));
    }


    /// <summary>
    /// Clipping is symmetric and never enlarges either input.
    /// </summary>
    [Theory]
    [InlineData(2, 3, 4, 5, 2, 3, 4, 5)]
    [InlineData(-4, -5, 20, 30, 0, 0, 10, 8)]
    [InlineData(-1.5, -2, 5, 5.5, 0, 0, 3.5, 3.5)]
    [InlineData(8, 6, 10, 9, 8, 6, 2, 2)]
    [InlineData(0, 0, 10, 8, 0, 0, 10, 8)]
    public void GetIntersection_ClipsAllEdges(double x, double y, double width, double height,
        double left, double top, double clippedWidth, double clippedHeight)
    {
        var bounds = new Rect(0, 0, 10, 8);
        var region = new Rect(x, y, width, height);
        var expected = new Rect(left, top, clippedWidth, clippedHeight);

        Assert.True(region.IntersectsWith(bounds));
        Assert.True(bounds.IntersectsWith(region));
        Assert.Equal(expected, region.GetIntersection(bounds));
        Assert.Equal(expected, bounds.GetIntersection(region));
        Assert.Equal(expected, region.GetIntersection(10, 8));
    }


    /// <summary>
    /// A selection completely outside the image must not be returned as an extractable region.
    /// </summary>
    [Theory]
    [InlineData(-5, 1, 3, 4)]
    [InlineData(12, 1, 3, 4)]
    [InlineData(2, -8, 3, 4)]
    [InlineData(2, 10, 3, 4)]
    public void GetIntersection_DisjointRectsHaveNoArea(double x, double y, double width, double height)
    {
        var bounds = new Rect(0, 0, 10, 8);
        var region = new Rect(x, y, width, height);

        Assert.False(region.IntersectsWith(bounds));
        Assert.False(bounds.IntersectsWith(region));
        Assert.True(region.GetIntersection(bounds).IsEmpty);
        Assert.True(bounds.GetIntersection(region).IsEmpty);
        Assert.True(region.GetIntersection(10, 8).IsEmpty);
    }


    /// <summary>
    /// An invalid origin cannot select a strip of the other rectangle.
    /// </summary>
    [Theory]
    [InlineData(double.NaN, 7)]
    [InlineData(3, double.NaN)]
    [InlineData(double.PositiveInfinity, 7)]
    [InlineData(3, double.NegativeInfinity)]
    public void GetIntersection_RejectsNonfiniteOrigins(double x, double y)
    {
        var bounds = new Rect(2, 3, 10, 20);
        var invalid = new Rect(x, y, 7, 11);

        Assert.False(bounds.IntersectsWith(invalid));
        Assert.False(invalid.IntersectsWith(bounds));
        Assert.True(bounds.GetIntersection(invalid).IsEmpty);
        Assert.True(invalid.GetIntersection(bounds).IsEmpty);
    }


    /// <summary>
    /// Clipping in client coordinates respects the origin of the displayed image.
    /// </summary>
    [Fact]
    public void GetIntersection_ClipsAgainstOffsetImageBounds()
    {
        var image = new Rect(-12, 25, 40, 30);
        var selection = new Rect(-20, 40, 32, 25);
        var expected = new Rect(-12, 40, 24, 15);

        Assert.Equal(expected, selection.GetIntersection(image));
        Assert.Equal(expected, image.GetIntersection(selection));
    }


    /// <summary>
    /// Edge and corner contact retain the selection position with zero area.
    /// </summary>
    [Theory]
    [InlineData(10, 1, 10, 1, 0, 2)]
    [InlineData(1, 8, 1, 8, 2, 0)]
    [InlineData(-2, 3, 0, 3, 0, 2)]
    [InlineData(3, -2, 3, 0, 2, 0)]
    [InlineData(10, 8, 10, 8, 0, 0)]
    [InlineData(-2, -2, 0, 0, 0, 0)]
    public void GetIntersection_PreservesEdgeAndCornerContact(double x, double y,
        double left, double top, double width, double height)
    {
        var region = new Rect(x, y, 2, 2);
        var bounds = new Rect(0, 0, 10, 8);
        var expected = new Rect(left, top, width, height);

        Assert.True(bounds.IntersectsWith(region));
        Assert.True(region.IntersectsWith(bounds));
        Assert.Equal(expected, bounds.GetIntersection(region));
        Assert.Equal(expected, region.GetIntersection(bounds));
        Assert.Equal(expected, region.GetIntersection(10, 8));
        Assert.True(expected.IsEmpty);
    }


    /// <summary>
    /// Invalid or empty inputs must not report an overlap with a valid region.
    /// </summary>
    [Theory]
    [InlineData(0, 2)]
    [InlineData(2, 0)]
    [InlineData(-1, 2)]
    [InlineData(2, -1)]
    [InlineData(2, double.NaN)]
    [InlineData(double.PositiveInfinity, 2)]
    [InlineData(2, double.PositiveInfinity)]
    public void IntersectsWith_RejectsEmptyDimensions(double width, double height)
    {
        var bounds = new Rect(0, 0, 10, 8);
        var empty = new Rect(3, 3, width, height);

        Assert.False(bounds.IntersectsWith(empty));
        Assert.False(empty.IntersectsWith(bounds));
        Assert.True(bounds.GetIntersection(empty).IsEmpty);
        Assert.True(empty.GetIntersection(bounds).IsEmpty);
    }


    /// <summary>
    /// Centering respects a nonzero work area origin and limits each axis independently.
    /// </summary>
    [Theory]
    [InlineData(40, 20, false, 40, 50, 40, 20)]
    [InlineData(40, 20, true, 40, 50, 40, 20)]
    [InlineData(140, 20, false, -10, 50, 140, 20)]
    [InlineData(140, 20, true, 10, 50, 100, 20)]
    [InlineData(40, 100, true, 40, 20, 40, 80)]
    [InlineData(140, 100, true, 10, 20, 100, 80)]
    public void CenterRectEx_OptionallyLimitsSize(double width, double height, bool limit,
        double x, double y, double expectedWidth, double expectedHeight)
    {
        var workArea = new Rect(10, 20, 100, 80);
        var result = workArea.CenterRectEx(new Rect(100, 200, width, height), limit);

        Assert.Equal(new Rect(x, y, expectedWidth, expectedHeight), result);
    }


    /// <summary>
    /// Saved bounds keep invariant decimal points and XYWH order across cultures.
    /// </summary>
    [Fact]
    public void ToStringDelimiter_UsesInvariantCoordinates()
    {
        var rect = new Rect(-10.5, 2.25, 4, 8);
        Assert.Equal(new[] { -10.5, 2.25, 4, 8 }, rect.ToArray());

        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.Equal("-10.5;2.25;4;8", rect.ToStringDelimiter());
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }


    /// <summary>
    /// Skia takes truncated edge coordinates, including the calculated right and bottom.
    /// </summary>
    [Fact]
    public void ToSKRectI_TruncatesAbsoluteEdges()
    {
        var rect = new Rect(-2.8, 3.6, 6.1, 7.8);

        Assert.Equal(new SKRectI(-2, 3, 3, 11), rect.ToSKRectI());
    }


    /// <summary>
    /// Fractional point coordinates truncate toward zero on either side of the origin.
    /// </summary>
    [Theory]
    [InlineData(12.9, -8.9, 12, -8)]
    [InlineData(-0.75, 0.75, 0, 0)]
    [InlineData(-3, 17, -3, 17)]
    public void ToPixelPoint_TruncatesCoordinates(double x, double y, int pixelX, int pixelY)
    {
        Assert.Equal(new PixelPoint(pixelX, pixelY), new Point(x, y).ToPixelPoint());
    }
}

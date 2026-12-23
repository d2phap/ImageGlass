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
using ImageGlass.Tools;
using System.Linq;
using Xunit;

namespace ImageGlass.Lib.Tests.Tools.Builtins.Projector;


public class ProjectorLayoutTests
{
    /// <summary>
    /// A single projector can occupy either half or any quarter of a screen.
    /// </summary>
    [Fact]
    public void GetLayouts_OffersAllSingleWindowPositions()
    {
        var layouts = ProjectorLayout.GetLayouts(1, 1.5);

        Assert.Equal(["2x1:0", "2x1:1", "1x2:0", "1x2:1", "2x2:0", "2x2:1", "2x2:2", "2x2:3"],
            layouts.Select(layout => layout.Id));
        foreach (var layout in layouts)
        {
            var used = Assert.Single(layout.UsedCells);
            Assert.Equal(0, layout.GetProjectorIndex(used));
            Assert.Equal(-1, layout.GetProjectorIndex((used + 1) % layout.CellCount));
        }
    }


    /// <summary>
    /// Two windows can stack or sit side by side, while larger sets share a bounded grid.
    /// </summary>
    [Theory]
    [InlineData(-1, "")]
    [InlineData(0, "")]
    [InlineData(2, "2x1:0,1 1x2:0,1")]
    [InlineData(3, "2x2:0,1,2")]
    [InlineData(4, "2x2:0,1,2,3")]
    [InlineData(5, "2x2:0,1,2,3")]
    public void GetLayouts_RespectsWindowCount(int count, string expected)
    {
        var layouts = ProjectorLayout.GetLayouts(count, 0.75);

        Assert.Equal(expected, string.Join(' ', layouts.Select(layout => layout.Id)));
    }


    /// <summary>
    /// The default layout splits the longer axis first, favoring columns on square screens.
    /// </summary>
    [Theory]
    [InlineData(1, 0.5, "1x2:0")]
    [InlineData(1, 2, "2x1:0")]
    [InlineData(2, 0.99, "1x2:0,1")]
    [InlineData(2, 1, "2x1:0,1")]
    [InlineData(3, 0.75, "2x2:0,1,2")]
    [InlineData(8, 2, "2x2:0,1,2,3")]
    public void GetDefault_FollowsScreenShape(int count, double aspect, string expected)
    {
        var layout = ProjectorLayout.GetDefault(count, aspect);

        Assert.Equal(expected, layout.Id);
        Assert.Contains(layout, ProjectorLayout.GetLayouts(count, aspect));
    }


    /// <summary>
    /// Empty work areas use the widescreen fallback.
    /// </summary>
    [Theory]
    [InlineData(0, 800, 16d / 9)]
    [InlineData(1024, 0, 16d / 9)]
    [InlineData(600, 800, 0.75)]
    public void GetAspectRatio_HandlesMissingDimensions(int w, int h, double expected)
    {
        Assert.Equal(expected, ProjectorLayout.GetAspectRatio(new PixelRect(0, 0, w, h)));
    }


    /// <summary>
    /// Adjacent tiles on an odd-sized monitor share edges without gaps or overlaps.
    /// </summary>
    [Fact]
    public void GetCellBounds_PartitionsEveryDesktopPixel()
    {
        var area = new PixelRect(-101, -20, 101, 51);
        var layout = ProjectorLayout.GetDefault(4, 2);

        Assert.Equal(new PixelRect(-101, -20, 50, 25), layout.GetCellBounds(area, 0));
        Assert.Equal(new PixelRect(-51, -20, 51, 25), layout.GetCellBounds(area, 1));
        Assert.Equal(new PixelRect(-101, 5, 50, 26), layout.GetCellBounds(area, 2));
        Assert.Equal(new PixelRect(-51, 5, 51, 26), layout.GetCellBounds(area, 3));
    }


    /// <summary>
    /// Thumbnail geometry retains subpixel precision.
    /// </summary>
    [Fact]
    public void GetCellBounds_PreservesFractionalCoordinates()
    {
        var layout = ProjectorLayout.GetDefault(3, 2);

        Assert.Equal(new Rect(55.5, 30.5, 50.5, 25.5), layout.GetCellBounds(new Rect(5, 5, 101, 51), 3));
        Assert.Equal(-1, layout.GetProjectorIndex(3));
        Assert.Equal(2, layout.GetProjectorIndex(2));
    }


    /// <summary>
    /// Independent instances compare by grid and occupied cells.
    /// </summary>
    [Fact]
    public void Equality_DistinguishesOccupiedCells()
    {
        var left = ProjectorLayout.GetDefault(1, 2);
        var choices = ProjectorLayout.GetLayouts(1, 2);

        Assert.True(left == choices[0]);
        Assert.Equal(left.GetHashCode(), choices[0].GetHashCode());
        Assert.True(left != choices[1]);
        Assert.NotEqual(left, ProjectorLayout.GetDefault(2, 2));
        Assert.Equal(new ProjectorTile(left, 0), new ProjectorTile(choices[0], 0));
    }
}

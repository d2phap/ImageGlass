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
using ImageGlass.UI.Viewer;
using Xunit;

namespace ImageGlass.Lib.Tests.Tools.Builtins.Projector;


public class ProjectorGeometryTests
{
    /// <summary>
    /// Position stays in desktop pixels on monitors to the left and above the primary display.
    /// </summary>
    [Fact]
    public void GetNormalBounds_CentersInWorkingArea()
    {
        var area = new PixelRect(-1920, -1040, 1920, 1040);

        Assert.Equal(new PixelRect(-1536, -832, 1152, 624), ProjectorWindow.GetNormalBounds(area));
    }


    /// <summary>
    /// A locked zoom factor has no starting value in a new projector.
    /// </summary>
    [Theory]
    [InlineData(ZoomMode.LockZoom, ZoomMode.AutoZoom)]
    [InlineData(ZoomMode.AutoZoom, ZoomMode.AutoZoom)]
    [InlineData(ZoomMode.ScaleToFit, ZoomMode.ScaleToFit)]
    [InlineData(ZoomMode.ScaleToFill, ZoomMode.ScaleToFill)]
    [InlineData(ZoomMode.ScaleToWidth, ZoomMode.ScaleToWidth)]
    [InlineData(ZoomMode.ScaleToHeight, ZoomMode.ScaleToHeight)]
    public void GetStartZoomMode_ReplacesOnlyLockedZoom(ZoomMode mode, ZoomMode expected)
    {
        Assert.Equal(expected, ProjectorWindow.GetStartZoomMode(mode));
    }


    /// <summary>
    /// The map grows from one to four projectors and then stops.
    /// </summary>
    [Theory]
    [InlineData(0, 96)]
    [InlineData(1, 96)]
    [InlineData(2, 112)]
    [InlineData(3, 128)]
    [InlineData(4, 144)]
    [InlineData(8, 144)]
    public void GetMapHeight_BoundsGrowth(int count, double expected)
    {
        Assert.Equal(expected, ProjectorToolControl.GetMapHeight(count));
    }


    /// <summary>
    /// The map respects desktop proportions between the minimum and scaled maximum widths.
    /// </summary>
    [Theory]
    [InlineData(96, 800, 1200, 120)]
    [InlineData(96, 2000, 1000, 196)]
    [InlineData(96, 6000, 1000, 360)]
    [InlineData(144, 6000, 1000, 540)]
    [InlineData(96, 0, 0, 100 * 16d / 9 - 4)]
    public void GetWidthForHeight_ScalesWithinLimits(double height, int widthPx, int heightPx, double expected)
    {
        var desktop = new PixelRect(-100, 0, widthPx, heightPx);

        Assert.Equal(expected, ScreenMapControl.GetWidthForHeight(height, desktop), 8);
    }


    /// <summary>
    /// The map leaves a gap between adjacent tiles and skips untiled windows.
    /// </summary>
    [Fact]
    public void GetCellRect_InsetsTiledWindows()
    {
        var slot = new Rect(10, 20, 106, 56);
        var layout = ProjectorLayout.GetDefault(2, 2);

        Assert.Null(ScreenMapControl.GetCellRect(null, slot));
        Assert.Equal(new Rect(14.5, 24.5, 47, 47), ScreenMapControl.GetCellRect(new ProjectorTile(layout, 0), slot));
        Assert.Equal(new Rect(64.5, 24.5, 47, 47), ScreenMapControl.GetCellRect(new ProjectorTile(layout, 1), slot));
    }


    /// <summary>
    /// A thumbnail label needs horizontal padding and its full text height.
    /// </summary>
    [Theory]
    [InlineData(48, 20, true)]
    [InlineData(49, 20, false)]
    [InlineData(48, 21, false)]
    public void IsFitting_ReservesLabelPadding(double width, double height, bool fits)
    {
        Assert.Equal(fits, LayoutThumbnailControl.IsFitting(new Size(width, height), new Rect(0, 0, 50, 20)));
    }


    /// <summary>
    /// Fade reversals resume at the current opacity and late frames stop at the target.
    /// </summary>
    [Fact]
    public void GetNextOpacity_HandlesReversalsAndLongFrames()
    {
        var halfway = ProjectorPointerControl.GetNextOpacity(0, 1, 75);

        Assert.Equal(0.5, halfway);
        Assert.Equal(0.25, ProjectorPointerControl.GetNextOpacity(halfway, 0, 37.5));
        Assert.Equal(0, ProjectorPointerControl.GetNextOpacity(halfway, 0, 500));
        Assert.Equal(1, ProjectorPointerControl.GetNextOpacity(halfway, 1, 500));
    }
}

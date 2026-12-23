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
using Avalonia.Media;
using ImageGlass.Common.Photoing;
using ImageGlass.Tools;
using System.Text.Json;
using Xunit;

namespace ImageGlass.Lib.Tests.Tools.Builtins.Projector;


public class ProjectorManagerTests
{
    /// <summary>
    /// A vacant cell in the shared layout can absorb an untiled window.
    /// </summary>
    [Fact]
    public void GetTilingLayout_ReusesAvailableCells()
    {
        var layout = ProjectorLayout.GetDefault(4, 1);
        ProjectorTile?[] tiles = [new(layout, 0), null, new(ProjectorLayout.GetDefault(4, 1), 3)];

        Assert.Equal(layout, ProjectorManager.GetSharedLayout(tiles));
        Assert.Equal(layout, ProjectorManager.GetTilingLayout(tiles, 1));
    }


    /// <summary>
    /// A single occupied quarter has no second assigned cell even though its grid has four cells.
    /// </summary>
    [Fact]
    public void GetTilingLayout_ExpandsWhenAssignedCellsRunOut()
    {
        var quarter = ProjectorLayout.GetLayouts(1, 1)[^1];
        ProjectorTile? tile = new(quarter, 3);

        Assert.Equal(quarter, ProjectorManager.GetTilingLayout([tile], 1));
        Assert.Equal("1x2:0,1", ProjectorManager.GetTilingLayout([tile, null], 0.75).Id);
    }


    /// <summary>
    /// Mixed layouts and untiled windows fall back to a fresh layout for the screen.
    /// </summary>
    [Fact]
    public void GetTilingLayout_HandlesMissingOrConflictingLayouts()
    {
        var choices = ProjectorLayout.GetLayouts(2, 1);
        ProjectorTile?[] mixed = [new(choices[0], 0), new(choices[1], 1)];

        Assert.Null(ProjectorManager.GetSharedLayout(mixed));
        Assert.Null(ProjectorManager.GetSharedLayout([null, null]));
        Assert.Equal(choices[1], ProjectorManager.GetTilingLayout(mixed, 0.75));
        Assert.Equal(choices[0], ProjectorManager.GetTilingLayout([null, null], 1.5));
    }


    /// <summary>
    /// Unsynced windows can share the pointer only when their image orientation matches.
    /// </summary>
    [Theory]
    [InlineData(false, FlipOptions.None, 0, true)]
    [InlineData(false, FlipOptions.None, -360, true)]
    [InlineData(false, FlipOptions.None, 90, false)]
    [InlineData(false, FlipOptions.Horizontal, 0, false)]
    [InlineData(false, FlipOptions.Vertical, 360, false)]
    [InlineData(true, FlipOptions.Horizontal, 90, true)]
    public void CanPointOn_AccountsForSyncAndTransforms(bool sync, FlipOptions flips, float rotation, bool expected)
    {
        Assert.Equal(expected, ProjectorManager.CanPointOn(sync, flips, rotation));
    }


    /// <summary>
    /// Closing or resetting another projector leaves saved colors at their original numbers.
    /// </summary>
    [Fact]
    public void BackgroundColors_RoundTripByProjectorNumber()
    {
        var options = new ProjectorConfig();
        Assert.True(options.EnableViewSync);
        Assert.False(options.ShowPointer);
        options.EnableViewSync = false;
        options.ShowPointer = true;

        var color = Color.FromArgb(128, 0x12, 0x34, 0x56);
        options.SetBackgroundColor(3, color);
        options.SetBackgroundColor(1, Colors.Red);
        options.SetBackgroundColor(1, null);

        var type = ProjectorConfigJsonContext.Default.ProjectorConfig;
        var saved = JsonSerializer.SerializeToElement(options, type).Deserialize(type);

        Assert.NotNull(saved);
        Assert.False(saved.EnableViewSync);
        Assert.True(saved.ShowPointer);
        Assert.Equal(["", "", "#12345680"], saved.BackgroundColors);
        Assert.Equal(color, saved.GetBackgroundColor(3, Colors.Blue));
        Assert.Null(saved.GetBackgroundColor(1, Colors.Blue));
    }


    /// <summary>
    /// Empty, invalid and fully transparent overrides inherit the slideshow color.
    /// </summary>
    [Fact]
    public void BackgroundColors_FallBackOrResolveAccent()
    {
        var options = new ProjectorConfig { BackgroundColors = [" ", "invalid", "#12345600", "accent:120"] };

        foreach (var number in new[] { 0, 1, 2, 3, 5 })
        {
            Assert.Null(options.GetBackgroundColor(number, Colors.Blue));
        }
        Assert.Equal(Color.FromArgb(120, 0, 0, 255), options.GetBackgroundColor(4, Colors.Blue));
    }
}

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
using ImageGlass.Common.Photoing;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Photos;


public class ImageOrientationTests
{
    /// <summary>
    /// Angles map to the nearest positive quarter turn, including repeated and reversed turns.
    /// </summary>
    [Theory]
    [InlineData(-810, 270)]
    [InlineData(-180, 180)]
    [InlineData(-46, 270)]
    [InlineData(-44, 0)]
    [InlineData(0, 0)]
    [InlineData(46, 90)]
    [InlineData(179, 180)]
    [InlineData(271, 270)]
    [InlineData(360, 0)]
    [InlineData(810, 90)]
    public void Rotate_NormalizesQuarterTurns(int degrees, int expected)
    {
        var orientation = ImageOrientation.Identity.Rotate(degrees);

        Assert.Equal(expected, orientation.Rotation);
        Assert.Equal(expected == 0, orientation.IsIdentity);
        Assert.False(orientation.IsMirrored);
    }


    /// <summary>
    /// A horizontal reflection followed by rotation represents all eight orientations.
    /// </summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(90, false)]
    [InlineData(90, true)]
    [InlineData(180, false)]
    [InlineData(180, true)]
    [InlineData(270, false)]
    [InlineData(270, true)]
    public void Orientation_RoundTripsAndPreservesDimensions(int degrees, bool mirrored)
    {
        var orientation = new ImageOrientation(degrees, mirrored);
        var swap = degrees is 90 or 270;

        Assert.Equal(orientation, ImageOrientation.From(orientation.Flips, degrees));
        Assert.Equal(swap, orientation.SwapsAxes);
        Assert.Equal(swap ? (37, 12001) : (12001, 37), orientation.GetSize(12001, 37));
        Assert.Equal(orientation, orientation.Flip(FlipOptions.Horizontal).Flip(FlipOptions.Horizontal));
        Assert.Equal(orientation, orientation.Flip(FlipOptions.Vertical).Flip(FlipOptions.Vertical));
        Assert.Equal(orientation.Rotate(180), orientation.Flip(FlipOptions.Horizontal | FlipOptions.Vertical));
    }


    /// <summary>
    /// Flips operate on the displayed axes, so a quarter turn changes which axis is mirrored.
    /// </summary>
    [Fact]
    public void Flip_AfterRotationUsesDisplayAxes()
    {
        var rotated = ImageOrientation.Identity.Rotate(90);
        var horizontal = rotated.Flip(FlipOptions.Horizontal);
        var vertical = rotated.Flip(FlipOptions.Vertical);

        Assert.Equal(new ImageOrientation(270, true), horizontal);
        Assert.Equal(new ImageOrientation(90, true), vertical);
        Assert.Equal(ImageOrientation.From(FlipOptions.Vertical, 90), horizontal);
        Assert.Equal(ImageOrientation.From(FlipOptions.Horizontal, 90), vertical);
        Assert.Equal(rotated, rotated.Flip(FlipOptions.None));
    }
}

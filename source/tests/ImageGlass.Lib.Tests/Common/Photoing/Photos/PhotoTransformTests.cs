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
using System.Collections.Generic;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Photos;


public class PhotoTransformTests
{
    /// <summary>
    /// Picking a frame alone does not edit its pixels.
    /// </summary>
    [Fact]
    public void FrameIndex_AloneDoesNotMarkAnEdit()
    {
        var transform = new PhotoTransform();
        Assert.Equal(-1, transform.FrameIndex);
        Assert.Equal(ImageOrientation.Identity, transform.Orientation);

        transform.FrameIndex = 2;

        Assert.False(transform.HasChanges);
    }


    /// <summary>
    /// Assigning an orientation updates both components before notifying the viewer.
    /// </summary>
    [Fact]
    public void Orientation_NotifiesOnceAndPreservesOtherEdits()
    {
        var transform = new PhotoTransform { FrameIndex = 2, IsColorInverted = true };
        var changes = new List<ImageOrientation>();
        transform.Changed += (sender, _) => changes.Add(sender.Orientation);
        var orientation = new ImageOrientation(270, true);

        transform.Orientation = orientation;
        transform.Orientation = orientation;

        Assert.Equal(orientation, Assert.Single(changes));
        Assert.Equal(FlipOptions.Horizontal, transform.Flips);
        Assert.Equal(270, transform.Rotation);
        Assert.True(transform.IsColorInverted);
        Assert.Equal(2, transform.FrameIndex);
    }


    /// <summary>
    /// Equivalent flip and rotation combinations do not cause another render.
    /// </summary>
    [Fact]
    public void Orientation_RecognizesEquivalentVerticalFlip()
    {
        var transform = new PhotoTransform { Flips = FlipOptions.Vertical, Rotation = 90 };
        var changes = 0;
        transform.Changed += (_, _) => changes++;

        transform.Orientation = new ImageOrientation(270, true);

        Assert.Equal(0, changes);
        Assert.Equal(new ImageOrientation(270, true), transform.Orientation);
    }


    /// <summary>
    /// Each edit notifies once and clearing restores the all-frames default in one notification.
    /// </summary>
    [Fact]
    public void Clear_ResetsAllEditsAndFrameScope()
    {
        var transform = new PhotoTransform { FrameIndex = 4 };
        var changes = 0;
        transform.Changed += (_, _) => changes++;

        transform.Flips = FlipOptions.Horizontal;
        transform.Flips = FlipOptions.Horizontal;
        Assert.True(transform.HasChanges);
        transform.Rotation = 90;
        transform.Rotation = 90;
        transform.IsColorInverted = true;
        transform.IsColorInverted = true;
        Assert.Equal(3, changes);

        transform.Clear();

        Assert.Equal(4, changes);
        Assert.Equal(-1, transform.FrameIndex);
        Assert.False(transform.IsColorInverted);
        Assert.Equal(ImageOrientation.Identity, transform.Orientation);
        Assert.False(transform.HasChanges);
    }
}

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
using ImageGlass.Tools;
using ImageGlass.UI.Viewer;
using Xunit;

namespace ImageGlass.Lib.Tests.Tools.Builtins.FrameNav;


public class FrameNavTests
{
    /// <summary>
    /// Continuous drag positions select pages at the midpoint between them.
    /// </summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.49, 0)]
    [InlineData(0.5, 1)]
    [InlineData(4.1, 4)]
    [InlineData(4.8, 5)]
    [InlineData(12, 12)]
    public void GetPageIndex_UsesNearestPage(double position, uint expected)
    {
        Assert.Equal(expected, FrameNavToolControl.GetPageIndex(position));
    }


    /// <summary>
    /// Clearing the photo also clears navigation, playback and the frame counter.
    /// </summary>
    [Fact]
    public void GetFrameInfo_WithoutPhotoClearsState()
    {
        var info = FrameNavToolControl.GetFrameInfo(null, null, 3);

        Assert.Equal((0u, 0u, false, false, false, string.Empty), info);
    }


    /// <summary>
    /// Paging, live video and animation are independent capabilities.
    /// </summary>
    [Theory]
    [InlineData(1, -1, false, false, 1, false, "1 / 1")]
    [InlineData(4, 2, false, false, 3, false, "3 / 4")]
    [InlineData(4, 0, true, false, 1, true, "1 / 4")]
    [InlineData(1, 0, false, true, 1, true, "1 / 1")]
    [InlineData(3, 7, false, false, 3, false, "3 / 3")]
    public void GetFrameInfo_UsesPhotoMetadataBeforeFirstEvent(uint count, int index, bool animated,
        bool live, uint number, bool canPlay, string text)
    {
        using var metadata = new PhotoMetadata
        {
            FrameCount = count,
            CanAnimate = animated,
            EmbeddedVideoOffsetFromEnd = live ? 100 : 0,
        };

        var info = FrameNavToolControl.GetFrameInfo(null, metadata, index);

        Assert.Equal((count, number, live, canPlay, false, text), info);
    }


    /// <summary>
    /// Opening the tool mid-playback shows the current frame and pause button immediately.
    /// </summary>
    [Fact]
    public void GetFrameInfo_OpensOnPlayingFrame()
    {
        using var metadata = new PhotoMetadata { FrameCount = 12, CanAnimate = true };

        var info = FrameNavToolControl.GetFrameInfo(null, metadata, 11, isAnimating: true);

        Assert.Equal((12u, 12u, false, true, true, "12 / 12"), info);
    }


    /// <summary>
    /// A live photo plays in a separate player and never shows an animation pause state.
    /// </summary>
    [Theory]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public void GetFrameInfo_EventOverridesMetadataButKeepsDisplayedIndex(bool live, bool animating, bool playing)
    {
        using var metadata = new PhotoMetadata { FrameCount = 1, EmbeddedVideoOffsetFromEnd = 100 };
        var frame = new PhotoFrameChangedEventArgs(true, animating, live)
        {
            FrameCount = 5,
            CurrentFrame = 4,
            LoopCount = 0,
            CurrentLoop = 0,
        };

        var info = FrameNavToolControl.GetFrameInfo(frame, metadata, 1);

        Assert.Equal((5u, 2u, live, true, playing, "2 / 5"), info);
    }
}

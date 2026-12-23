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
using ImageGlass.Common.Photoing;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Photos;


public class PhotoOptionsTests
{
    /// <summary>
    /// A default read requests the first frame at full resolution with orientation correction.
    /// </summary>
    [Fact]
    public void ReadOptions_DefaultToFullImage()
    {
        var options = new PhotoReadOptions();

        Assert.Equal((0u, 0u), (options.Width, options.Height));
        Assert.Equal(0, options.FrameIndex);
        Assert.True(options.CorrectRotation);
        Assert.False(options.SkipDisplayProfile);
        Assert.False(options.OnlyLoadRawPreview);
        Assert.False(options.OnlyLoadNonRawPreview);
    }


    /// <summary>
    /// Per-frame overrides and later configuration changes leave the original request intact.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void FromConfig_SnapshotsPreviewSettings(bool raw, bool other)
    {
        var config = new Config
        {
            EnableOnlyLoadRawPreview = raw,
            EnableOnlyLoadNonRawPreview = other,
            PreviewMinWidth = 900,
            PreviewMinHeight = 600,
        };

        var options = PhotoReadOptions.FromConfig(config, 2);
        var frame = options with { FrameIndex = 3, SkipDisplayProfile = true };
        config.PreviewMinHeight = 1;

        Assert.Equal(2, options.FrameIndex);
        Assert.False(options.SkipDisplayProfile);
        Assert.Equal(3, frame.FrameIndex);
        Assert.True(frame.SkipDisplayProfile);
        Assert.Equal(raw, frame.OnlyLoadRawPreview);
        Assert.Equal(other, frame.OnlyLoadNonRawPreview);
        Assert.Equal((900, 600), (frame.PreviewMinWidth, frame.PreviewMinHeight));
    }


    /// <summary>
    /// Opening a photo starts with all channels, no edits and no transition request.
    /// </summary>
    [Fact]
    public void LoadingOptions_DefaultToUneditedView()
    {
        var options = new PhotoLoadingOptions();

        Assert.True(options.UseCache);
        Assert.True(options.ResetZoom);
        Assert.Equal(ColorChannels.RGBA, options.Channels);
        Assert.Equal(ImageOrientation.Identity, options.Orientation);
        Assert.False(options.IsColorInverted);
        Assert.Null(options.Transition);
    }
}

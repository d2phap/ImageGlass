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
using ImageGlass.Common.Extensions;
using ImageGlass.Common.Photoing;
using SkiaSharp;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Photos;


public partial class PhotoTests
{
    /// <summary>
    /// The display copy transfers once, leaving the original available for editing and saving.
    /// </summary>
    [Fact]
    public async Task TakeDisplayFrameAsync_TransfersMatchingCopyOnlyOnce()
    {
        using var profile = SKColorSpace.CreateRgb(SKColorSpaceTransferFn.Linear, SKColorSpaceXyz.Rec2020);
        var pass = new DisplayColorPass(false, HdrTransferFunction.None, 0, null, profile);
        var source = CreateImage();
        using var photo = new Photo(source);
        var token = TestContext.Current.CancellationToken;

        await photo.PrepareDisplayFrameAsync(pass, token);
        await photo.PrepareDisplayFrameAsync(pass, token);
        Assert.Equal(6 * 3 * 4, photo.DisplayFrameBytes);

        using var display = await photo.TakeDisplayFrameAsync(source, pass with { });
        Assert.NotNull(display);
        Assert.NotSame(source, display);
        Assert.True(SKColorSpace.Equal(profile, display.ColorSpace));
        Assert.Same(source, photo.Bitmap);
        Assert.Equal(0, photo.DisplayFrameBytes);
        await photo.PrepareDisplayFrameAsync(pass, token);
        Assert.Null(await photo.TakeDisplayFrameAsync(source, pass));

        photo.UnloadBitmap();
        Assert.True(source.IsDisposed());
        Assert.False(display.IsDisposed());
    }


    /// <summary>
    /// A different source or display profile invalidates a prepared frame.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TakeDisplayFrameAsync_DiscardsStaleCopies(bool changeSource)
    {
        using var profile = SKColorSpace.CreateRgb(SKColorSpaceTransferFn.Linear, SKColorSpaceXyz.Rec2020);
        var pass = new DisplayColorPass(false, HdrTransferFunction.None, 0, null, profile);
        var source = CreateImage();
        using var other = CreateImage();
        using var photo = new Photo(source);
        await photo.PrepareDisplayFrameAsync(pass, TestContext.Current.CancellationToken);
        Assert.True(photo.DisplayFrameBytes > 0);

        var frame = changeSource ? other : source;
        var requested = changeSource ? pass : pass with { DestProfile = null };
        Assert.Null(await photo.TakeDisplayFrameAsync(frame, requested));
        Assert.Equal(0, photo.DisplayFrameBytes);
        Assert.False(source.IsDisposed());
    }


    /// <summary>
    /// Only a successfully loaded single-frame photo needs a display copy.
    /// </summary>
    [Theory]
    [InlineData(PhotoState.None, 1, false, true)]
    [InlineData(PhotoState.Preview, 1, false, true)]
    [InlineData(PhotoState.Loaded, 2, false, true)]
    [InlineData(PhotoState.Loaded, 1, true, true)]
    [InlineData(PhotoState.Loaded, 1, false, false)]
    public async Task PrepareDisplayFrameAsync_SkipsIneligiblePhotos(PhotoState state, uint frames, bool failed, bool convert)
    {
        using var profile = SKColorSpace.CreateRgb(SKColorSpaceTransferFn.Linear, SKColorSpaceXyz.Rec2020);
        var pass = new DisplayColorPass(false, HdrTransferFunction.None, 0, null, convert ? profile : null);
        using var photo = new Photo(CreateImage(), state);
        photo.Metadata.FrameCount = frames;
        if (failed) photo.Error = new InvalidDataException();

        await photo.PrepareDisplayFrameAsync(pass, TestContext.Current.CancellationToken);

        Assert.Equal(0, photo.DisplayFrameBytes);
    }
}

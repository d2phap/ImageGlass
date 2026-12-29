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
using ImageGlass.Common.Photoing;
using SkiaSharp;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Photos;


public partial class PhotoTests
{
    /// <summary>
    /// A renderer can finish its leased mip after navigation without substituting it for an edit.
    /// </summary>
    [Fact]
    public void FitMip_TracksSourceAndSurvivesUnload()
    {
        var source = PhotoTestFiles.Image(8, 4);
        using var photo = new Photo(source);
        using var edit = PhotoTestFiles.Image(8, 4, SKColors.Blue);
        var area = new PixelSize(4, 4);

        Assert.Equal(32, photo.PrepareFitMip(area, 32));
        Assert.Equal(0, photo.PrepareFitMip(area, 32));
        Assert.Null(photo.AcquireFitMip(edit));
        using var lease = photo.AcquireFitMip(source);
        Assert.NotNull(lease);
        Assert.Same(source, photo.Bitmap);
        Assert.Equal(4, lease.Image.Width);
        Assert.Equal(2, lease.Image.Height);

        photo.UnloadBitmap();
        Assert.Null(photo.AcquireFitMip(source));
        Assert.Equal(0, photo.DisplayFrameBytes);
        Assert.False(lease.Image.IsDisposed());
        lease.Dispose();
        Assert.True(lease.Image.IsDisposed());
    }


    /// <summary>
    /// Color-managed views use a mip from the display copy and retain the original for edits.
    /// </summary>
    [Fact]
    public async Task FitMip_UsesPreparedDisplayFrame()
    {
        using var profile = SKColorSpace.CreateSrgbLinear();
        var pass = new DisplayColorPass(false, HdrTransferFunction.None, 0, null, profile);
        var source = PhotoTestFiles.Image(8, 4);
        using var photo = new Photo(source);
        await photo.PrepareDisplayFrameAsync(pass, TestContext.Current.CancellationToken);
        var area = new PixelSize(4, 4);
        Assert.Equal(32, photo.PrepareFitMip(area, 32));
        Assert.Equal(160, photo.DisplayFrameBytes);
        Assert.Null(photo.AcquireFitMip(source));

        using var display = await photo.TakeDisplayFrameAsync(source, pass);
        Assert.NotNull(display);
        using var lease = photo.AcquireFitMip(display);
        Assert.NotNull(lease);
        Assert.True(SKColorSpace.Equal(profile, lease.Image.ColorSpace));
        Assert.Equal(32, photo.DisplayFrameBytes);
        Assert.Same(source, photo.Bitmap);
    }


    /// <summary>
    /// Manual zoom can switch back to the full texture before reaching actual size.
    /// </summary>
    [Theory]
    [InlineData(0.5, true)]
    [InlineData(0.70, true)]
    [InlineData(0.71, false)]
    [InlineData(1, false)]
    public void FitMip_FollowsNearestMipLevel(double zoom, bool expected)
        => Assert.Equal(expected, Photo.UsesFitMip(zoom));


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

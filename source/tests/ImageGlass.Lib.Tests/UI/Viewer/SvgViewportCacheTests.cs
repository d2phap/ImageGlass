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
using ImageGlass.Lib.Tests.Common.Photoing.Codecs.SvgCodecs;
using ImageGlass.UI.Viewer;
using SkiaSharp;
using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.UI.Viewer;


[Collection<SvgSettingsCollection>]
public sealed class SvgViewportCacheTests
{
    /// <summary>
    /// Only slow static pictures with usable fallback pixels need a viewport cache.
    /// </summary>
    [Theory]
    [InlineData(1, false, true, false)]
    [InlineData(250, false, true, true)]
    [InlineData(250, true, true, false)]
    [InlineData(250, false, false, false)]
    public void Eligibility(int elapsed, bool animated, bool hasFallback, bool expected)
    {
        var animation = animated ? "<animate attributeName='x' from='0' to='10' dur='1s'/>" : "";
        var markup = $"<svg xmlns='http://www.w3.org/2000/svg' width='40' height='30'><rect width='40' height='30'>{animation}</rect></svg>";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(markup));
        var svg = SvgCodec.LoadSvg(stream);
        var fallback = hasFallback ? SvgCodec.RasterizeThumbnail(svg.Picture!, 40) : null;
        using var source = new SkiaVectorSource(svg, new(40, 30), fallback)
        {
            FallbackRenderTime = TimeSpan.FromMilliseconds(elapsed),
        };

        Assert.Equal(animated, source.HasAnimations);
        Assert.Equal(expected, source.NeedsViewportCache);
    }


    /// <summary>
    /// Even at high zoom a large document only allocates the viewport and a border.
    /// </summary>
    [Theory]
    [InlineData(100, 100, 1920, 1080, 1)]
    [InlineData(100, 100, 1, 1, 1000)]
    [InlineData(0, 0, 7680, 4320, 1)]
    [InlineData(0, 0, 32000, 500, 1)]
    public void ViewportIsBounded(int x, int y, int width, int height, int zoom)
    {
        var request = new SvgViewportCache.View(SKRect.Create(x, y, width, height), zoom);
        var region = request.Expand(SKRect.Create(100000, 100000));
        var w = (int)Math.Round(region.Source.Width * region.Zoom);
        var h = (int)Math.Round(region.Source.Height * region.Zoom);
        Assert.InRange(w, 1, 8192);
        Assert.InRange(h, 1, 8192);
        Assert.InRange(w * h, 1, 16 * 1024 * 1024);
        Assert.True(region.Source.Contains(request.Source));
        if (width <= 1920) Assert.True(region.Covers(request));
    }


    /// <summary>
    /// The latest viewport sharpens after the original picture is released, including transparent content.
    /// </summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(137, -200)]
    public async Task Draw_RefinesAndReusesTheVisibleRegion(int originX, int originY)
    {
        using var recorder = new SKPictureRecorder();
        var canvas = recorder.BeginRecording(SKRect.Create(originX, originY, 1600, 800));
        using var red = new SKPaint { Color = new SKColor(255, 0, 0, 128) };
        canvas.DrawRect(SKRect.Create(originX + 720, originY + 350, 20, 30), red);
        var picture = recorder.EndRecording();
        using var backing = new SKBitmap(160, 80);
        backing.Erase(SKColors.Blue);
        using var fallback = SKImage.FromBitmap(backing);
        using var target = new SKBitmap(200, 100);
        using var screen = new SKCanvas(target);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cache = new SvgViewportCache(picture, () => ready.TrySetResult());
        picture.Dispose();

        var dest = SKRect.Create(200, 100);
        var source = SKRect.Create(700, 340, 100, 50);
        cache.Draw(screen, fallback, SKRect.Create(0, 0, 200, 100), dest, 1);
        cache.Draw(screen, fallback, source, dest, 2);
        Assert.Equal(SKColors.Blue, target.GetPixel(50, 40));
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        screen.Clear(SKColors.Transparent);
        cache.Draw(screen, fallback, source, dest, 2);
        Assert.Equal(red.Color, target.GetPixel(50, 40));
        Assert.Equal(SKColors.Transparent.Alpha, target.GetPixel(10, 10).Alpha);

        screen.Clear(SKColors.Transparent);
        cache.Draw(screen, fallback, SKRect.Create(710, 340, 100, 50), dest, 2);
        Assert.Equal(red.Color, target.GetPixel(30, 40));
        Assert.Equal(0, target.GetPixel(70, 40).Alpha);

        screen.Clear(SKColors.Transparent);
        cache.Draw(screen, fallback, SKRect.Create(970, 340, 100, 50), dest, 2);
        Assert.Equal(0, target.GetPixel(10, 40).Alpha);
        Assert.Equal(SKColors.Blue, target.GetPixel(190, 40));
    }
}

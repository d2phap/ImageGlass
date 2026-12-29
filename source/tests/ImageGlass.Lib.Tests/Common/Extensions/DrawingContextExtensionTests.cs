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
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using ImageGlass.Common.Extensions;
using SkiaSharp;
using System;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Extensions;


[CollectionDefinition(DisableParallelization = true)]
public sealed class DrawingCollection;


public sealed class DrawingSession : IAsyncDisposable
{
    private readonly HeadlessUnitTestSession _session = HeadlessUnitTestSession.StartNew(typeof(DrawingSession));


    /// <summary>
    /// Supply drawing and font services without starting ImageGlass or creating a window.
    /// </summary>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Application>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });


    /// <summary>
    /// Create and inspect mutable Avalonia resources on their owning dispatcher.
    /// </summary>
    public Task RunAsync(Action test) => _session.Dispatch(test, TestContext.Current.CancellationToken);


    /// <summary>
    /// Keep asynchronous viewer operations on the headless dispatcher.
    /// </summary>
    public Task<T> RunAsync<T>(Func<Task<T>> test) => _session.Dispatch<T>(test, TestContext.Current.CancellationToken);


    /// <summary>
    /// Release the drawing dispatcher when the test class finishes.
    /// </summary>
    public ValueTask DisposeAsync() => _session.DisposeAsync();
}


[Collection<DrawingCollection>]
public sealed class DrawingContextExtensionTests(DrawingSession session) : IClassFixture<DrawingSession>
{
    /// <summary>
    /// Record drawing commands independently of display scale or rasterization.
    /// </summary>
    private static DrawingGroup Record(Action<DrawingContext> draw)
    {
        var group = new DrawingGroup();
        using (var context = group.Open()) draw(context);
        return group;
    }


    /// <summary>
    /// Capture the geometry, fill and stroke of a single primitive.
    /// </summary>
    private static GeometryDrawing RecordShape(Action<DrawingContext> draw)
    {
        return Assert.IsType<GeometryDrawing>(Assert.Single(Record(draw).Children));
    }


    /// <summary>
    /// Mutable brushes preserve every channel and remain independent across calls.
    /// </summary>
    [Fact]
    public Task ToBrush_CreatesIndependentSolidColors() => session.RunAsync(() =>
    {
        var color = Color.FromArgb(45, 54, 63, 72);
        var brush = color.ToBrush();
        var other = color.ToBrush();

        Assert.Equal(color, brush.Color);
        brush.Color = Colors.Blue;
        Assert.Equal(color, other.Color);
    });


    /// <summary>
    /// Center and radius translate to the same bounds as the rectangle overloads.
    /// </summary>
    [Fact]
    public Task DrawEllipseEx_RecordsBoundsAndPaints() => session.RunAsync(() =>
    {
        var bounds = new Rect(10, 20, 12, 12);
        var circle = RecordShape(g => g.DrawEllipseEx(16, 26, 6, Colors.Red, Colors.Blue, 2));
        var ellipse = RecordShape(g => g.DrawEllipseEx(bounds, Colors.Red, Colors.Blue, 2));
        var sized = RecordShape(g => g.DrawEllipseEx(10, 20, 12, 12, Colors.Red, Colors.Blue, 2));

        foreach (var drawing in new[] { circle, ellipse, sized })
        {
            Assert.NotNull(drawing.Geometry);
            Assert.Equal(bounds, drawing.Geometry.Bounds);
            Assert.True(drawing.Geometry.FillContains(bounds.Center));
            Assert.False(drawing.Geometry.FillContains(new Point(11, 21)));
            Assert.Equal(Colors.Blue, Assert.IsAssignableFrom<ISolidColorBrush>(drawing.Brush).Color);
            Assert.NotNull(drawing.Pen);
            Assert.Equal(2, drawing.Pen.Thickness);
            Assert.Equal(Colors.Red, Assert.IsAssignableFrom<ISolidColorBrush>(drawing.Pen.Brush).Color);
        }
    });


    /// <summary>
    /// Rectangle overloads support square and rounded corners as well as outline-only shapes.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public Task DrawRectangleEx_PreservesBoundsAndCorners(float radius) => session.RunAsync(() =>
    {
        var bounds = new Rect(2, 4, 20, 30);
        var outline = RecordShape(g => g.DrawRectangleEx(bounds, radius, Colors.Red));
        var filled = RecordShape(g => g.DrawRectangleEx(2, 4, 20, 30, radius, Colors.Red, Colors.Blue, 4));

        foreach (var drawing in new[] { outline, filled })
        {
            Assert.NotNull(drawing.Geometry);
            Assert.Equal(bounds, drawing.Geometry.Bounds);
            Assert.True(drawing.Geometry.FillContains(bounds.Center));
        }
        Assert.Null(outline.Brush);
        Assert.Equal(1, outline.Pen?.Thickness);
        Assert.Equal(Colors.Blue, Assert.IsAssignableFrom<ISolidColorBrush>(filled.Brush).Color);
        Assert.Equal(4, filled.Pen?.Thickness);

        // DrawingGroup records the bounds but drops the corner radii.
        using var target = new RenderTargetBitmap(new PixelSize(32, 36));
        using (var context = target.CreateDrawingContext())
        {
            context.DrawRectangleEx(bounds, radius, null, Colors.Blue);
        }
        using var data = new MemoryStream();
        target.Save(data, PngBitmapEncoderOptions.Default);
        data.Position = 0;
        using var bitmap = SKBitmap.Decode(data);
        Assert.Equal(SKColors.Blue, bitmap.GetPixel(12, 19));
        Assert.Equal(radius == 0 ? 255 : 0, bitmap.GetPixel(2, 4).Alpha);
    });


    /// <summary>
    /// Both line overloads keep the supplied endpoints and stroke thickness.
    /// </summary>
    [Fact]
    public Task DrawLineEx_RecordsEndpointsAndPen() => session.RunAsync(() =>
    {
        var start = new Point(1.25, -3);
        var end = new Point(6, 8.5);
        var fromPoints = RecordShape(g => g.DrawLineEx(start, end, Colors.Orange, 2.5f));
        var fromNumbers = RecordShape(g => g.DrawLineEx(1.25, -3, 6, 8.5, Colors.Orange, 2.5f));

        foreach (var drawing in new[] { fromPoints, fromNumbers })
        {
            var line = drawing.Geometry;
            Assert.NotNull(line);
            Assert.Equal(new Rect(start, end), line.Bounds);
            Assert.True(line.TryGetPointAtDistance(0, out var first));
            Assert.True(line.TryGetPointAtDistance(line.ContourLength, out var last));
            Assert.Equal(start, first);
            Assert.Equal(end, last);
            Assert.NotNull(drawing.Pen);
            Assert.Equal(2.5, drawing.Pen.Thickness);
            Assert.Equal(Colors.Orange, Assert.IsAssignableFrom<ISolidColorBrush>(drawing.Pen.Brush).Color);
        }
    });


    /// <summary>
    /// Missing geometry, invalid sizes and degenerate lines produce no commands.
    /// </summary>
    [Fact]
    public Task DrawingHelpers_SkipDegenerateShapes() => session.RunAsync(() =>
    {
        var group = Record(g =>
        {
            g.DrawEllipseEx(0, 0, -1, Colors.Red, Colors.Blue);
            g.DrawEllipseEx(default(Rect), Colors.Red, Colors.Blue);
            g.DrawEllipseEx(0, 0, 0, 4, Colors.Red, Colors.Blue);
            g.DrawEllipseEx(0, 0, 3, 0, Colors.Red, Colors.Blue);
            g.DrawEllipseEx(0, 0, double.NaN, 1, Colors.Red, Colors.Blue);
            g.DrawEllipseEx(0, 0, 2, -1, Colors.Red, Colors.Blue);
            g.DrawRectangleEx(0, 0, -1, 5, 0, Colors.Red);
            g.DrawRectangleEx(new Rect(0, 0, 5, 0), 0, Colors.Red);
            g.DrawLineEx(2, 2, 2, 2, Colors.Red);
            g.DrawLineEx(new Point(0, 0), new Point(5, 8), Colors.Red, 0);
            g.DrawGeometryEx(null, Colors.Red);
        });

        Assert.Empty(group.Children);
    });


    /// <summary>
    /// The combination mode determines which portions of two overlapping rectangles are filled.
    /// </summary>
    [Theory]
    [InlineData(GeometryCombineMode.Union, true, true, true)]
    [InlineData(GeometryCombineMode.Intersect, false, true, false)]
    [InlineData(GeometryCombineMode.Exclude, true, false, false)]
    [InlineData(GeometryCombineMode.Xor, true, false, true)]
    public Task GetCombinedRectGeometryEx_AppliesMode(GeometryCombineMode mode,
        bool firstOnly, bool both, bool secondOnly) => session.RunAsync(() =>
    {
        var drawing = RecordShape(g =>
        {
            var shape = g.GetCombinedRectGeometryEx(new Rect(0, 0, 20, 20), new Rect(10, 0, 20, 20), 4, 0, mode);
            g.DrawGeometryEx(shape, Colors.Blue, Colors.Orange, 3);
        });

        var geometry = Assert.IsAssignableFrom<Geometry>(drawing.Geometry);
        Assert.Equal(firstOnly, geometry.FillContains(new Point(5, 10)));
        Assert.Equal(both, geometry.FillContains(new Point(15, 10)));
        Assert.Equal(secondOnly, geometry.FillContains(new Point(25, 10)));
        Assert.False(geometry.FillContains(new Point(0.1, 0.1)));
        Assert.Equal(secondOnly, geometry.FillContains(new Point(29.9, 0.1)));
        Assert.Equal(Colors.Orange, Assert.IsAssignableFrom<ISolidColorBrush>(drawing.Brush).Color);
        Assert.Equal(3, drawing.Pen?.Thickness);
    });


    /// <summary>
    /// Text measurement and drawing agree on the typeface and size.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task DrawTextEx_UsesMeasuredTypeface(bool bold, bool italic) => session.RunAsync(() =>
    {
        const string text = "ImageGlass";
        var family = FontFamily.Default;
        var size = default(Size);
        var group = Record(g =>
        {
            size = g.MeasureTextEx(text, family, 16, bold, italic);
            Assert.True(size.Width > 0);
            Assert.True(size.Height > 0);
            Assert.True(g.MeasureTextEx(text, family, 32, bold, italic).Width > size.Width);
            g.DrawTextEx(text, family, 16, 4, 5, Colors.Red, isBold: bold, isItalic: italic);
        });

        Drawing drawing = group;
        while (drawing is DrawingGroup container) drawing = Assert.Single(container.Children);
        var glyphs = Assert.IsType<GlyphRunDrawing>(drawing);
        Assert.Equal(Colors.Red, Assert.IsAssignableFrom<ISolidColorBrush>(glyphs.Foreground).Color);
        var run = glyphs.GlyphRun;
        Assert.NotNull(run);
        var expected = new Typeface(family, italic ? FontStyle.Italic : FontStyle.Normal,
            bold ? FontWeight.Bold : FontWeight.Normal).GlyphTypeface;
        Assert.Equal(expected.Style, run.GlyphTypeface.Style);
        Assert.Equal(expected.Weight, run.GlyphTypeface.Weight);
        Assert.Equal(16, run.FontRenderingEmSize);
        Assert.Equal(size.Width, run.Metrics.Width, 3);

        var offset = Record(g => g.DrawTextEx(text, family, 16, new Rect(14, 25, 200, 100), Colors.Blue,
            isBold: bold, isItalic: italic));
        var bounds = group.GetBounds();
        Assert.False(bounds.IsEmpty);
        Assert.Equal(bounds.Translate(new Vector(10, 20)), offset.GetBounds());
    });
}

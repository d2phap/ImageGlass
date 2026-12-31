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
using Avalonia.Media;
using ImageGlass.Common.Types;
using DrawingCollection = ImageGlass.Lib.Tests.Common.Extensions.DrawingCollection;
using DrawingSession = ImageGlass.Lib.Tests.Common.Extensions.DrawingSession;
using System;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Types;


[Collection<DrawingCollection>]
public sealed class ResxTests(DrawingSession session) : IClassFixture<DrawingSession>
{
    /// <summary>
    /// Resource names are stable keys for both lookup and dynamic bindings.
    /// </summary>
    [Fact]
    public void ResourceNames_MatchDeclaredKeys()
    {
        foreach (var id in Enum.GetValues<ResxId>())
        {
            Assert.Equal(id.ToString(), Resx.GetResxName(id));
            Assert.Equal(id.ToString(), Resx.CreateBinding(id).ResourceKey);
        }

        Assert.Equal("", Resx.GetResxName((ResxId)(-1)));
    }


    /// <summary>
    /// Resource changes affect subsequent lookups, and missing brushes use the fallback.
    /// </summary>
    [Fact]
    public Task BrushesAndIcons_UseApplicationResources() => session.RunAsync(() =>
    {
        const ResxId key = ResxId.IG_AccentBrush;
        Assert.Equal(Colors.Red, Resx.GetBrushColor(key, Colors.Red));
        Resx.Set(key, Colors.Blue);
        Assert.Equal(Colors.Red, Resx.GetBrushColor(key, Colors.Red));
        Resx.Set(key, new LinearGradientBrush());
        Assert.Equal(Colors.Red, Resx.GetBrushColor(key, Colors.Red));
        var brush = new SolidColorBrush(Colors.Blue);
        Resx.Set(key, brush);
        Assert.Same(brush, Resx.Get<IBrush>(key));
        Assert.Equal(Colors.Blue, Resx.GetBrushColor(key, Colors.Red));

        var icon = new StreamGeometry();
        Application.Current!.Resources[nameof(ResxIconId.IconSave)] = icon;
        Assert.Same(icon, Resx.GetIcon(ResxIconId.IconSave));
        Assert.Null(Resx.GetIcon(ResxIconId.IconClose));
    });


    /// <summary>
    /// Stock icons, SVGs and the window icon must resolve from the library assets.
    /// </summary>
    [Fact]
    public Task BundledAssets_CanBeLoaded() => session.RunAsync(() =>
    {
        foreach (var id in Enum.GetValues<StockIconId>())
        {
            using var icon = Resx.GetStockIcon(id);
            Assert.NotNull(icon);
            Assert.Equal(256, icon.PixelSize.Height);
        }

        foreach (var id in Enum.GetValues<ResxSvgId>())
        {
            var svg = Resx.GetSvg(id);
            Assert.NotNull(svg?.Source);
        }

        using var stream = Resx.GetDefaultWindowIconAsStream();
        Assert.NotNull(stream);
        Span<byte> header = stackalloc byte[4];
        stream.ReadExactly(header);
        Assert.Equal(new byte[] { 0, 0, 1, 0 }, header.ToArray());
        Assert.NotNull(Resx.GetDefaultWindowIcon());
    });


    /// <summary>
    /// Missing optional icons must not break the caller.
    /// </summary>
    [Fact]
    public Task MissingAssets_ReturnNull() => session.RunAsync(() =>
    {
        Assert.Null(Resx.GetIcon(null));
        Assert.Null(Resx.GetStockIcon(null));
        Assert.Null(Resx.GetSvg(null));
        Assert.Null(Resx.GetIcon((ResxIconId)(-1)));
        Assert.Null(Resx.GetStockIcon((StockIconId)(-1)));
        Assert.Null(Resx.GetSvg((ResxSvgId)(-1)));
    });
}

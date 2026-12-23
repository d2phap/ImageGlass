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
using ImageGlass.Tools;
using ImageGlass.UI.Viewer;
using Xunit;

namespace ImageGlass.Lib.Tests.Tools;


public class ToolHostTests
{
    /// <summary>
    /// The adapter defers creation and supplies an independent control on each open.
    /// </summary>
    [Fact]
    public void CreateToolControl_CallsFactoryOncePerOpen()
    {
        var calls = 0;
        var adapter = new ToolControlAdapter("test", viewer =>
        {
            calls++;
            return new HostedTool { Viewer = viewer };
        });
        Assert.Equal(0, calls);

        var first = adapter.CreateToolControl(null!);
        var second = adapter.CreateToolControl(null!);

        Assert.Equal(2, calls);
        Assert.NotSame(first, second);
        Assert.True(first.IsHosted);
        Assert.False(first.IsProPreview);
        Assert.Null(first.ToolIcon);
        Assert.Null(first.SaveSettings());
    }


    /// <summary>
    /// The watermark needs enough room on one side of the centered tool.
    /// </summary>
    [Theory]
    [InlineData(400, 300, 50, false)]
    [InlineData(399, 300, 50, true)]
    [InlineData(200, 300, 0, true)]
    [InlineData(500, 300, 60, false)]
    public void Watermark_AccountsForBothMargins(double slot, double tool, double label, bool crowded)
    {
        Assert.Equal(crowded, ToolHostControl.IsWatermarkCrowded(slot, tool, label));
    }


    private sealed class HostedTool : IToolControl
    {
        public string ToolId => "test";
        public string ToolName => "Test";
        public bool HasSettingsUI => false;
        public object? Settings => null;
        public ViewerControl Viewer { get; set; } = null!;
    }
}

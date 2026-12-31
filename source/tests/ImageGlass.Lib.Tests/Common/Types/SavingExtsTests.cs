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
using Avalonia.Platform.Storage;
using ImageGlass.Common.Photoing;
using ImageGlass.Common.Types;
using ImageGlass.Lib.Tests.Common.Photoing.Codecs.Registry;
using System;
using System.Linq;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Types;


public sealed class SavingExtsTests
{
    /// <summary>
    /// The first matching pattern wins, including aliases on a single choice.
    /// </summary>
    [Fact]
    public void FindChoice_MatchesCompletePatternsWithoutCase()
    {
        var jpeg = new FilePickerFileType("JPEG") { Patterns = ["*.jpg", "*.jpeg"] };
        FilePickerFileType[] choices = [new("Any"), jpeg, new("Other") { Patterns = ["*.jpeg"] }];

        Assert.Same(jpeg, SavingExts.FindChoice(choices, ".JPEG"));
        Assert.Null(SavingExts.FindChoice(choices, ".jp"));
        Assert.Null(SavingExts.FindChoice(choices, null));
        Assert.Null(SavingExts.FindChoice(choices, ""));
    }


    /// <summary>
    /// Plugin-only formats follow the built-ins in priority order with ordinal tie-breaking.
    /// </summary>
    [Fact]
    public void BuildChoices_DeduplicatesAndUsesTheWinningEncoder()
    {
        using var registry = new CodecRegistry();
        var original = SavingExts.BuildChoices(registry);
        string[] expected = ["*.png", "*.jpg", "*.jxl", "*.webp", "*.avif", "*.bmp", "*.gif", "*.tiff", "*.emf", "*.exif", "*.ico", "*.wmf"];
        Assert.Equal(expected, original.Select(item => Assert.Single(item.Patterns!)));
        registry.Register(new TestCodec("Low")
        {
            EncodingExtensions = [".zz", ".ac", ".ab"],
            MatchesEncode = (path, _) => path.EndsWith(".ab", StringComparison.Ordinal),
        });
        registry.Register(new TestCodec("High")
        {
            EncodePriority = 2000,
            EncodingExtensions = [".PNG", ".zz", ".ZZ"],
            MatchesEncode = (path, _) => path.EndsWith(".png", StringComparison.Ordinal) || path.EndsWith(".zz", StringComparison.Ordinal),
        });

        var choices = SavingExts.BuildChoices(registry);
        Assert.Equal(expected.Concat(["*.ZZ", "*.ab", "*.ac"]), choices.Select(item => Assert.Single(item.Patterns!)));
        Assert.Equal("PNG – Test High (*.png)", choices[0].Name);
        Assert.Equal("AB – Test Low (*.ab)", SavingExts.FindChoice(choices, ".ab")!.Name);
        Assert.DoesNotContain(original, item => item.Name.Contains("Test High", StringComparison.Ordinal));
        Assert.Equal(choices.Count, SavingExts.BuildChoices(registry).Count);
    }
}

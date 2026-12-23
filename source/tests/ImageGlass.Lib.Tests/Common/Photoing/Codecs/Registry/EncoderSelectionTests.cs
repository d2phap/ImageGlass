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
using System;
using System.Linq;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Codecs.Registry;


public class EncoderSelectionTests
{
    /// <summary>
    /// Adding or removing an encoder invalidates an earlier choice for the same extension.
    /// </summary>
    [Fact]
    public void SelectEncodeCodec_ReconsidersPriorityAfterRegistryChanges()
    {
        using var registry = new CodecRegistry();
        var original = new TestCodec("original");
        var preferred = new TestCodec("preferred") { EncodePriority = 2000 };
        registry.Register(original);
        Assert.Same(original, registry.SelectEncodeCodec("first.test"));

        registry.Register(preferred);
        Assert.Same(preferred, registry.SelectEncodeCodec("second.test"));

        registry.Unregister(preferred);
        Assert.Same(original, registry.SelectEncodeCodec("third.test"));
    }


    /// <summary>
    /// Cached choices must still accept the new path and context.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectEncodeCodec_RescansAfterCachedRejection(bool throws)
    {
        using var registry = new CodecRegistry();
        var preferred = new TestCodec("preferred")
        {
            MatchesEncode = (path, ctx) =>
            {
                if (path == "first.test" && ctx == CodecEncodeContext.Default) return true;
                if (throws) throw new FormatException();
                return false;
            },
        };
        var otherContext = new CodecEncodeContext();
        var backup = new TestCodec("backup")
        {
            MatchesEncode = (path, ctx) => path == "second.test" && ctx == otherContext,
        };
        registry.Register(preferred);
        registry.Register(backup);

        Assert.Same(preferred, registry.SelectEncodeCodec("first.test"));
        Assert.Same(backup, registry.SelectEncodeCodec("second.test", otherContext));
    }


    /// <summary>
    /// A cached single-frame choice cannot shadow a multi-frame writer.
    /// </summary>
    [Fact]
    public void SelectMultiFrameEncodeCodec_ProbesEachDestinationIndependently()
    {
        using var registry = new CodecRegistry();
        var single = new TestCodec("single");
        var context = new CodecEncodeContext();
        var multi = new TestCodec("multi")
        {
            MatchesMultiFrame = (path, ctx) => path == "movie.test" && ctx == context,
        };
        registry.Register(single);
        registry.Register(multi);

        Assert.Same(single, registry.SelectEncodeCodec("still.test"));
        Assert.Same(multi, registry.SelectMultiFrameEncodeCodec("movie.test", context));
        Assert.Null(registry.SelectMultiFrameEncodeCodec("still.test", context));
        Assert.Null(registry.SelectMultiFrameEncodeCodec("movie.test"));
        Assert.Same(single, registry.SelectEncodeCodec("movie.test"));
    }


    /// <summary>
    /// Decode-only plugins are excluded even if their encode predicates would accept the destination.
    /// </summary>
    [Fact]
    public void GetEncodingExtensions_ListsAllWritersByPriority()
    {
        using var registry = new CodecRegistry();
        registry.Register(new TestCodec("reader") { SupportsEncoding = false, MatchesMultiFrame = (_, _) => true });
        var lower = new TestCodec("lower");
        var higher = new TestCodec("higher") { EncodePriority = 2000, EncodingExtensions = [".test", ".alt"] };
        registry.Register(lower);
        registry.Register(higher);

        var formats = registry.GetEncodingExtensions().Where(e => e.IsPlugin);

        Assert.Equal([(".test", higher.CodecName, 2000, true), (".alt", higher.CodecName, 2000, true),
            (".test", lower.CodecName, 1000, true)], formats);
        Assert.Same(higher, registry.SelectEncodeCodec("out.test"));
        Assert.Null(registry.SelectMultiFrameEncodeCodec("out.test"));
    }


    /// <summary>
    /// File-type settings accept extensions with or without the leading dot.
    /// </summary>
    [Theory]
    [InlineData("test")]
    [InlineData(".test")]
    public void GetEncodeCodecInfo_ProbesAnExtensionAsAFile(string extension)
    {
        using var registry = new CodecRegistry();
        var writer = new TestCodec("writer") { MatchesEncode = (path, _) => path == "_.test" };
        registry.Register(writer);

        var info = registry.GetEncodeCodecInfo(extension);

        Assert.NotNull(info);
        Assert.Equal(writer.CodecId, info.CodecId);
        Assert.True(info.IsPlugin);
        Assert.True(info.SupportsEncoding);
    }


    /// <summary>
    /// A blank extension has no associated encoder even with a catch-all writer.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void GetEncodeCodecInfo_IgnoresEmptyExtension(string extension)
    {
        using var registry = new CodecRegistry();
        registry.Register(new TestCodec("writer"));

        Assert.Null(registry.GetEncodeCodecInfo(extension));
    }
}

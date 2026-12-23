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


public class CodecRegistryTests
{
    /// <summary>
    /// The fallback is also the only built-in writer.
    /// </summary>
    [Fact]
    public void BuiltIns_ReportDecodeOrderAndFallback()
    {
        using var registry = new CodecRegistry();

        var codecs = registry.GetCodecInfos();

        Assert.Equal(["svg.skia", "skiasharp", "magick.net"], codecs.Select(c => c.CodecId));
        var fallback = Assert.Single(codecs, c => c.IsFallback);
        Assert.Equal(registry.FallbackDecodeCodec.CodecId, fallback.CodecId);
        Assert.Same(fallback, Assert.Single(codecs, c => c.SupportsEncoding));
        Assert.All(codecs, c => Assert.False(c.IsPlugin));
        Assert.False(CodecRegistry.IsPluginCodec(null));
        Assert.False(CodecRegistry.IsPluginCodec(registry.FallbackDecodeCodec));
    }


    /// <summary>
    /// A failed duplicate registration and removal by a different instance leave the original intact.
    /// </summary>
    [Fact]
    public void Register_RejectsDuplicateIdAndUnregisterRequiresSameInstance()
    {
        using var registry = new CodecRegistry();
        var original = new TestCodec("a");
        var duplicate = new TestCodec("a");
        registry.Register(original);

        Assert.Throws<InvalidOperationException>(() => registry.Register(duplicate));
        Assert.False(registry.Unregister(duplicate));
        Assert.Same(original, registry.SelectMetadataCodec("photo.raw"));
        Assert.True(registry.Unregister(original));
        Assert.False(registry.Unregister(original));

        registry.Register(duplicate);
        Assert.Same(duplicate, registry.SelectMetadataCodec("photo.raw"));
    }


    /// <summary>
    /// Each operation ranks codecs by its own priority.
    /// </summary>
    [Fact]
    public void Select_UsesIndependentPriorities()
    {
        using var registry = new CodecRegistry();
        using var metadata = new PhotoMetadata();
        var reader = new TestCodec("reader") { MetadataPriority = 2000 };
        var decoder = new TestCodec("decoder") { DecodePriority = 2000 };
        var encoder = new TestCodec("encoder") { EncodePriority = 2000 };
        registry.Register(decoder);
        registry.Register(encoder);
        registry.Register(reader);

        Assert.Same(reader, registry.SelectMetadataCodec("photo.raw"));
        Assert.Same(decoder, registry.SelectDecodeCodec(metadata, new()));
        Assert.Same(encoder, registry.SelectEncodeCodec("out.test"));
    }


    /// <summary>
    /// Tied codecs follow registration order, including after removal and re-registration.
    /// </summary>
    [Fact]
    public void Select_TiesUseRegistrationOrder()
    {
        using var registry = new CodecRegistry();
        using var metadata = new PhotoMetadata();
        var first = new TestCodec("z") { MatchesMultiFrame = (_, _) => true };
        var second = new TestCodec("a") { MatchesMultiFrame = (_, _) => true };
        registry.Register(first);
        registry.Register(second);

        Assert.Same(first, registry.SelectMetadataCodec("photo.raw"));
        Assert.Same(first, registry.SelectDecodeCodec(metadata, new()));
        Assert.Same(first, registry.SelectEncodeCodec("out.test"));
        Assert.Same(first, registry.SelectMultiFrameEncodeCodec("out.test"));

        registry.Unregister(first);
        registry.Register(first);

        Assert.Same(second, registry.SelectMetadataCodec("photo.raw"));
        Assert.Same(second, registry.SelectDecodeCodec(metadata, new()));
        Assert.Same(second, registry.SelectEncodeCodec("out.test"));
        Assert.Same(second, registry.SelectMultiFrameEncodeCodec("out.test"));
    }


    /// <summary>
    /// A throwing probe must leave the other codecs available.
    /// </summary>
    [Fact]
    public void Select_SkipsFailedProbes()
    {
        using var registry = new CodecRegistry();
        using var metadata = new PhotoMetadata();
        registry.Register(new TestCodec("broken")
        {
            MatchesMetadata = _ => throw new FormatException(),
            MatchesDecode = (_, _) => throw new FormatException(),
            MatchesEncode = (_, _) => throw new FormatException(),
            MatchesMultiFrame = (_, _) => throw new FormatException(),
        });
        var next = new TestCodec("next") { MatchesMultiFrame = (_, _) => true };
        registry.Register(next);

        Assert.Same(next, registry.SelectMetadataCodec("photo.raw"));
        Assert.Same(next, registry.SelectDecodeCodec(metadata, new()));
        Assert.Same(next, registry.SelectEncodeCodec("out.test"));
        Assert.Same(next, registry.SelectMultiFrameEncodeCodec("out.test"));
    }


    /// <summary>
    /// A snapshot survives unregistering its codec and keeps its advertised capabilities.
    /// </summary>
    [Fact]
    public void GetCodecInfos_SnapshotsPluginCapabilities()
    {
        using var registry = new CodecRegistry();
        var codec = new TestCodec("raw") { DecodePriority = 302, EncodePriority = 401 };
        registry.Register(codec);
        var snapshot = registry.GetCodecInfos();
        registry.Unregister(codec);

        var info = Assert.Single(snapshot, c => c.IsPlugin);
        Assert.True(CodecRegistry.IsPluginCodec(codec));
        Assert.False(info.IsFallback);
        Assert.Equal(codec.CodecId, info.CodecId);
        Assert.Equal(codec.CodecName, info.CodecName);
        Assert.Equal(302, info.DecodePriority);
        Assert.Equal([".raw"], info.DecodingExtensions);
        Assert.True(info.SupportsEncoding);
        Assert.Equal(401, info.EncodePriority);
        Assert.Equal([".test"], info.EncodingExtensions);
        Assert.DoesNotContain(registry.GetCodecInfos(), c => c.IsPlugin);
    }


    /// <summary>
    /// Disposal releases only registered codecs and clears cached selections.
    /// </summary>
    [Fact]
    public void Dispose_ReleasesRegisteredInstancesOnce()
    {
        var registry = new CodecRegistry();
        var registered = new TestCodec("active");
        using var removed = new TestCodec("removed");
        registry.Register(registered);
        registry.Register(removed);
        registry.Unregister(removed);
        Assert.Same(registered, registry.SelectEncodeCodec("out.test"));

        registry.Dispose();
        registry.Dispose();

        Assert.Equal(1, registered.DisposeCount);
        Assert.Equal(0, removed.DisposeCount);
        Assert.Empty(registry.GetCodecInfos());
        Assert.Empty(registry.GetEncodingExtensions());
        Assert.Null(registry.SelectEncodeCodec("out.test"));
    }
}

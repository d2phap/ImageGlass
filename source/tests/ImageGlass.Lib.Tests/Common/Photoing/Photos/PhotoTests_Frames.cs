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
using ImageGlass.Lib.Tests.Common.Photoing.Codecs.Registry;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Photos;


public partial class PhotoTests
{
    /// <summary>
    /// Only the Magick fallback supports the preferred page from metadata.
    /// </summary>
    [Fact]
    public void GetDefaultFrameIndex_RespectsTheSelectedDecoder()
    {
        using var registry = new CodecRegistry();
        using var photo = new TestPhoto(registry, "icon.ico");
        photo.Metadata.FrameCount = 3;
        photo.Metadata.DefaultFrameIndex = 1;

        Assert.Equal(1, photo.GetDefaultFrameIndex());
        registry.Register(new TestCodec("native"));
        Assert.Equal(0, photo.GetDefaultFrameIndex());
    }


    /// <summary>
    /// A page switch replaces the cached frame while a background decode leaves it intact.
    /// </summary>
    [Fact]
    public async Task GetFrameAsync_CachesTheDisplayedPageAndKeepsDetachedDecodesSeparate()
    {
        using var registry = new CodecRegistry();
        using var photo = new TestPhoto(registry);
        var reads = new List<PhotoReadOptions>();
        registry.Register(new TestCodec("test")
        {
            ReadMetadata = (path, _, _) => new PhotoMetadata(path) { FrameCount = 3 },
            Decode = (_, options, _, _) =>
            {
                reads.Add(options);
                return Raster(options.FrameIndex);
            },
        });

        await photo.LoadAsync(false);
        Assert.Null(photo.Error);
        var first = Assert.IsType<SKImage>(photo.Bitmap);
        Assert.Same(first, await photo.GetFrameAsync(0));

        var second = Assert.IsType<SKImage>(await photo.GetFrameAsync(1));
        Assert.Same(second, await photo.GetFrameAsync(1));
        Assert.True(first.IsDisposed());
        Assert.True(photo.HasBakedDisplayProfile);
        Assert.Equal(new Size(7, 3), photo.Size);

        var options = new PhotoReadOptions { SkipDisplayProfile = true, FrameIndex = 12 };
        using var detached = await photo.DecodeStaticFrameAsync(2, options, TestContext.Current.CancellationToken);
        Assert.NotNull(detached);
        Assert.Equal(8, detached.Width);
        Assert.Equal(12, options.FrameIndex);
        Assert.Collection(reads,
            initial => Assert.Equal(0, initial.FrameIndex),
            displayed => Assert.Equal(1, displayed.FrameIndex),
            background => Assert.Equal(options with { FrameIndex = 2 }, background));
        Assert.Same(second, photo.Bitmap);
        Assert.False(second.IsDisposed());
        Assert.Equal(1, photo.FrameIndex);
        Assert.True(photo.HasBakedDisplayProfile);
        Assert.Equal(new Size(7, 3), photo.Size);
    }


    /// <summary>
    /// Pre-cancelled background reads leave the displayed page usable.
    /// </summary>
    [Fact]
    public async Task DecodeStaticFrameAsync_CancelsBeforeDecoding()
    {
        using var registry = new CodecRegistry();
        using var photo = new TestPhoto(registry, CreateImage());
        var first = photo.Bitmap;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => photo.DecodeStaticFrameAsync(1, cancel.Token));
        Assert.Same(first, photo.Bitmap);
    }


    /// <summary>
    /// An animation keeps its frame provider across a rename and releases it on unload.
    /// </summary>
    [Fact]
    public async Task GetFrameAsync_DelegatesToTheOwnedAnimator()
    {
        using var registry = new CodecRegistry();
        using var frame = CreateImage();
        using var photo = new TestPhoto(registry);
        var animator = new TestAnimator(frame);
        registry.Register(new TestCodec("animation")
        {
            ReadMetadata = (path, _, _) => new PhotoMetadata(path) { FrameCount = 2 },
            Decode = (_, _, _, _) => new CodecDecodeResult
            {
                Animator = animator,
                ContentKind = CodecContentKind.Animation,
                Size = new Size(frame.Width, frame.Height),
                CodecId = "animation",
            },
        });

        await photo.LoadAsync(false);
        Assert.Null(photo.Error);
        Assert.Same(animator, photo.Bitmap);
        Assert.False(animator.IsDisposed);
        Assert.Same(frame, await photo.GetFrameAsync(1));
        Assert.Equal(1, photo.FrameIndex);
        photo.FilePath = "moved.gif";
        Assert.Equal(photo.FilePath, animator.FilePath);

        photo.UnloadBitmap();
        Assert.True(animator.IsDisposed);
        Assert.Null(photo.Bitmap);
    }


    private sealed class TestAnimator(SKImage frame) : AnimatorImpl([new SKCodecFrameInfo(), new SKCodecFrameInfo()])
    {
        public string? FilePath { get; private set; }


        /// <summary>
        /// The test selects frames without a playback clock.
        /// </summary>
        protected override void StartTimer() { }


        /// <summary>
        /// No timer is allocated by this animator.
        /// </summary>
        protected override void StopTimer() { }


        /// <summary>
        /// Only the requested second frame has pixels.
        /// </summary>
        public override SKImage? GetRenderedFrameBitmap(uint frameIndex) => frameIndex == 1 ? frame : null;


        /// <summary>
        /// Records the path used for subsequent frame reads.
        /// </summary>
        public override void UpdateFilePath(string filePath) => FilePath = filePath;
    }
}

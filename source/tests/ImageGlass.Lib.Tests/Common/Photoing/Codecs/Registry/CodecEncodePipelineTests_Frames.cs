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
using ImageMagick;
using SkiaSharp;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Codecs.Registry;


public sealed partial class CodecEncodePipelineTests
{
    /// <summary>
    /// A different multi-frame codec must not take over a single-frame save.
    /// </summary>
    [Theory]
    [InlineData(-1, 0)]
    [InlineData(2, 2)]
    public async Task TryEncodeAsync_RedecodesSelectedPageInsteadOfSavingPreview(int selected, uint expected)
    {
        using var metadata = new PhotoMetadata { FrameCount = 3, MagickColorProfile = ColorProfiles.SRGB };
        using var preview = CreateImage();
        var source = new FileSource(metadata, preview);
        source.ReadOptions.FrameIndex = selected;
        var token = TestContext.Current.CancellationToken;
        _registry.Register(new TestCodec("single")
        {
            Encode = (request, ct) =>
            {
                Assert.Equal(expected, source.LastIndex);
                Assert.Equal(token, source.LastToken);
                Assert.Equal(token, ct);
                Assert.Same(source.LastImage, request.Source);
                Assert.NotSame(preview, request.Source);
                Assert.Equal(source.FilePath, request.SourceFilePath);
                Assert.Equal(ColorProfiles.SRGB.ToByteArray(), request.SourceIccProfile);
                File.WriteAllText(request.DestFilePath, "page");
                return Task.FromResult(new CodecEncodeResult(true, false));
            },
        });
        _registry.Register(new TestCodec("multi") { MatchesMultiFrame = (_, _) => true });

        Assert.True(await CodecEncodePipeline.TryEncodeAsync(_registry, source, Destination, null, 100, token));

        Assert.Equal("page", File.ReadAllText(Destination));
        Assert.NotNull(source.LastImage);
        Assert.True(source.LastImage.IsDisposed());
        Assert.False(preview.IsDisposed());
    }


    /// <summary>
    /// Page containers supply owned pixels on demand and apply a transform to the selected pages.
    /// </summary>
    [Theory]
    [InlineData(-1, true, true)]
    [InlineData(0, true, false)]
    [InlineData(1, false, true)]
    public async Task TryEncodeAsync_TransformsRequestedPages(int selected, bool rotateFirst, bool rotateSecond)
    {
        using var metadata = new PhotoMetadata { FrameCount = 2, AnimationLoop = 5, MagickColorProfile = ColorProfiles.SRGB };
        var source = new FileSource(metadata);
        var transform = new PhotoTransform { FrameIndex = selected, Rotation = 90 };
        _registry.Register(new TestCodec("pages")
        {
            MatchesMultiFrame = (_, _) => true,
            EncodeMultiFrame = async (request, ct) =>
            {
                Assert.False(request.IsAnimated);
                Assert.Equal(2, request.FrameCount);
                Assert.Equal(5, request.LoopCount);
                Assert.Equal(75u, request.Quality);
                Assert.Equal(source.FilePath, request.SourceFilePath);
                Assert.Equal(ColorProfiles.SRGB.ToByteArray(), request.SourceIccProfile);
                Assert.True(SaveStaging.IsStagingFile(request.DestFilePath));
                Assert.Null(source.LastImage);

                for (var i = 0; i < request.FrameCount; i++)
                {
                    var rotate = i == 0 ? rotateFirst : rotateSecond;
                    var frame = await request.GetFrameAsync(i, ct);
                    Assert.NotNull(frame);
                    Assert.True(frame.OwnsImage);
                    using var image = frame.Image;
                    Assert.Equal(0, frame.DurationMs);
                    Assert.Equal((uint)i, source.LastIndex);
                    Assert.Equal(ct, source.LastToken);
                    Assert.Equal(rotate ? (2, 3) : (3, 2), (image.Width, image.Height));
                    Assert.NotNull(source.LastImage);
                    Assert.Equal(rotate, source.LastImage.IsDisposed());
                }

                File.WriteAllText(request.DestFilePath, "pages");
                return new CodecEncodeResult(true, false);
            },
        });

        Assert.True(await CodecEncodePipeline.TryEncodeAsync(_registry, source, Destination, transform, 75,
            TestContext.Current.CancellationToken));
        Assert.Equal("pages", File.ReadAllText(Destination));
    }


    /// <summary>
    /// Animations borrow cached frames, own transformed copies and restore playback even after a failure.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task TryEncodeAsync_PreservesAnimationAndPlayback(bool playing, bool fail)
    {
        using var metadata = new PhotoMetadata { FrameCount = 2, AnimationLoop = 9 };
        using var image = CreateImage();
        using var animator = new TestAnimator(image);
        if (playing) animator.Play();
        var source = new FileSource(metadata, animator);
        var transform = new PhotoTransform { FrameIndex = 1, Rotation = 90 };
        var failure = new IOException("session failed");

        _registry.Register(new TestCodec("animation")
        {
            MatchesMultiFrame = (_, _) => true,
            EncodeMultiFrame = async (request, ct) =>
            {
                Assert.False(animator.IsPlaying);
                Assert.True(request.IsAnimated);
                Assert.Equal(2, request.FrameCount);
                Assert.Equal(3, request.LoopCount);

                var first = await request.GetFrameAsync(0, ct);
                Assert.NotNull(first);
                Assert.Same(image, first.Image);
                Assert.False(first.OwnsImage);
                Assert.Equal(40, first.DurationMs);

                var second = await request.GetFrameAsync(1, ct);
                Assert.NotNull(second);
                Assert.True(second.OwnsImage);
                using var rotated = second.Image;
                Assert.Equal((2, 3), (rotated.Width, rotated.Height));
                Assert.Equal(80, second.DurationMs);

                if (fail) throw failure;
                File.WriteAllText(request.DestFilePath, "animation");
                return new CodecEncodeResult(true, false);
            },
        });

        var save = CodecEncodePipeline.TryEncodeAsync(_registry, source, Destination, transform, 90,
            TestContext.Current.CancellationToken);
        if (fail) Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => save));
        else Assert.True(await save);

        Assert.Equal(playing, animator.IsPlaying);
        Assert.Null(source.LastImage);
        Assert.False(image.IsDisposed());
        Assert.Equal(!fail, File.Exists(Destination));
    }


    private sealed class FileSource(PhotoMetadata metadata, IDisposable? bitmap = null) : ICodecEncodeSource
    {
        public string FilePath => "source.test";
        public bool IsClipboard => false;
        public IDisposable? Bitmap => bitmap;
        public PhotoMetadata Metadata => metadata;
        public PhotoReadOptions ReadOptions { get; } = new();
        public int FrameIndexToSave => ReadOptions.FrameIndex;
        public uint? LastIndex { get; private set; }
        public CancellationToken LastToken { get; private set; }
        public SKImage? LastImage { get; private set; }


        /// <summary>
        /// Returns a fresh, caller-owned image for each requested page.
        /// </summary>
        public Task<SKImage?> DecodeStaticFrameAsync(uint frameIndex, CancellationToken token)
        {
            LastIndex = frameIndex;
            LastToken = token;
            LastImage = CreateImage();
            return Task.FromResult<SKImage?>(LastImage);
        }
    }


    private sealed class TestAnimator : AnimatorImpl
    {
        private readonly SKImage _frame;


        /// <summary>
        /// Supplies two frame durations and a loop count independent of the file metadata.
        /// </summary>
        public TestAnimator(SKImage frame)
            : base([new SKCodecFrameInfo { Duration = 40 }, new SKCodecFrameInfo { Duration = 80 }])
        {
            _frame = frame;
            _loopCount = 3;
        }


        /// <summary>
        /// Keeps playback deterministic without a dispatcher timer.
        /// </summary>
        protected override void StartTimer() { }


        /// <summary>
        /// Pausing needs no timer cleanup.
        /// </summary>
        protected override void StopTimer() { }


        /// <summary>
        /// Suppresses dispatch to the viewer.
        /// </summary>
        protected override void OnFrameChanged(AnimatorFrameChangedEventArgs e) { }


        /// <summary>
        /// Returns a borrowed frame just like the animator cache.
        /// </summary>
        public override SKImage? GetRenderedFrameBitmap(uint frameIndex) => frameIndex < Frames.Length ? _frame : null;
    }
}

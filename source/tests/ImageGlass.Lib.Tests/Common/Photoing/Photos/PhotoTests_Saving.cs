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
using ImageGlass.Lib.Tests.Common.Photoing.Codecs.Registry;
using ImageMagick;
using SkiaSharp;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Photos;


public partial class PhotoTests
{
    /// <summary>
    /// Shutdown waits for a pending save unless its timeout expires.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SaveAsAsync_TracksPendingSavesAndHonorsModifiedDate(bool preserve)
    {
        using var files = new SaveFiles();
        using var registry = new CodecRegistry();
        using var photo = new TestPhoto(registry, CreateImage());
        var token = TestContext.Current.CancellationToken;
        var path = files.GetPath("destination.test");
        var timestamp = new DateTime(2020, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        File.WriteAllText(path, "original");
        File.SetLastWriteTimeUtc(path, timestamp);

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var timeout = TimeSpan.FromSeconds(5);
        registry.Register(new TestCodec("delayed")
        {
            Encode = async (request, ct) =>
            {
                started.SetResult();
                await finish.Task.WaitAsync(timeout, ct);
                await File.WriteAllTextAsync(request.DestFilePath, "saved", ct);
                return new CodecEncodeResult(true, false);
            },
        });

        var save = photo.SaveAsAsync(path, new PhotoTransform(), 85, preserve, token);
        Task pending;
        try
        {
            await started.Task.WaitAsync(timeout, token);
            Assert.Equal(1, Photo.PendingSaveCount);
            pending = Photo.WaitForPendingSavesAsync(timeout);
            Assert.False(pending.IsCompleted);
            await Photo.WaitForPendingSavesAsync(TimeSpan.Zero);
            Assert.False(save.IsCompleted);
            Assert.Equal("original", File.ReadAllText(path));
        }
        finally
        {
            finish.TrySetResult();
            await save;
        }

        await pending;
        Assert.Equal(0, Photo.PendingSaveCount);
        Assert.Equal("saved", File.ReadAllText(path));
        if (preserve) Assert.Equal(timestamp, File.GetLastWriteTimeUtc(path));
        else Assert.NotEqual(timestamp, File.GetLastWriteTimeUtc(path));
        Assert.Single(files.Directory.GetFiles());
    }


    /// <summary>
    /// Cancellation is silent, encoder failures propagate, and both preserve the original file.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SaveAsAsync_ProtectsTheDestinationWhenEncodingStops(bool cancel)
    {
        using var files = new SaveFiles();
        using var registry = new CodecRegistry();
        using var photo = new TestPhoto(registry, CreateImage());
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var path = files.GetPath("destination.test");
        File.WriteAllText(path, "original");
        var failure = new IOException("Write failed");
        registry.Register(new TestCodec("interrupted")
        {
            Encode = async (request, ct) =>
            {
                await File.WriteAllTextAsync(request.DestFilePath, "incomplete", ct);
                if (!cancel) throw failure;

                source.Cancel();
                return new CodecEncodeResult(true, false);
            },
        });

        var save = photo.SaveAsAsync(path, new PhotoTransform(), 85, token: source.Token);
        if (cancel) await save;
        else Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => save));

        Assert.Equal(cancel, source.IsCancellationRequested);
        Assert.Equal(0, Photo.PendingSaveCount);
        Assert.Equal("original", File.ReadAllText(path));
        Assert.Single(files.Directory.GetFiles());
    }


    /// <summary>
    /// A declined clipboard save uses the built-in encoder without changing the source pixels.
    /// </summary>
    [Fact]
    public async Task SaveAsAsync_RotatesClipboardOutputAfterEncoderDeclines()
    {
        using var files = new SaveFiles();
        using var registry = new CodecRegistry();
        using var photo = new TestPhoto(registry, CreateImage());
        var source = Assert.IsType<SKImage>(photo.Bitmap);
        var path = files.GetPath("rotated.png");
        var attempts = 0;
        registry.Register(new TestCodec("declined")
        {
            Encode = (_, _) =>
            {
                attempts++;
                return Task.FromResult(new CodecEncodeResult(false, true));
            },
        });

        await photo.SaveAsAsync(path, new PhotoTransform { Rotation = 90 }, 100, token: TestContext.Current.CancellationToken);

        Assert.Equal(1, attempts);
        using var saved = SKBitmap.Decode(path);
        Assert.NotNull(saved);
        Assert.Equal((3, 6), (saved.Width, saved.Height));
        Assert.Equal(SKColors.Red, saved.GetPixel(1, 2));
        Assert.False(source.IsDisposed());
        Assert.Equal((6, 3), (source.Width, source.Height));
        Assert.Single(files.Directory.GetFiles());
    }


    /// <summary>
    /// A multi-page destination keeps all pages while a single image uses the selected page.
    /// </summary>
    [Theory]
    [InlineData("output.tiff", 2)]
    [InlineData("output.png", 1)]
    public async Task SaveAsAsync_SelectsPagesByDestinationFormat(string name, int pages)
    {
        using var files = new SaveFiles();
        using var registry = new CodecRegistry();
        var path = files.GetPath("source.tiff");
        var destination = files.GetPath(name);
        using (var images = new MagickImageCollection())
        {
            images.Add(new MagickImage(MagickColors.Red, 6, 3));
            images.Add(new MagickImage(MagickColors.Blue, 6, 3));
            images.Write(path);
        }

        using var photo = new TestPhoto(registry, path);
        photo.Metadata.FrameCount = 2;
        photo.ReadOptions = new PhotoReadOptions { FrameIndex = 1, SkipDisplayProfile = true };
        await photo.SaveAsAsync(destination, new PhotoTransform(), 100, token: TestContext.Current.CancellationToken);

        using var output = new MagickImageCollection(destination);
        Assert.Equal(pages, output.Count);
        using var last = output[^1].GetPixels();
        Assert.Equal(MagickColors.Blue, last.GetPixel(0, 0).ToColor());
        if (pages == 2)
        {
            using var first = output[0].GetPixels();
            Assert.Equal(MagickColors.Red, first.GetPixel(0, 0).ToColor());
        }

        Assert.Equal(1, photo.ReadOptions.FrameIndex);
        Assert.Equal(2, files.Directory.GetFiles().Length);
    }


    /// <summary>
    /// A single image holds the page on screen, not the page the file opened with.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task SaveAsAsync_SavesTheShownPage(int shownPage)
    {
        using var files = new SaveFiles();
        using var registry = new CodecRegistry();
        MagickColor[] colors = [MagickColors.Red, MagickColors.Blue, MagickColors.Lime];
        var path = files.GetPath("source.tiff");
        var destination = files.GetPath("page.png");
        using (var images = new MagickImageCollection())
        {
            for (var i = 0; i < colors.Length; i++) images.Add(new MagickImage(colors[i], (uint)(6 + i), 3));
            images.Write(path);
        }

        using var photo = new TestPhoto(registry, path);
        photo.Metadata.FrameCount = (uint)colors.Length;
        photo.ReadOptions = new PhotoReadOptions { FrameIndex = 0, SkipDisplayProfile = true };
        Assert.NotNull(await photo.GetFrameAsync((uint)shownPage));

        await photo.SaveAsAsync(destination, new PhotoTransform(), 100, token: TestContext.Current.CancellationToken);

        using var output = new MagickImage(destination);
        using var pixels = output.GetPixels();
        Assert.Equal((uint)(6 + shownPage), output.Width);
        Assert.Equal(colors[shownPage], pixels.GetPixel(0, 0).ToColor());
    }


    /// <summary>
    /// A later frame of a paused animation is saved as shown, including what earlier frames drew.
    /// </summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task SaveAsAsync_SavesTheShownAnimationFrame(bool playing, int savedFrame)
    {
        using var files = new SaveFiles();
        using var registry = new CodecRegistry();
        var path = files.GetPath("source.gif");
        var destination = files.GetPath("frame.png");
        using (var images = new MagickImageCollection())
        {
            images.Add(new MagickImage(MagickColors.Red, 6, 3) { AnimationDelay = 50 });
            images.Add(new MagickImage(MagickColors.Blue, 2, 3) { AnimationDelay = 50, Page = new MagickGeometry(4, 0, 6, 3) });
            images.Write(path);
        }

        using var photo = new TestPhoto(registry, path);
        photo.ReadOptions = new PhotoReadOptions { SkipDisplayProfile = true };
        await photo.LoadAsync(false);
        var animator = Assert.IsAssignableFrom<AnimatorImpl>(photo.Bitmap);
        Assert.NotNull(await photo.GetFrameAsync(1));
        if (playing) animator.Play();

        await photo.SaveAsAsync(destination, new PhotoTransform(), 100, token: TestContext.Current.CancellationToken);

        using var output = new MagickImage(destination);
        using var pixels = output.GetPixels();
        Assert.Equal((6u, 3u), (output.Width, output.Height));
        Assert.Equal(MagickColors.Red, pixels.GetPixel(0, 0).ToColor());
        Assert.Equal(savedFrame == 1 ? MagickColors.Blue : MagickColors.Red, pixels.GetPixel(5, 0).ToColor());
    }


    private sealed class SaveFiles : IDisposable
    {
        public DirectoryInfo Directory { get; } = System.IO.Directory.CreateTempSubdirectory("ig-photo-save-");


        /// <summary>
        /// Keeps staging files and output isolated for each save.
        /// </summary>
        public string GetPath(string name) => Path.Combine(Directory.FullName, name);


        /// <summary>
        /// Removes the test's source and destination files.
        /// </summary>
        public void Dispose() => Directory.Delete(recursive: true);
    }
}

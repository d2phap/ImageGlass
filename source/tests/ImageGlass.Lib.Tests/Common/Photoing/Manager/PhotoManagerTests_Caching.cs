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
using ImageGlass.Common.Photoing;
using ImageGlass.Lib.Tests.Common.Photoing.Codecs.Registry;
using SkiaSharp;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Manager;


public partial class PhotoManagerTests
{
    /// <summary>
    /// Prefetch visits neighbors once, excluding the center even when the range wraps repeatedly.
    /// </summary>
    [Theory]
    [InlineData(0, 1, 1, 0, true, new int[] { })]
    [InlineData(0, 8, 4, 0, true, new[] { 1, 3, 2 })]
    [InlineData(2, 2, 5, 0, true, new[] { 3, 1, 4, 0 })]
    [InlineData(2, 2, 5, 1, true, new[] { 3, 4, 1, 0 })]
    [InlineData(2, 2, 5, -1, true, new[] { 1, 0, 3, 4 })]
    [InlineData(0, 2, 5, 0, false, new[] { 1, 2 })]
    [InlineData(4, 2, 5, 1, false, new[] { 3, 2 })]
    public void GenerateSpiralIndexes_OrdersDistinctNeighbors(int center, int range, int count, int direction, bool loop, int[] expected)
    {
        Assert.Equal(expected, PhotoManager.GenerateSpiralIndexes(center, range, count, direction, loop));
    }


    /// <summary>
    /// Disabling any one cache limit disables ordinary prefetch.
    /// </summary>
    [Theory]
    [InlineData(0, 1, 1, 1, false)]
    [InlineData(1, 0, 1, 1, false)]
    [InlineData(1, 1, 0, 1, false)]
    [InlineData(1, 1, 1, 0, false)]
    [InlineData(1, 1, 1, 1, true)]
    public void IsCachingEnabled_RequiresAllLimits(uint count, uint memory, double size, uint dimension, bool enabled)
    {
        using var manager = new TestManager();
        manager.Settings.CacheMaxFiles = count;
        manager.Settings.CacheMaxMemoryInMb = memory;
        manager.Settings.CacheMaxFileSizeInMb = size;
        manager.Settings.CacheMaxDimension = dimension;

        Assert.Equal(enabled, manager.IsCachingEnabled);
    }


    /// <summary>
    /// Only full deep-color decodes need eight bytes per pixel.
    /// </summary>
    [Theory]
    [InlineData(0, 0, 8, false, 8388608)]
    [InlineData(300, 200, 8, false, 240000)]
    [InlineData(300, 200, 16, false, 480000)]
    [InlineData(300, 200, 16, true, 2400)]
    [InlineData(50000, 50000, 16, false, 20000000000L)]
    public void EstimateMemory_UsesTheActualDecodeTarget(uint width, uint height, int depth, bool preview, long expected)
    {
        using var photo = new Photo();
        photo.Metadata.Width = width;
        photo.Metadata.Height = height;
        photo.Metadata.BitsPerChannel = depth;
        photo.Metadata.PreviewWidth = 30;
        photo.Metadata.PreviewHeight = 20;
        photo.ReadOptions.OnlyLoadRawPreview = preview;

        Assert.Equal(expected, PhotoManager.EstimatePhotoMemoryFromMetadata(photo));
    }


    /// <summary>
    /// A cache pass unloads distant images and keeps the center outside the neighbor count.
    /// </summary>
    [Fact]
    public async Task CacheAround_EnforcesCountAndSupportsInvalidation()
    {
        using var manager = new TestManager();
        manager.Settings.CacheMaxFiles = 2;
        manager.Add(new[] { "a", "b", "c", "d", "e" });
        foreach (var p in manager.Items) p.State = PhotoState.Loaded;
        var center = manager.Select(2)!;

        await manager.RunCacheAroundAsync(2, false, TestContext.Current.CancellationToken);

        Assert.Equal([1, 3], manager.CachedIndexSnapshot.Order());
        Assert.False(manager.IsCached(0));
        Assert.False(manager.IsCached(4));
        Assert.True(manager.IsCached(2));
        manager.InvalidateCacheAt("d");
        Assert.False(manager.IsCached(3));
        Assert.Equal(1, manager.CachedCount);
        manager.InvalidateCacheAt(1);
        Assert.False(manager.IsCached(1));
        manager.ClearCache(center);
        Assert.True(manager.IsCached(2));
        manager.Unload(2);
        Assert.False(manager.IsCached(2));
    }


    /// <summary>
    /// Only the next slideshow image may exceed the budget, including a permitted wrap.
    /// </summary>
    [Theory]
    [InlineData(false, false, 0, -1)]
    [InlineData(true, false, 0, 1)]
    [InlineData(true, false, 1, -1)]
    [InlineData(true, true, 1, 0)]
    public async Task CacheAround_RespectsMemoryAndSlideshowGuarantees(bool slideshow, bool loop, int center, int neighbor)
    {
        using var manager = new TestManager();
        manager.Settings.CacheMaxMemoryInMb = 1;
        manager.Settings.EnableLoopSlideshow = loop;
        manager.Items.Add(new Photo(PhotoTestFiles.Image(512, 512)));
        manager.Items.Add(new Photo(PhotoTestFiles.Image(512, 512)));
        manager.Select(center);

        await manager.RunCacheAroundAsync(center, slideshow, TestContext.Current.CancellationToken);

        if (neighbor < 0) Assert.Empty(manager.CachedIndexSnapshot);
        else Assert.Equal(neighbor, Assert.Single(manager.CachedIndexSnapshot));
        Assert.Equal(neighbor < 0 ? 1d : 2d, manager.CachedMemoryMb);
        Assert.True(manager.IsCached(center));
    }


    /// <summary>
    /// Navigating to a prefetched neighbor must not count the same decoded image twice.
    /// </summary>
    [Fact]
    public async Task CachedMemoryMb_CountsCurrentPhotoOnceBeforeNextPass()
    {
        using var manager = new TestManager();
        manager.Items.Add(new Photo("center"));
        manager.Items.Add(new Photo(PhotoTestFiles.Image(512, 512)));
        manager.Select(0);
        await manager.RunCacheAroundAsync(0, false, TestContext.Current.CancellationToken);
        Assert.Equal(1, Assert.Single(manager.CachedIndexSnapshot));

        manager.Select(1);
        Assert.Equal(1d, manager.CachedMemoryMb);
    }


    /// <summary>
    /// The cache prepares a converted frame only when the memory budget covers both copies.
    /// </summary>
    [Theory]
    [InlineData(2, 0)]
    [InlineData(3, 1048576)]
    public async Task CacheAround_BudgetsDisplayConversion(uint budget, long expectedBytes)
    {
        using var profile = SKColorSpace.CreateSrgbLinear();
        using var manager = new TestManager { Pass = new(false, HdrTransferFunction.None, 0, null, profile) };
        manager.Settings.CacheMaxMemoryInMb = budget;
        manager.Items.Add(new Photo(PhotoTestFiles.Image(512, 512)));
        manager.Items.Add(new Photo(PhotoTestFiles.Image(512, 512)));
        manager.Select(0);

        await manager.RunCacheAroundAsync(0, false, TestContext.Current.CancellationToken);

        Assert.Equal(expectedBytes, manager.Items[1].DisplayFrameBytes);
        Assert.Equal((double)budget, manager.CachedMemoryMb);
    }


    /// <summary>
    /// Window Fit uses leftover memory only after the full-resolution neighbors fit.
    /// </summary>
    [Theory]
    [InlineData(9, 1024, 0)]
    [InlineData(10, 1024, 1)]
    [InlineData(11, 1024, 2)]
    [InlineData(11, 1600, 0)]
    [InlineData(11, 0, 0)]
    public async Task CacheAround_BudgetsWindowFitLevels(uint budget, int workWidth, int levels)
    {
        using var manager = new TestManager();
        manager.Settings.CacheMaxMemoryInMb = budget;
        manager.Items.Add(new Photo(PhotoTestFiles.Image(512, 512)));
        manager.Items.Add(new Photo(PhotoTestFiles.Image(2048, 512)));
        manager.Items.Add(new Photo(PhotoTestFiles.Image(2048, 512)));
        manager.Select(0);

        var area = workWidth == 0 ? default : new PixelSize(workWidth, 1080);
        await manager.RunCacheAroundAsync(0, false, TestContext.Current.CancellationToken, area);

        Assert.Equal(2, manager.CachedIndexSnapshot.Length);
        Assert.Equal(levels * 1024L * 1024, manager.Items.Sum(p => p.DisplayFrameBytes));
        Assert.Equal(9d + levels, manager.CachedMemoryMb);
    }


    /// <summary>
    /// A cancelled or superseded pass leaves existing loaded images alone.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CacheAround_AbortsWithoutEvicting(bool quick)
    {
        using var manager = new TestManager { Browsing = quick };
        manager.Add(new[] { "a", "b", "c" });
        manager.Settings.CacheMaxFiles = 1;
        foreach (var p in manager.Items) p.State = PhotoState.Loaded;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        if (!quick) cancel.Cancel();
        if (quick) manager.RequestCacheAround(0);

        await manager.RunCacheAroundAsync(0, false, cancel.Token);
        manager.CancelCaching();

        Assert.Empty(manager.CachedIndexSnapshot);
        Assert.All(manager.Items, p => Assert.Equal(PhotoState.Loaded, p.State));
    }


    /// <summary>
    /// File size is checked before metadata, and dimensions are checked before decoding pixels.
    /// </summary>
    [Theory]
    [InlineData(100, 100, false, 0, 0)]
    [InlineData(50, 101, false, 1, 0)]
    [InlineData(50, 100, false, 1, 1)]
    [InlineData(100, 101, true, 1, 1)]
    public async Task CacheAround_FiltersBeforeExpensiveReads(int bytes, uint width, bool slideshow, int reads, int decodes)
    {
        using var files = new PhotoTestFiles();
        var path = files.FileName("candidate.raw");
        File.WriteAllBytes(path, new byte[bytes]);
        using var registry = new CodecRegistry();
        using var manager = new TestManager();
        manager.Settings.CacheMaxFileSizeInMb = 50d / 1024 / 1024;
        manager.Settings.CacheMaxDimension = 100;
        manager.Items.Add(new Photo("center"));
        manager.Items.Add(new CachePhoto(path, registry));
        manager.Select(0);
        var metadataCalls = 0;
        var decodeCalls = 0;
        registry.Register(new TestCodec("candidate")
        {
            ReadMetadata = (file, _, _) =>
            {
                metadataCalls++;
                return new PhotoMetadata(file) { FrameCount = 1, Width = width, Height = 10 };
            },
            Decode = (_, _, _, _) =>
            {
                decodeCalls++;
                return new CodecDecodeResult { SingleFrame = PhotoTestFiles.Image(), Size = new(6, 3) };
            },
        });

        await manager.RunCacheAroundAsync(0, slideshow, TestContext.Current.CancellationToken);

        Assert.Equal((reads, decodes), (metadataCalls, decodeCalls));
        Assert.Equal(decodes, manager.CachedCount);
        Assert.Equal(decodes == 1, manager.IsCached(1));
    }


    private sealed class CachePhoto(string path, CodecRegistry registry) : Photo(path)
    {
        internal override CodecRegistry Codecs => registry;
        internal override (bool EnableVectorRenderer, bool IsDestColorProfileSupported) DecodeSettings => (false, false);
    }
}

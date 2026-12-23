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
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing;


public class ThumbnailDiskCacheTests
{
    /// <summary>
    /// The cache key includes the full path and requested size, and ignores stale thumbnails.
    /// </summary>
    [Fact]
    public async Task TryGetAsync_MatchesPathSizeAndFreshness()
    {
        using var files = new PhotoTestFiles();
        var store = new Store(files.FileName("cache"));
        using var image = PhotoTestFiles.Image();
        var token = TestContext.Current.CancellationToken;
        const string path = "folder/photo 雪.jpg";

        await store.PutAsync(path, 120, image, token);
        var entry = Assert.Single(files.Root.GetFiles("*.webp", SearchOption.AllDirectories));
        var modified = entry.LastWriteTimeUtc;
        using var hit = await store.TryGetAsync(path, 120, modified, token);

        Assert.NotNull(hit);
        Assert.Equal((6, 3), (hit.Width, hit.Height));
        Assert.False(image.IsDisposed());
        Assert.Null(await store.TryGetAsync(path, 121, modified, token));
        Assert.Null(await store.TryGetAsync("other/photo 雪.jpg", 120, modified, token));
        Assert.Null(await store.TryGetAsync(path, 120, modified.AddSeconds(1), token));
        Assert.Null(await store.TryGetAsync(path, 120, default, token));
        File.WriteAllBytes(entry.FullName, [1, 2, 3]);
        Assert.Null(await store.TryGetAsync(path, 120, modified.AddDays(-1), token));
    }


    /// <summary>
    /// Invalidating one source removes all its sizes and keeps other cached thumbnails.
    /// </summary>
    [Fact]
    public async Task Invalidate_RemovesOnlyMatchingSizes()
    {
        using var files = new PhotoTestFiles();
        var dir = files.FileName("cache");
        var store = new Store(dir);
        var token = TestContext.Current.CancellationToken;
        using var image = PhotoTestFiles.Image();
        await store.PutAsync("first", 100, image, token);
        await store.PutAsync("first", 200, image, token);
        await store.PutAsync("second", 100, image, token);

        store.Invalidate("first");
        store.Invalidate("first");

        Assert.Single(Directory.GetFiles(dir));
        using var hit = await store.TryGetAsync("second", 100, DateTime.UtcNow.AddDays(-1), token);
        Assert.NotNull(hit);
        Assert.Null(store.Clear());
        Assert.Null(store.Clear());
        Assert.False(Directory.Exists(dir));
    }


    /// <summary>
    /// Eviction drops the least recently used thumbnail and never touches unrelated files.
    /// </summary>
    [Fact]
    public async Task PutAsync_EvictsTheOldestAccessedWebp()
    {
        using var files = new PhotoTestFiles();
        var store = new Store(files.Root.FullName, 256);
        var old = files.FileName("old.webp");
        var keep = files.FileName("other.txt");
        File.WriteAllBytes(old, new byte[256]);
        File.SetLastAccessTimeUtc(old, DateTime.UtcNow.AddDays(-5));
        File.WriteAllBytes(keep, new byte[512]);
        using var image = PhotoTestFiles.Image();

        await store.PutAsync("fresh", 100, image, TestContext.Current.CancellationToken);

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(keep));
        Assert.Single(files.Root.GetFiles("*.webp"));
    }


    /// <summary>
    /// Disabled caching schedules a single cleanup across reads and writes.
    /// </summary>
    [Fact]
    public async Task DisabledCache_CleansUpOnce()
    {
        using var files = new PhotoTestFiles();
        var dir = files.FileName("disabled");
        Directory.CreateDirectory(dir);
        var store = new Store(dir, 0);
        using var image = PhotoTestFiles.Image();
        var token = TestContext.Current.CancellationToken;

        Assert.Null(await store.TryGetAsync("photo", 64, DateTime.UtcNow, token));
        await store.PutAsync("photo", 64, image, token);
        store.Invalidate("photo");

        Assert.Equal(1, store.Jobs);
        Assert.False(Directory.Exists(dir));
    }


    /// <summary>
    /// Invalid inputs and pre-cancelled operations must not create files.
    /// </summary>
    [Fact]
    public async Task PutAsync_IgnoresInvalidInputsAndHonorsCancellation()
    {
        using var files = new PhotoTestFiles();
        var store = new Store(files.Root.FullName);
        using var image = PhotoTestFiles.Image();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.PutAsync("file", 32, image, cancel.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.TryGetAsync("file", 32, DateTime.UtcNow, cancel.Token));
        await store.PutAsync("", 32, image, cancel.Token);
        image.Dispose();
        await store.PutAsync("file", 32, image, cancel.Token);
        Assert.Empty(files.Root.GetFiles());
    }


    private sealed class Store(string path, long limit = 1024 * 1024) : ThumbnailCacheStore(() => path, () => limit)
    {
        public int Jobs { get; private set; }


        /// <summary>
        /// Makes cleanup observable before the temporary directory goes away.
        /// </summary>
        internal override void ScheduleMaintenance(Action action)
        {
            Jobs++;
            action();
        }
    }
}

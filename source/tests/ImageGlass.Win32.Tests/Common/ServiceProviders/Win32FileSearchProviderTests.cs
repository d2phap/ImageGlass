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
using D2Phap;
using ImageGlass.Common.ServiceProviders.FileSearchService;
using ImageGlass.Common.Types;
using ImageGlass.Win32.Common.ServiceProviders;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Win32.Tests.Common.ServiceProviders;


public sealed partial class Win32FileSearchProviderTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ig-win-search-");


    /// <summary>
    /// With Explorer order disabled, ordinary folders use the Windows name comparer without a shell lookup.
    /// </summary>
    [Theory]
    [InlineData(ImageOrderType.Asc)]
    [InlineData(ImageOrderType.Desc)]
    public async Task SearchAsync_UsesLogicalOrderWithoutConsultingExplorer(ImageOrderType direction)
    {
        var first = CreateFile("page2.JPG");
        var second = CreateFile("page10.jpg");
        CreateFile("page3.txt");
        CreateFile("nested/page4.jpg");
        var options = new FileSearchOptions { AllowedExtensions = [".jpg"], OrderType = direction };
        using var provider = new SearchProvider();
        var batches = new List<FileSearchingEventArgs>();

        await provider.SearchAsync([_root.FullName], options, batches.Add);

        Assert.Same(options, provider.Options);
        Assert.Empty(provider.Lookups);
        Assert.Empty(batches);
        provider.Drain();
        string[] expected = direction == ImageOrderType.Asc ? [first, second] : [second, first];
        Assert.Equal(expected, Assert.Single(batches).Results.Select(x => x.FilePath));
        Assert.Equal(expected, provider.SortFiles([second, first], options));
    }


    /// <summary>
    /// A foreground view decides membership, even when ImageGlass supplies the sort order.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ForegroundView_TakesPrecedenceOverRequestedFolders(bool explorerOrder)
    {
        var small = CreateFile("album/small.png", 2);
        var large = CreateFile("album/large.png", 12);
        CreateFile("album/omitted.png");
        CreateFile("other.png");
        var view = new ShellView(Path.GetDirectoryName(small)!, [large, small]);
        var options = new FileSearchOptions
        {
            ForegroundShell = view,
            UseExplorerSortOrder = explorerOrder,
            OrderBy = ImageOrderBy.FileSize,
        };
        using var provider = new SearchProvider();
        var batches = new List<FileSearchingEventArgs>();

        await provider.SearchAsync([_root.FullName], options, batches.Add);
        Assert.Empty(provider.Lookups);
        Assert.Empty(view.Reads);
        provider.RunNext();
        Assert.Equal(["items", "path"], view.Reads);
        Assert.Empty(batches);
        provider.Drain();

        string[] expected = explorerOrder ? [large, small] : [small, large];
        Assert.Equal(expected, Assert.Single(batches).Results.Select(entry => entry.FilePath));
    }


    /// <summary>
    /// Search views can span multiple directories, and virtual roots cannot be traversed recursively.
    /// </summary>
    [Theory]
    [InlineData("search-ms:query=*.jpg", false)]
    [InlineData("search-ms:query=*.jpg", true)]
    [InlineData("shell:PicturesLibrary", true)]
    [InlineData("", false)]
    public async Task VirtualView_UsesOnlyTheListedPaths(string root, bool explorerOrder)
    {
        var first = CreateFile("album10/page2.jpg", 5);
        var second = CreateFile("album2/page10.jpg", 10);
        CreateFile("album2/extra.jpg");
        var view = new ShellView(root, [second, first]);
        var options = new FileSearchOptions
        {
            ForegroundShell = view,
            UseExplorerSortOrder = explorerOrder,
            GroupByDir = false,
            SearchSubDirectories = true,
        };
        using var provider = new SearchProvider();

        var results = await SearchSingleBatchAsync(provider, options);

        string[] expected = explorerOrder ? [second, first] : [first, second];
        Assert.Equal(expected, results.Select(entry => entry.FilePath));
        Assert.Equal(15, results.Sum(entry => entry.FileSizeInBytes));
    }


    /// <summary>
    /// A real folder supplies canonical paths and metadata while the shell controls which entries survive.
    /// </summary>
    [Fact]
    public async Task ForegroundView_MatchesDirectoryEntriesWithoutCaseSensitivity()
    {
        var file = CreateFile("Mixed Case.png", 19);
        CreateFile("unlisted.png");
        var view = new ShellView(_root.FullName, [file.ToUpperInvariant()]);
        using var provider = new SearchProvider();

        var results = await SearchSingleBatchAsync(provider, new() { ForegroundShell = view });

        Assert.Equal(FileSearchEntry.FromPath(file), Assert.Single(results));
    }


    /// <summary>
    /// An empty view is authoritative. An unreadable view falls back to its folder.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ForegroundView_DistinguishesEmptyAndUnreadableViews(bool readable)
    {
        var file = CreateFile("album/inside.png");
        CreateFile("outside.png");
        var view = new ShellView(Path.GetDirectoryName(file)!, readable ? [] : null);
        using var provider = new SearchProvider();

        var results = await SearchSingleBatchAsync(provider, new() { ForegroundShell = view });

        if (readable) Assert.Empty(results);
        else Assert.Equal(file, Assert.Single(results).FilePath);
    }


    /// <summary>
    /// Unreadable views without a folder must not accidentally list an unrelated directory.
    /// </summary>
    [Fact]
    public async Task ForegroundView_WithoutItemsOrPathPublishesNothing()
    {
        CreateFile("unrelated.jpg");
        using var provider = new SearchProvider();
        var batches = new List<FileSearchingEventArgs>();
        await provider.SearchAsync([_root.FullName], new() { ForegroundShell = new ShellView("", null) }, batches.Add);
        provider.Drain();
        Assert.Empty(batches);
    }


    /// <summary>
    /// The same filters apply to cached folder metadata and files supplied by a virtual view.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ShellItems_SkipUnsupportedMissingAndSystemEntries(bool realFolder, bool includeHidden)
    {
        var normal = CreateFile("normal.JpG");
        var hidden = CreateFile("hidden.jpg");
        var system = CreateFile("system.jpg");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        File.SetAttributes(system, FileAttributes.System);
        var unsupported = CreateFile("ignore.txt");
        var directory = _root.CreateSubdirectory("folder.jpg").FullName;
        var missing = Path.Combine(_root.FullName, "missing.jpg");
        var root = realFolder ? _root.FullName : "search-ms:query=images";
        var view = new ShellView(root,
            [EggShell.SPECIAL_DIR_PREFIX + "123}", directory, missing, hidden, system, unsupported, normal]);
        using var provider = new SearchProvider();

        var results = await SearchSingleBatchAsync(provider, new()
        {
            ForegroundShell = view,
            UseExplorerSortOrder = true,
            IncludeHidden = includeHidden,
            AllowedExtensions = [".jpg"],
        });

        string[] expected = includeHidden ? [hidden, normal] : [normal];
        Assert.Equal(expected, results.Select(entry => entry.FilePath));
    }


    /// <summary>
    /// Recursive search starts below the listed root and never appends omitted files from the same folder.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ShellItems_RecursesOnlyIntoEligibleSubdirectories(bool recurse, bool includeHidden)
    {
        var listed = CreateFile("listed.jpg");
        CreateFile("omitted.jpg");
        var deep = CreateFile("nested/inside/deep.jpg");
        var hidden = CreateFile("hidden/private.jpg");
        CreateFile("system/system.jpg");
        File.SetAttributes(Path.Combine(_root.FullName, "hidden"), FileAttributes.Hidden);
        File.SetAttributes(Path.Combine(_root.FullName, "system"), FileAttributes.System);
        var options = new FileSearchOptions
        {
            ForegroundShell = new ShellView(_root.FullName, [listed]),
            IncludeHidden = includeHidden,
            SearchSubDirectories = recurse,
        };
        using var provider = new SearchProvider();
        var batches = new List<FileSearchingEventArgs>();

        await provider.SearchAsync([], options, batches.Add);
        provider.Drain();

        Assert.Equal(listed, Assert.Single(batches[0].Results).FilePath);
        var children = batches.Skip(1).SelectMany(batch => batch.Results).Select(entry => entry.FilePath);
        var expected = new List<string>();
        if (recurse) expected.Add(deep);
        if (recurse && includeHidden) expected.Add(hidden);
        Assert.Equal(expected.Order(StringComparer.Ordinal), children.Order(StringComparer.Ordinal));
    }


    /// <summary>
    /// Each requested folder independently uses its open view or a regular filesystem search.
    /// </summary>
    [Fact]
    public async Task OpeningViews_RespectViewOrderAndFallBackPerFolder()
    {
        var a = CreateFile("first/page2.jpg");
        var b = CreateFile("first/page10.jpg");
        CreateFile("first/omitted.jpg");
        var c = CreateFile("second/page2.jpg");
        var d = CreateFile("second/page10.jpg");
        var first = Path.GetDirectoryName(a)!;
        var second = Path.GetDirectoryName(c)!;
        var view = new ShellView("unrelated", [b, a]);
        using var provider = new SearchProvider
        {
            Resolve = path => Task.FromResult<ShellAppView?>(path == first ? view : null),
        };
        var batches = new List<FileSearchingEventArgs>();

        await provider.SearchAsync([first, second], new() { UseExplorerSortOrder = true }, batches.Add);
        Assert.Equal([first, second], provider.Lookups);
        Assert.Empty(view.Reads);
        Assert.Empty(batches);
        provider.Drain();

        Assert.Equal(["items"], view.Reads);
        Assert.Equal(2, batches.Count);
        var paths = batches.SelectMany(batch => batch.Results).Select(entry => entry.FilePath).ToArray();
        Assert.Equal([b, a], paths.Where(path => Path.GetDirectoryName(path) == first));
        Assert.Equal([c, d], paths.Where(path => Path.GetDirectoryName(path) == second));
    }


    /// <summary>
    /// An unreadable opening view falls back to the requested folder even if its tab has navigated away.
    /// </summary>
    [Fact]
    public async Task OpeningView_FallsBackToRequestedDirectory()
    {
        var expected = CreateFile("root.jpg");
        var unrelated = CreateFile("other/a.jpg");
        var view = new ShellView(Path.GetDirectoryName(unrelated)!, null);
        using var provider = new SearchProvider { Resolve = _ => Task.FromResult<ShellAppView?>(view) };

        var results = await SearchSingleBatchAsync(provider, new() { UseExplorerSortOrder = true });

        Assert.Equal(["items"], view.Reads);
        Assert.Equal(expected, Assert.Single(results).FilePath);
    }


    /// <summary>
    /// Collects a single result batch after all posted reads and notifications have run.
    /// </summary>
    private async Task<IReadOnlyList<FileSearchEntry>> SearchSingleBatchAsync(SearchProvider provider, FileSearchOptions options)
    {
        var batches = new List<FileSearchingEventArgs>();
        await provider.SearchAsync([_root.FullName], options, batches.Add);
        provider.Drain();
        return Assert.Single(batches).Results;
    }


    /// <summary>
    /// Creates a local file for directory enumeration or a shell entry.
    /// </summary>
    private string CreateFile(string name, int size = 1)
    {
        var path = Path.GetFullPath(name, _root.FullName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[size]);
        return path;
    }


    /// <summary>
    /// Removes the isolated directory tree after each test.
    /// </summary>
    public void Dispose() => _root.Delete(recursive: true);


    private sealed class SearchProvider : Win32FileSearchProvider
    {
        private readonly ConcurrentQueue<Action> _pending = new();

        public bool HasPendingWork => !_pending.IsEmpty;
        public List<string> Lookups { get; } = [];
        public Func<string, Task<ShellAppView?>>? Resolve { get; init; }


        /// <summary>
        /// Keeps shell reads and delivery queued until the test allows them.
        /// </summary>
        internal override void PostToUiThread(Action action) => _pending.Enqueue(action);


        /// <summary>
        /// Supplies folder views without accessing the user's file manager.
        /// </summary>
        internal override Task<ShellAppView?> FindOpeningViewOnUiThreadAsync(string dirPath)
        {
            Lookups.Add(dirPath);
            return Resolve?.Invoke(dirPath) ?? Task.FromResult<ShellAppView?>(null);
        }


        /// <summary>
        /// Runs one posted operation so cancellation can intervene before the next.
        /// </summary>
        public void RunNext()
        {
            Assert.True(_pending.TryDequeue(out var next));
            next();
        }


        /// <summary>
        /// Runs queued operations and any follow-up work they post.
        /// </summary>
        public void Drain()
        {
            while (_pending.TryDequeue(out var next)) next();
        }
    }


    private sealed class ShellView(string path, IReadOnlyList<string>? items) : ShellAppView
    {
        public List<string> Reads { get; } = [];
        public Action? ReadingItems { get; init; }
        public Exception? ItemsError { get; init; }
        public Exception? PathError { get; init; }


        /// <summary>
        /// Records whether the provider needed the tab path after reading the items.
        /// </summary>
        public override string GetTabViewPath()
        {
            Reads.Add("path");
            if (PathError is not null) throw PathError;
            return path;
        }


        /// <summary>
        /// An unreadable shell view returns null or throws when its connection is lost.
        /// </summary>
        public override IReadOnlyList<string>? GetTabViewItems()
        {
            Reads.Add("items");
            ReadingItems?.Invoke();
            if (ItemsError is not null) throw ItemsError;
            return items;
        }
    }
}

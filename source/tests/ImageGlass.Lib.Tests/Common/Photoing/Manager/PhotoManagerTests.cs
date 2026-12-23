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
using ImageGlass.Common;
using ImageGlass.Common.Photoing;
using ImageGlass.Common.ServiceProviders;
using ImageGlass.Common.ServiceProviders.FileSearchService;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Manager;


public partial class PhotoManagerTests
{
    /// <summary>
    /// A directory-only search has no initial file to inherit the old photo.
    /// </summary>
    [Fact]
    public void StartLoadingFiles_ReleasesCurrentWhenOnlyDirectoryIsRequested()
    {
        using var files = new PhotoTestFiles();
        using var manager = new TestManager();
        manager.Add(files.Png());
        using var previous = manager.Select(0)!;
        var initial = manager.StartLoadingFiles([files.Root.FullName], null, new(), _ => { }, reloadInitPhoto: false);
        Assert.Null(initial);
        Assert.True(previous.IsDisposed);
        Assert.Equal(files.Root.FullName, Assert.Single(manager.Search.Directories));
    }


    /// <summary>
    /// Adding enumerated entries preserves the original filesystem metadata and case-insensitive lookup.
    /// </summary>
    [Fact]
    public void Add_MixesPathsAndEnumeratedEntries()
    {
        using var manager = new PhotoManager(["one.png", "four.jpg"]);
        var now = DateTime.UtcNow;
        manager.Add("two.png", 1);
        manager.Add([new FileSearchEntry("THREE.JPG", 4321, now, now, now, FileAttributes.Normal)], 2);
        manager.Add(new[] { "five.png", "six.jpg" });

        Assert.Equal(6u, manager.Count);
        Assert.Equal(4321, manager.Get("three.jpg")!.Metadata.FileSizeInBytes);
        Assert.Equal("four.jpg", manager.GetFilePath(3));
        for (var i = 0; i < manager.Count; i++)
        {
            Assert.Equal(i, manager.IndexOf(manager.GetFilePath(i)));
            Assert.Same(manager.Get(i), manager.Get(manager.GetFilePath(i)));
        }
        Assert.Null(manager.Get(-1));
        Assert.Null(manager.Get(6));
        Assert.Empty(manager.GetFilePath(6));
        Assert.Equal(-1, manager.IndexOf(null));
        Assert.Equal(-1, manager.IndexOf(" "));
    }


    /// <summary>
    /// A case-only rename retains the key, and a full rename releases the old one.
    /// </summary>
    [Fact]
    public void SetFilePath_PreservesCurrentPhotoAndUpdatesLookup()
    {
        using var manager = new PhotoManager(["one.png", "two.jpg"]);
        var selected = manager.Select("TWO.JPG")!;
        selected.Error = new IOException();
        Assert.True(manager.IsCurrentError);
        Assert.Same(selected.Metadata, manager.CurrentMetadata);
        var changes = new List<string?>();
        manager.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        manager.SetFilePath(1, "Two.JPG");
        Assert.Same(selected, manager.Get("two.jpg"));
        Assert.Equal("Two.JPG", manager.CurrentFilePath);
        manager.SetFilePath(1, "moved.jpg");
        manager.SetFilePath(99, "unknown.jpg");
        Assert.Null(manager.Get("two.jpg"));
        Assert.Same(selected, manager.Get("moved.jpg"));
        Assert.Equal(2, changes.Count(name => name == nameof(manager.CurrentFilePath)));
        Assert.True(manager.IsSelected(1));
        Assert.Same(manager.Get(0), manager.Select(0));
        Assert.False(selected.IsCurrent);
        Assert.False(manager.IsCurrentError);
    }


    /// <summary>
    /// Failed selection leaves all representations of the active photo consistent.
    /// </summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void Select_InvalidIndexKeepsCurrentPhoto(int index)
    {
        using var manager = new PhotoManager(["a", "b"]);
        var current = manager.Select(0);

        Assert.Null(manager.Select(index));
        Assert.Null(manager.Select("missing"));
        Assert.Same(current, manager.Current);
        Assert.True(manager.IsSelected("a"));
        Assert.False(manager.IsSelected(index));
    }


    /// <summary>
    /// List edits ahead of the selection must not move the viewer to a different file.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EditBeforeSelection_KeepsSelectedPhoto(bool insert)
    {
        using var manager = new PhotoManager(["a", "b", "c"]);
        var selected = manager.Select(1);
        if (insert) manager.Add("new", 0);
        else manager.Remove(0);

        Assert.Same(selected, manager.Current);
        Assert.Equal(manager.IndexOf("b"), manager.CurrentIndex);
        Assert.True(manager.IsSelected(manager.CurrentIndex));
    }


    /// <summary>
    /// Navigation clamps at either end or wraps multiple times when looping.
    /// </summary>
    [Theory]
    [InlineData(0, -1, false, 0)]
    [InlineData(0, -1, true, 2)]
    [InlineData(2, 1, false, 2)]
    [InlineData(2, 1, true, 0)]
    [InlineData(1, 0, true, 1)]
    [InlineData(1, -8, true, 2)]
    [InlineData(1, 8, false, 2)]
    public void GetByStep_NavigatesFromCurrent(int start, int step, bool loop, int expected)
    {
        using var manager = new PhotoManager(["a", "b", "c"]);
        manager.Select(start);

        var moved = manager.GetByStep(step, loop, out var photo);

        Assert.Equal(expected != start, moved);
        Assert.Same(moved ? manager.Get(expected) : null, photo);
        Assert.Equal(expected, manager.CurrentIndex);
    }


    /// <summary>
    /// No file can be selected when the collection is empty.
    /// </summary>
    [Fact]
    public void GetByStep_EmptyListReportsNoMovement()
    {
        using var manager = new PhotoManager();
        Assert.False(manager.GetByStep(1, true, out var photo));
        Assert.Null(photo);
        Assert.Null(manager.SelectReplacementOfCurrent(false));
        Assert.Equal(-1, manager.CurrentIndex);
    }


    /// <summary>
    /// Removing the current file leaves its successor in place unless the last file was removed.
    /// </summary>
    [Theory]
    [InlineData(0, true, "b")]
    [InlineData(1, false, "c")]
    [InlineData(2, false, "b")]
    [InlineData(2, true, "a")]
    public void SelectReplacementOfCurrent_UsesTheVacatedSlot(int index, bool loop, string next)
    {
        using var manager = new PhotoManager(["a", "b", "c"]);
        var removed = manager.Select(index)!;
        manager.Remove(removed.FilePath);
        manager.Remove("missing");

        Assert.True(removed.IsDisposed);
        Assert.Equal(next, manager.SelectReplacementOfCurrent(loop)!.FilePath);
        Assert.True(manager.IsSelected(next));
        Assert.Equal(2u, manager.Count);
    }


    /// <summary>
    /// A reload transfers ownership of the preserved photo and releases the rest.
    /// </summary>
    [Fact]
    public void Clear_ExcludesTheRequestedPhotoAndResetsLookup()
    {
        using var manager = new PhotoManager(["a", "b"]);
        using var keep = manager.Select("a")!;
        var other = manager.Get(1)!;
        var initial = manager.InitPhoto = new Photo("initial");
        manager.DistinctDirs.Add("album");

        manager.Clear(keep);

        Assert.False(keep.IsDisposed);
        Assert.True(initial.IsDisposed);
        Assert.True(other.IsDisposed);
        Assert.Empty(manager.DistinctDirs);
        Assert.Empty(manager.Items);
        Assert.Null(manager.Current);
        Assert.Null(manager.InitPhoto);
        Assert.Equal(-1, manager.IndexOf("a"));
    }


    /// <summary>
    /// A search cancels its predecessor, deduplicates roots, and reuses only the requested current image.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void StartLoadingFiles_ResolvesPathsAndTransfersTheInitialPhoto(bool reload, bool change)
    {
        using var files = new PhotoTestFiles();
        var first = files.Png();
        var second = files.Png("next.png");
        using var manager = new TestManager();
        manager.Add(first);
        var old = manager.Select(0)!;
        var options = new FileSearchOptions();
        FileSearchingEventArgs? received = null;
        var initial = manager.StartLoadingFiles([first, second, files.Root.FullName], change ? second : null,
            options, e => received = e, reload);

        Assert.NotNull(initial);
        Assert.Same(manager.InitPhoto, initial);
        Assert.Equal(change ? second : first, initial.FilePath);
        Assert.Equal(!reload && !change, ReferenceEquals(old, initial));
        Assert.Equal(reload || change, old.IsDisposed);
        Assert.Empty(manager.Items);
        Assert.Equal(files.Root.FullName, Assert.Single(manager.DistinctDirs));
        Assert.Equal(manager.DistinctDirs, manager.Search.Directories);
        Assert.Equal(["cancel", "search"], manager.Search.Calls);
        Assert.Same(options, manager.Search.Options);
        Assert.NotNull(received);
    }


    private sealed class TestManager : PhotoManager
    {
        public SearchStub Search { get; } = new();
        public List<string> Invalidated { get; } = [];
        public HashSet<Action> Pending { get; } = [];
        public bool Browsing { get; set; }
        public DisplayColorPass Pass { get; set; } = new(false, HdrTransferFunction.None, 0, null, null);
        internal override Config Settings { get; } = new();
        internal override bool IsQuickBrowsing => Browsing;
        internal override IFileSearchProvider SearchProvider => Search;
        internal override object? ForegroundShell => null;
        internal override HashSet<string> SupportedExtensions { get; } = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg" };


        /// <summary>
        /// Supplies the display profile without starting the application.
        /// </summary>
        internal override DisplayColorPass GetDisplayPass(PhotoMetadata metadata) => Pass;


        /// <summary>
        /// Keeps the real gallery cache outside the scope of watcher tests.
        /// </summary>
        internal override void InvalidateThumbnail(string path) => Invalidated.Add(path);


        /// <summary>
        /// Batches notifications without a wall-clock delay.
        /// </summary>
        internal override void ScheduleBatch(Action action) => Pending.Add(action);


        /// <summary>
        /// Drains each pending watcher batch exactly once.
        /// </summary>
        public void Flush()
        {
            foreach (var action in Pending) action();
            Pending.Clear();
            ProcessPendingDeletes();
        }
    }


    private sealed class SearchStub : IFileSearchProvider
    {
        public FileSearchOptions Options { get; private set; } = new();
        public string[] Directories { get; private set; } = [];
        public List<string> Calls { get; } = [];


        /// <summary>
        /// Captures the resolved roots and forwards an empty progress batch.
        /// </summary>
        public Task SearchAsync(IEnumerable<string> dirs, FileSearchOptions options, Action<FileSearchingEventArgs> progressFn)
        {
            Calls.Add("search");
            Directories = dirs.ToArray();
            Options = options;
            progressFn(new FileSearchingEventArgs([]));
            return Task.CompletedTask;
        }


        /// <summary>
        /// Records whether an existing search was cancelled before starting another.
        /// </summary>
        public void CancelSearching() => Calls.Add("cancel");


        /// <summary>
        /// Gives inserts a deterministic position independent of the platform shell.
        /// </summary>
        public IOrderedEnumerable<string> SortFiles(IEnumerable<string> fileList, FileSearchOptions options)
        {
            Options = options;
            return fileList.OrderBy(path => path, StringComparer.OrdinalIgnoreCase);
        }


        /// <summary>
        /// The in-memory search owns no native resources.
        /// </summary>
        public void Dispose() { }
    }
}

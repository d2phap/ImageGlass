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
using D2Phap.FileWatcherEx;
using ImageGlass.Common.Photoing;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Manager;


public partial class PhotoManagerTests
{
    /// <summary>
    /// Creation and write bursts insert one item in sorted order without changing the active file.
    /// </summary>
    [Fact]
    public void Watcher_CoalescesAddsAndPreservesTheCurrentPath()
    {
        using var files = new PhotoTestFiles();
        var first = files.Png("a.png");
        var current = files.Png("b.jpg");
        var last = files.Png("c.PNG");
        using var manager = new TestManager();
        manager.Add(current);
        var selected = manager.Select(0);
        var events = new List<FileWatcherChangedEventArgs>();
        manager.FileWatcherChanged += (_, e) => events.Add(e);

        manager.FileWatcher_OnCreated(null, new() { FullPath = first });
        manager.FileWatcher_OnCreated(null, new() { FullPath = current });
        manager.FileWatcher_OnChanged(null, new() { FullPath = first });
        manager.FileWatcher_OnRenamed(null, new() { OldFullPath = "download.tmp", FullPath = last });
        manager.Flush();

        Assert.Equal([first, current, last], manager.Items.Select(p => p.FilePath));
        Assert.Same(selected, manager.Current);
        Assert.Equal(1, manager.CurrentIndex);
        var change = Assert.Single(events);
        Assert.Equal(ChangeType.CREATED, change.ChangeType);
        Assert.Equal(current, change.AffectedCurrentFilePath);
        Assert.Equivalent(new[] { first, last }, change.FilePaths, strict: true);
    }


    /// <summary>
    /// Temporary save paths and unsupported formats stay out of the gallery.
    /// </summary>
    [Fact]
    public void Watcher_IgnoresUnlistedAndStagingFiles()
    {
        using var files = new PhotoTestFiles();
        using var manager = new TestManager();
        manager.FileWatcherChanged += (_, _) => Assert.Fail("Unexpected file event.");
        foreach (var path in new[] { "", files.Png("file"), files.Png("file.txt"), SaveStaging.BuildTempPath(files.FileName("test.png")) })
        {
            manager.FileWatcher_OnCreated(null, new() { FullPath = path });
            manager.FileWatcher_OnChanged(null, new() { FullPath = path });
            manager.FileWatcher_OnDeleted(null, new() { FullPath = path });
        }

        manager.Flush();
        Assert.Empty(manager.Items);
        Assert.Empty(manager.Invalidated);
    }


    /// <summary>
    /// Promoting a staged save refreshes the existing entry and invalidates its thumbnail once.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Watcher_ReportsChangesToTheAffectedPhoto(bool current)
    {
        using var files = new PhotoTestFiles();
        var path = files.Png();
        using var manager = new TestManager();
        manager.Add(path);
        if (current) manager.Select(0);
        var events = new List<FileWatcherChangedEventArgs>();
        manager.FileWatcherChanged += (_, e) => events.Add(e);

        manager.FileWatcher_OnRenamed(null, new() { FullPath = path, OldFullPath = SaveStaging.BuildTempPath(path) });
        manager.FileWatcher_OnChanged(null, new() { FullPath = path });
        manager.Flush();

        Assert.Equal(path, Assert.Single(manager.Invalidated));
        var change = Assert.Single(events);
        Assert.Equal(ChangeType.CHANGED, change.ChangeType);
        Assert.Equal(current ? path : "", change.AffectedCurrentFilePath);
        Assert.Equal(path, Assert.Single(change.FilePaths));
        Assert.Null(change.OldFilePaths);
    }


    /// <summary>
    /// A supported rename retains the photo, while a change to an unsupported extension removes it.
    /// </summary>
    [Fact]
    public void Watcher_RenamesInPlaceThenRemovesUnsupportedFiles()
    {
        using var files = new PhotoTestFiles();
        var old = files.FileName("old.jpg");
        var next = files.Png();
        using var manager = new TestManager();
        manager.Add(old);
        var selected = manager.Select(0)!;
        var events = new List<FileWatcherChangedEventArgs>();
        manager.FileWatcherChanged += (_, e) => events.Add(e);

        manager.FileWatcher_OnRenamed(null, new() { OldFullPath = old, FullPath = next });

        Assert.Same(selected, manager.Get(next));
        Assert.Null(manager.Get(old));
        var rename = Assert.Single(events);
        Assert.Equal(ChangeType.RENAMED, rename.ChangeType);
        Assert.Equal(old, Assert.Single(rename.OldFilePaths!));
        Assert.Equal(next, Assert.Single(rename.FilePaths));

        manager.FileWatcher_OnRenamed(null, new() { OldFullPath = next, FullPath = "gone.txt" });
        manager.Flush();
        Assert.Empty(manager.Items);
        Assert.True(selected.IsDisposed);
        Assert.Equal(ChangeType.DELETED, events[^1].ChangeType);
    }


    /// <summary>
    /// Deleting several entries in one burst keeps the surviving selection or the successor's slot.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Watcher_BatchesDeletesAroundCurrent(bool removeCurrent)
    {
        using var manager = new TestManager();
        manager.Add(new[] { "a.jpg", "b.jpg", "c.jpg", "d.jpg" });
        manager.Select("c.jpg");
        var events = new List<FileWatcherChangedEventArgs>();
        manager.FileWatcherChanged += (_, e) => events.Add(e);

        manager.FileWatcher_OnDeleted(null, new() { FullPath = "a.jpg" });
        manager.FileWatcher_OnDeleted(null, new() { FullPath = "A.JPG" });
        if (removeCurrent) manager.FileWatcher_OnDeleted(null, new() { FullPath = "c.jpg" });
        manager.Flush();

        var change = Assert.Single(events);
        Assert.Equal(removeCurrent ? 2 : 1, change.FilePaths.Count);
        Assert.Equal(removeCurrent ? "c.jpg" : "", change.AffectedCurrentFilePath);
        Assert.Equal(1, manager.CurrentIndex);
        Assert.Equal(removeCurrent ? "d.jpg" : "c.jpg", manager.SelectReplacementOfCurrent(false)!.FilePath);
    }


    /// <summary>
    /// The watcher can stop and restart without leaving a stale folder path.
    /// </summary>
    [Fact]
    public void Watcher_StopsOnEmptyPath()
    {
        using var files = new PhotoTestFiles();
        using var manager = new TestManager();
        manager.StartFileWatcher(files.Root.FullName);
        Assert.Equal(files.Root.FullName, manager.FileWatcherFolderPath);
        manager.StartFileWatcher(" ");
        Assert.True(string.IsNullOrEmpty(manager.FileWatcherFolderPath));
        manager.StopFileWatcher();
    }
}

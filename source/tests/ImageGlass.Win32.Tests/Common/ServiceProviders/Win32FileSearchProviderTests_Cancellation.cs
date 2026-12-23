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
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Win32.Tests.Common.ServiceProviders;


public sealed partial class Win32FileSearchProviderTests
{
    /// <summary>
    /// Both foreground and per-folder callbacks check cancellation before accessing the shell.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancelSearching_SkipsQueuedViewReads(bool foreground)
    {
        var view = new ShellView(_root.FullName, [CreateFile("unread.png")]);
        using var provider = new SearchProvider { Resolve = _ => Task.FromResult<ShellAppView?>(view) };
        var options = new FileSearchOptions { ForegroundShell = foreground ? view : null, UseExplorerSortOrder = true };
        var batches = new List<FileSearchingEventArgs>();
        await provider.SearchAsync([_root.FullName], options, batches.Add);

        Assert.True(provider.HasPendingWork);
        provider.CancelSearching();
        provider.Drain();

        Assert.Empty(view.Reads);
        Assert.Empty(batches);
    }


    /// <summary>
    /// Cancellation during a shell call must prevent the next cross-process read.
    /// </summary>
    [Fact]
    public async Task CancelSearching_StopsAfterReadingItems()
    {
        using var provider = new SearchProvider();
        var view = new ShellView(_root.FullName, [CreateFile("a.png")]) { ReadingItems = provider.CancelSearching };
        var batches = new List<FileSearchingEventArgs>();

        await provider.SearchAsync([], new() { ForegroundShell = view }, batches.Add);
        provider.Drain();

        Assert.Equal(["items"], view.Reads);
        Assert.Empty(batches);
    }


    /// <summary>
    /// A result ready for delivery must be discarded when its search is cancelled or disposed.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task SearchAsync_DropsPendingResults(bool fromShell, bool dispose)
    {
        var view = new ShellView(_root.FullName, [CreateFile("a.png")]);
        var options = new FileSearchOptions { ForegroundShell = fromShell ? view : null };
        var batches = new List<FileSearchingEventArgs>();
        using var provider = new SearchProvider();
        await provider.SearchAsync([_root.FullName], options, batches.Add);
        if (fromShell) provider.RunNext();

        Assert.Empty(batches);
        Assert.True(provider.HasPendingWork);
        if (dispose) provider.Dispose();
        else provider.CancelSearching();
        provider.Drain();

        Assert.Empty(batches);
    }


    /// <summary>
    /// A replacement search supersedes an earlier batch even if the old shell read already ran.
    /// </summary>
    [Fact]
    public async Task SearchAsync_OnlyDeliversTheLatestSearch()
    {
        var old = CreateFile("old.jpg");
        var current = CreateFile("current.png");
        var view = new ShellView(_root.FullName, [old]);
        var batches = new List<FileSearchingEventArgs>();
        using var provider = new SearchProvider();
        await provider.SearchAsync([], new() { ForegroundShell = view }, batches.Add);
        provider.RunNext();
        Assert.True(provider.HasPendingWork);

        var options = new FileSearchOptions { AllowedExtensions = [".png"] };
        await provider.SearchAsync([_root.FullName], options, batches.Add);
        provider.Drain();

        Assert.Same(options, provider.Options);
        Assert.Equal(current, Assert.Single(Assert.Single(batches).Results).FilePath);
    }


    /// <summary>
    /// A slow Explorer lookup must not resume a superseded search or inspect its remaining roots.
    /// </summary>
    [Fact]
    public async Task SearchAsync_SupersedesAnOutstandingFolderLookup()
    {
        var first = Path.GetDirectoryName(CreateFile("one/first.jpg"))!;
        var second = Path.GetDirectoryName(CreateFile("two/second.jpg"))!;
        var newest = CreateFile("newest.jpg");
        var oldView = new ShellView(first, []);
        var lookup = new TaskCompletionSource<ShellAppView?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var provider = new SearchProvider { Resolve = _ => lookup.Task };
        var batches = new List<FileSearchingEventArgs>();
        var old = provider.SearchAsync([first, second], new() { UseExplorerSortOrder = true }, batches.Add);
        Assert.Equal([first], provider.Lookups);

        var current = new FileSearchOptions();
        await provider.SearchAsync([_root.FullName], current, batches.Add);
        lookup.SetResult(oldView);
        await old.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        provider.Drain();

        Assert.Same(current, provider.Options);
        Assert.Equal([first], provider.Lookups);
        Assert.Empty(oldView.Reads);
        Assert.Equal(newest, Assert.Single(Assert.Single(batches).Results).FilePath);
    }


    /// <summary>
    /// Changing the caller's directory collection during lookup cannot change the remaining search roots.
    /// </summary>
    [Fact]
    public async Task SearchAsync_SnapshotsRootsBeforeShellLookup()
    {
        var first = Path.GetDirectoryName(CreateFile("one/a.jpg"))!;
        var second = Path.GetDirectoryName(CreateFile("two/b.jpg"))!;
        var roots = new List<string> { first, second };
        using var provider = new SearchProvider
        {
            Resolve = _ =>
            {
                roots.Clear();
                return Task.FromResult<ShellAppView?>(null);
            },
        };
        var batches = new List<FileSearchingEventArgs>();
        await provider.SearchAsync(roots, new() { UseExplorerSortOrder = true }, batches.Add);
        provider.Drain();

        Assert.Equal([first, second], provider.Lookups);
        Assert.Equal(2, batches.Count);
    }


    /// <summary>
    /// No delivery is scheduled when there are no roots or no progress callback.
    /// </summary>
    [Fact]
    public async Task SearchAsync_HandlesEmptyRootsAndOptionalProgress()
    {
        using var provider = new SearchProvider();
        var batches = new List<FileSearchingEventArgs>();
        await provider.SearchAsync([], new() { UseExplorerSortOrder = true }, batches.Add);
        Assert.Empty(provider.Lookups);
        Assert.False(provider.HasPendingWork);

        var path = CreateFile("file.jpg");
        await provider.SearchAsync([_root.FullName], new());
        Assert.False(provider.HasPendingWork);

        var view = new ShellView(_root.FullName, [path]);
        await provider.SearchAsync([], new() { ForegroundShell = view });
        provider.RunNext();
        Assert.False(provider.HasPendingWork);
        Assert.Empty(batches);
    }
}

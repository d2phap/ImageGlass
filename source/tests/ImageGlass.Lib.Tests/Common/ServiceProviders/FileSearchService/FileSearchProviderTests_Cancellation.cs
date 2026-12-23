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
using ImageGlass.Common.ServiceProviders.FileSearchService;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.ServiceProviders.FileSearchService;


public sealed partial class FileSearchProviderTests
{
    /// <summary>
    /// Cancelling the first callback stops later roots and leaves the provider reusable.
    /// </summary>
    [Fact]
    public async Task CancelSearching_StopsBetweenRootsAndAllowsAnotherSearch()
    {
        var first = CreateFile("one/a.jpg");
        var second = CreateFile("two/b.jpg");
        using var provider = new FileSearchProvider();
        var batches = new List<FileSearchingEventArgs>();
        await provider.SearchAsync([Path.GetDirectoryName(first)!, Path.GetDirectoryName(second)!], new(), batch =>
        {
            batches.Add(batch);
            provider.CancelSearching();
        });
        Assert.Equal(first, Assert.Single(Assert.Single(batches).Results).FilePath);

        provider.CancelSearching();
        var options = new FileSearchOptions { SearchSubDirectories = true };
        Assert.Equal([first, second], await SearchPathsAsync(provider, options));
        Assert.Same(options, provider.Options);
    }


    /// <summary>
    /// A cancellation during filtering prevents the sort and any progress notification.
    /// </summary>
    [Fact]
    public async Task CancelSearching_StopsBeforeSorting()
    {
        CreateFile("a.jpg");
        using var provider = new ControlledProvider();
        provider.Filtering = provider.CancelSearching;
        var batches = new List<FileSearchingEventArgs>();

        await provider.SearchAsync([_root.FullName], new(), batches.Add);

        Assert.Equal(1, provider.FilterCalls);
        Assert.Equal(0, provider.SortCalls);
        Assert.Empty(batches);
    }


    /// <summary>
    /// A stale batch must be discarded even if cancellation occurs during deferred sorting.
    /// </summary>
    [Theory]
    [InlineData("cancel")]
    [InlineData("replace")]
    [InlineData("dispose")]
    public async Task SearchAsync_DiscardsAnObsoleteBatchBeforeDelivery(string action)
    {
        CreateFile("old.jpg");
        var next = CreateFile("new.png");
        var stale = new List<FileSearchingEventArgs>();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var timeout = TimeSpan.FromSeconds(10);
        var token = TestContext.Current.CancellationToken;
        var timedOut = false;
        using var provider = new ControlledProvider
        {
            BeforeFirstEntry = () =>
            {
                entered.SetResult();
                timedOut = !release.Wait(timeout, token);
            },
        };
        var search = provider.SearchAsync([_root.FullName], new() { AllowedExtensions = [".jpg"] }, stale.Add);
        try
        {
            await entered.Task.WaitAsync(timeout, token);
            switch (action)
            {
                case "cancel":
                    provider.CancelSearching();
                    break;
                case "replace":
                    var options = new FileSearchOptions { AllowedExtensions = [".png"] };
                    var current = await SearchPathsAsync(provider, options).WaitAsync(timeout, token);
                    Assert.Equal([next], current);
                    Assert.Same(options, provider.Options);
                    break;
                case "dispose":
                    provider.Dispose();
                    Assert.True(provider.IsDisposed);
                    break;
            }
        }
        finally
        {
            release.Set();
            await search.WaitAsync(timeout, token);
        }

        Assert.False(timedOut);
        Assert.Empty(stale);
    }


    /// <summary>
    /// Filtering applies to entries supplied by other providers without reopening their paths.
    /// </summary>
    [Fact]
    public void OnFiltering_MatchesTheFinalExtensionOfCapturedEntries()
    {
        var image = FileSearchEntry.FromPath(CreateFile("image.backup.JpG"));
        var other = image with { FilePath = "other.jpg.tmp" };
        File.Delete(image.FilePath);
        using var provider = new ControlledProvider();
        FileSearchEntry[] entries = [other, image];

        Assert.Equal(entries, provider.Filter(entries, new()));
        Assert.Empty(provider.Filter(entries, new() { AllowedExtensions = [] }));
        var options = new FileSearchOptions { AllowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".JPG" } };
        Assert.Same(image, Assert.Single(provider.Filter(entries, options)));
    }


    /// <summary>
    /// An already cancelled enumeration yields no files even when the folder contains matches.
    /// </summary>
    [Fact]
    public void EnumerateFileEntries_HonorsPreCancellation()
    {
        CreateFile("image.png");
        var entries = ControlledProvider.Enumerate(_root.FullName, new CancellationToken(true));
        Assert.Empty(entries);
    }


    private sealed class ControlledProvider : FileSearchProvider
    {
        public int FilterCalls { get; private set; }
        public int SortCalls { get; private set; }
        public Action? Filtering { get; set; }
        public Action? BeforeFirstEntry { get; init; }


        /// <summary>
        /// Exercises cancellation independently of the search loop's earlier checks.
        /// </summary>
        public static List<FileSearchEntry> Enumerate(string directory, CancellationToken token)
            => EnumerateFileEntries(directory, new(), false, token);


        /// <summary>
        /// Supplies entries that did not go through the directory enumerator's extension filter.
        /// </summary>
        public IEnumerable<FileSearchEntry> Filter(IEnumerable<FileSearchEntry> entries, FileSearchOptions options)
            => OnFiltering(entries, options);


        /// <summary>
        /// Allows cancellation between enumeration and sorting.
        /// </summary>
        protected override IEnumerable<FileSearchEntry> OnFiltering(IEnumerable<FileSearchEntry> fileList,
            FileSearchOptions options)
        {
            FilterCalls++;
            Filtering?.Invoke();
            return base.OnFiltering(fileList, options);
        }


        /// <summary>
        /// Pauses only the first search when the deferred query is materialized.
        /// </summary>
        protected override IOrderedEnumerable<FileSearchEntry> OnSorting(IEnumerable<FileSearchEntry> fileList,
            FileSearchOptions options)
        {
            SortCalls++;
            if (SortCalls == 1 && BeforeFirstEntry is not null)
            {
                fileList = fileList.Select((entry, index) =>
                {
                    if (index == 0) BeforeFirstEntry();
                    return entry;
                });
            }

            return base.OnSorting(fileList, options);
        }
    }
}

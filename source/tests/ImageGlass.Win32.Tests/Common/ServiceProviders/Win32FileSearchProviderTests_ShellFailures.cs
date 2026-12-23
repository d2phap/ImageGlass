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
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Win32.Tests.Common.ServiceProviders;


public sealed partial class Win32FileSearchProviderTests
{
    /// <summary>
    /// Shell HRESULTs can surface as managed exceptions, and a failed lookup only affects that folder.
    /// </summary>
    [Theory]
    [InlineData(unchecked((int)0x80004001))]
    [InlineData(unchecked((int)0x80004002))]
    [InlineData(unchecked((int)0x80070005))]
    [InlineData(unchecked((int)0x80004005))]
    public async Task OpeningView_LookupFailureFallsBackAndContinues(int hresult)
    {
        var first = CreateFile("first/one.jpg");
        var second = CreateFile("second/two.jpg");
        CreateFile("second/omitted.jpg");
        var firstFolder = Path.GetDirectoryName(first)!;
        var secondFolder = Path.GetDirectoryName(second)!;
        var view = new ShellView(secondFolder, [second]);
        using var provider = new SearchProvider
        {
            Resolve = path => path == firstFolder
                ? Task.FromException<ShellAppView?>(Marshal.GetExceptionForHR(hresult, -1)!)
                : Task.FromResult<ShellAppView?>(view),
        };
        var batches = new List<FileSearchingEventArgs>();

        await provider.SearchAsync([firstFolder, secondFolder], new() { UseExplorerSortOrder = true }, batches.Add);
        provider.Drain();

        Assert.Equal([firstFolder, secondFolder], provider.Lookups);
        Assert.Equal(2, batches.Count);
        Assert.Equal(first, Assert.Single(batches[0].Results).FilePath);
        Assert.Equal(second, Assert.Single(batches[1].Results).FilePath);
    }


    /// <summary>
    /// A view that fails after lookup should behave like one returning an unreadable item list.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ShellItems_FailedReadFallsBackToTheKnownFolder(bool foreground, bool comError)
    {
        var expected = CreateFile("photo.png");
        CreateFile("other.txt");
        var view = new ShellView(_root.FullName, null)
        {
            ItemsError = comError ? new COMException() : new NotImplementedException(),
        };
        using var provider = new SearchProvider { Resolve = _ => Task.FromResult<ShellAppView?>(view) };
        var options = new FileSearchOptions
        {
            ForegroundShell = foreground ? view : null,
            AllowedExtensions = [".png"],
            UseExplorerSortOrder = true,
        };

        var results = await SearchSingleBatchAsync(provider, options);

        Assert.Equal(expected, Assert.Single(results).FilePath);
        Assert.Equal(foreground ? 0 : 1, provider.Lookups.Count);
    }


    /// <summary>
    /// Valid listed items remain usable when the foreground tab closes before reporting its path.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ForegroundView_FailedPathReadPreservesListedItems(bool comError)
    {
        var expected = CreateFile("listed.jpg");
        CreateFile("omitted.jpg");
        var view = new ShellView("", [expected])
        {
            PathError = comError ? new COMException() : new InvalidCastException(),
        };
        using var provider = new SearchProvider();

        var results = await SearchSingleBatchAsync(provider, new() { ForegroundShell = view, SearchSubDirectories = true });

        Assert.Equal(expected, Assert.Single(results).FilePath);
    }


    /// <summary>
    /// A closed search view may have neither usable entries nor a directory to fall back to.
    /// </summary>
    [Fact]
    public async Task ForegroundView_LostConnectionDoesNotFaultThePostedRead()
    {
        var view = new ShellView("", null)
        {
            ItemsError = new UnauthorizedAccessException(),
            PathError = new InvalidCastException(),
        };
        using var provider = new SearchProvider();
        var batches = new List<FileSearchingEventArgs>();
        await provider.SearchAsync([], new() { ForegroundShell = view }, batches.Add);
        provider.Drain();
        Assert.Empty(batches);
    }


    /// <summary>
    /// A non-Windows shell object cannot provide a view and must leave the requested folders searchable.
    /// </summary>
    [Fact]
    public async Task ForegroundView_IgnoresIncompatibleShellObjects()
    {
        var expected = CreateFile("photo.jpg");
        using var provider = new SearchProvider();
        var results = await SearchSingleBatchAsync(provider, new() { ForegroundShell = new object() });
        Assert.Equal(expected, Assert.Single(results).FilePath);
    }
}

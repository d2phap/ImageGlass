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
using ImageGlass.Common.Types;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.ServiceProviders.FileSearchService;


public sealed partial class FileSearchProviderTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ig-search-");
    public static bool IsWindows => OperatingSystem.IsWindows();


    /// <summary>
    /// A fresh search lists visible files in the root in ascending name order.
    /// </summary>
    [Fact]
    public void Options_DefaultToGroupedNonRecursiveNameSearch()
    {
        using var provider = new FileSearchProvider();
        var options = provider.Options;
        Assert.Null(options.AllowedExtensions);
        Assert.Equal(ImageOrderBy.Name, options.OrderBy);
        Assert.Equal(ImageOrderType.Asc, options.OrderType);
        Assert.Equal(StringComparison.OrdinalIgnoreCase, options.CompareMode);
        Assert.True(options.GroupByDir);
        Assert.False(options.SearchSubDirectories);
        Assert.False(options.IncludeHidden);
        Assert.False(options.UseExplorerSortOrder);
        Assert.Null(options.ForegroundShell);
    }


    /// <summary>
    /// The entry retains the enumerated metadata after the source changes or disappears.
    /// </summary>
    [Fact]
    public void FileSearchEntry_SnapshotsLengthTimesAndAttributes()
    {
        var path = CreateFile("album/ảnh 02.jpg", 37);
        File.SetLastWriteTimeUtc(path, new DateTime(2020, 4, 5, 6, 7, 8, DateTimeKind.Utc));
        File.SetLastAccessTimeUtc(path, new DateTime(2021, 4, 5, 6, 7, 8, DateTimeKind.Utc));
        var file = new FileInfo(path);
        var entry = FileSearchEntry.FromFileInfo(file);
        var fromPath = FileSearchEntry.FromPath(Path.GetRelativePath(Environment.CurrentDirectory, path));

        Assert.Equal(entry, fromPath);
        Assert.Equal(path, entry.FilePath);
        Assert.Equal(file.Attributes, entry.Attributes);
        Assert.Equal(file.CreationTimeUtc, entry.FileCreationTimeUtc);
        Assert.Equal(file.LastWriteTimeUtc, entry.FileLastWriteTimeUtc);
        Assert.Equal(file.LastAccessTimeUtc, entry.FileLastAccessTimeUtc);

        File.WriteAllBytes(path, [1]);
        Assert.Equal(1, FileSearchEntry.FromPath(path).FileSizeInBytes);
        File.Delete(path);
        Assert.Equal(37, entry.FileSizeInBytes);
        Assert.Throws<FileNotFoundException>(() => FileSearchEntry.FromPath(path));
    }


    /// <summary>
    /// Search publishes one independent batch per root and continues after an unavailable directory.
    /// </summary>
    [Fact]
    public async Task SearchAsync_PublishesResultsInRootOrder()
    {
        var first = CreateFile("z/2.jpg", 11);
        var second = CreateFile("a/1.png", 20);
        var empty = _root.CreateSubdirectory("empty");
        var options = new FileSearchOptions();
        using var provider = new FileSearchProvider();
        var batches = new List<FileSearchingEventArgs>();
        var roots = new List<string>
        {
            Path.GetDirectoryName(first)!,
            Path.Combine(_root.FullName, "missing"),
            empty.FullName,
            Path.GetDirectoryName(second)!,
        };

        await provider.SearchAsync(roots, options, batch =>
        {
            batches.Add(batch);
            roots.Clear();
        });

        Assert.Same(options, provider.Options);
        Assert.Equal(4, batches.Count);
        Assert.Equal(FileSearchEntry.FromPath(first), Assert.Single(batches[0].Results));
        Assert.Empty(batches[1].Results);
        Assert.Empty(batches[2].Results);
        Assert.Equal(FileSearchEntry.FromPath(second), Assert.Single(batches[3].Results));
    }


    /// <summary>
    /// An empty root list has no callbacks, and a search can run without a subscriber.
    /// </summary>
    [Fact]
    public async Task SearchAsync_AcceptsEmptyRootsAndOptionalProgress()
    {
        using var provider = new FileSearchProvider();
        var batches = new List<FileSearchingEventArgs>();
        await provider.SearchAsync([], new(), batches.Add);
        Assert.Empty(batches);

        var path = CreateFile("page.jpg");
        await provider.SearchAsync([_root.FullName], new());
        await provider.SearchAsync([_root.FullName], new(), batches.Add);
        Assert.Equal(path, Assert.Single(Assert.Single(batches).Results).FilePath);
    }


    /// <summary>
    /// A null allowlist accepts all files while an empty one accepts none.
    /// </summary>
    [Fact]
    public async Task SearchAsync_DistinguishesMissingAndEmptyFilters()
    {
        var extensionless = CreateFile("readme");
        var renamed = CreateFile("photo.jpg.bak");
        var image = CreateFile("photo.JpG");
        var alternate = CreateFile("image.v1.PNG");
        using var provider = new FileSearchProvider();

        var all = await SearchPathsAsync(provider, new());
        Assert.Equal([alternate, image, renamed, extensionless], all);
        Assert.Empty(await SearchPathsAsync(provider, new() { AllowedExtensions = [] }));
        Assert.Equal([alternate, image], await SearchPathsAsync(provider, new() { AllowedExtensions = [".png", ".jpg"] }));
        Assert.Equal([extensionless], await SearchPathsAsync(provider, new() { AllowedExtensions = [""] }));
    }


    /// <summary>
    /// Recursion and hidden-file inclusion independently control hidden files and entire hidden subtrees.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SearchAsync_RespectsVisibilityAndRecursion(bool recurse, bool hidden)
    {
        var visible = CreateFile("root.jpg");
        var hiddenFile = CreateFile(".hidden.jpg");
        var nested = CreateFile("folder/child.jpg");
        var hiddenChild = CreateFile(".private/deep/photo.jpg");
        if (IsWindows)
        {
            File.SetAttributes(hiddenFile, File.GetAttributes(hiddenFile) | FileAttributes.Hidden);
            var privateDir = Path.Combine(_root.FullName, ".private");
            File.SetAttributes(privateDir, File.GetAttributes(privateDir) | FileAttributes.Hidden);
        }

        using var provider = new FileSearchProvider();
        var results = await SearchPathsAsync(provider, new() { IncludeHidden = hidden, SearchSubDirectories = recurse });

        var expected = new List<string> { visible };
        if (hidden) expected.Add(hiddenFile);
        if (recurse) expected.Add(nested);
        if (hidden && recurse) expected.Add(hiddenChild);
        Assert.Equal(expected.Order(StringComparer.Ordinal), results.Order(StringComparer.Ordinal));
    }


    /// <summary>
    /// System files and directories remain excluded even with hidden images enabled.
    /// </summary>
    [Fact(Skip = "Requires Windows system attributes.", SkipUnless = nameof(IsWindows))]
    public async Task SearchAsync_SkipsSystemFilesAndSubdirectories()
    {
        var visible = CreateFile("normal.jpg");
        var systemFile = CreateFile("system.jpg");
        CreateFile("system/inside.jpg");
        var systemDir = Path.Combine(_root.FullName, "system");
        File.SetAttributes(systemFile, File.GetAttributes(systemFile) | FileAttributes.System);
        File.SetAttributes(systemDir, File.GetAttributes(systemDir) | FileAttributes.System);
        using var provider = new FileSearchProvider();

        var paths = await SearchPathsAsync(provider, new() { IncludeHidden = true, SearchSubDirectories = true });

        Assert.Equal([visible], paths);
    }


    /// <summary>
    /// Creates an isolated file with a known size, including any parent folders.
    /// </summary>
    private string CreateFile(string name, int size = 1)
    {
        var path = Path.GetFullPath(name, _root.FullName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[size]);
        return path;
    }


    /// <summary>
    /// Reads the single batch produced for this test's root.
    /// </summary>
    private async Task<string[]> SearchPathsAsync(FileSearchProvider provider, FileSearchOptions options)
    {
        var batches = new List<FileSearchingEventArgs>();
        await provider.SearchAsync([_root.FullName], options, batches.Add);
        return Assert.Single(batches).Results.Select(entry => entry.FilePath).ToArray();
    }


    /// <summary>
    /// Removes the search tree after the worker has finished.
    /// </summary>
    public void Dispose() => _root.Delete(recursive: true);
}

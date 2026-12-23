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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.ServiceProviders.FileSearchService;


public sealed partial class FileSearchProviderTests
{
    /// <summary>
    /// Linux locale selection honors category precedence and removes encoding and modifier suffixes.
    /// </summary>
    [Theory]
    [InlineData("de_DE.UTF-8", "fr_FR", "en_US", "de-DE")]
    [InlineData("", "fr_FR@euro", "en_US", "fr-FR")]
    [InlineData(null, "", "en_US.UTF-8", "en-US")]
    [InlineData(null, null, null, "")]
    [InlineData("", "", "", "")]
    [InlineData("C.UTF-8", null, "de_DE", "")]
    [InlineData(null, "POSIX", "en_US", "")]
    [InlineData("bad/locale", null, null, "")]
    public void GetLinuxCollation_ResolvesLocaleWithoutChangingProcessCulture(string? all, string? collate,
        string? lang, string expected)
    {
        var collation = FileSearchProvider.GetLinuxCollation(all, collate, lang);
        var invariantOnly = CultureInfo.GetCultures(CultureTypes.AllCultures).Length == 1;
        Assert.Equal(invariantOnly ? string.Empty : expected, collation.Name);
    }


    /// <summary>
    /// The watcher and initial enumeration must agree in both directions for every deterministic order.
    /// </summary>
    [Theory]
    [InlineData(ImageOrderBy.Name)]
    [InlineData(ImageOrderBy.Extension)]
    [InlineData(ImageOrderBy.FileSize)]
    [InlineData(ImageOrderBy.DateCreated)]
    [InlineData(ImageOrderBy.DateAccessed)]
    [InlineData(ImageOrderBy.DateModified)]
    [InlineData(ImageOrderBy.ExifDateTaken)]
    [InlineData(ImageOrderBy.ExifRating)]
    public async Task SortFiles_MatchesSearchOrder(ImageOrderBy order)
    {
        var a = CreateFile("photo10.jpg", 10);
        var b = CreateFile("photo2.webp", 20);
        var c = CreateFile("photo5.PNG", 30);
        var early = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var middle = early.AddDays(1);
        var late = early.AddDays(2);
        if (IsWindows)
        {
            File.SetCreationTimeUtc(a, late);
            File.SetCreationTimeUtc(b, middle);
            File.SetCreationTimeUtc(c, early);
        }
        File.SetLastWriteTimeUtc(a, middle);
        File.SetLastWriteTimeUtc(b, late);
        File.SetLastWriteTimeUtc(c, early);
        File.SetLastAccessTimeUtc(a, middle);
        File.SetLastAccessTimeUtc(b, early);
        File.SetLastAccessTimeUtc(c, late);

        string[] byName = [b, c, a];
        string[] expected = order switch
        {
            ImageOrderBy.Extension => [a, c, b],
            ImageOrderBy.FileSize => [a, b, c],
            ImageOrderBy.DateCreated => byName.OrderBy(File.GetCreationTimeUtc).ToArray(),
            ImageOrderBy.DateModified => [c, a, b],
            ImageOrderBy.DateAccessed => [b, a, c],
            _ => byName,
        };

        using var provider = new FileSearchProvider();
        var options = new FileSearchOptions { OrderBy = order };
        Assert.Equal(expected, await SearchPathsAsync(provider, options));
        Assert.Equal(expected, provider.SortFiles([b, a, c], options));

        options.OrderType = ImageOrderType.Desc;
        Array.Reverse(expected);
        Assert.Equal(expected, await SearchPathsAsync(provider, options));
        Assert.Equal(expected, provider.SortFiles([c, b, a], options));
    }


    /// <summary>
    /// Equal metadata values fall back to natural file names in the requested direction.
    /// </summary>
    [Theory]
    [InlineData(ImageOrderBy.FileSize)]
    [InlineData(ImageOrderBy.Extension)]
    [InlineData(ImageOrderBy.DateCreated)]
    [InlineData(ImageOrderBy.DateAccessed)]
    [InlineData(ImageOrderBy.DateModified)]
    public void OnSorting_BreaksTiesUsingCapturedNamesAfterDeletion(ImageOrderBy order)
    {
        var original = FileSearchEntry.FromPath(CreateFile("page10.jpg"));
        var other = original with { FilePath = Path.Combine(_root.FullName, "page2.JPG") };
        File.Delete(original.FilePath);
        using var provider = new SortingProvider();
        var options = new FileSearchOptions { OrderBy = order };

        Assert.Equal([other, original], provider.OrderEntries([original, other], options));
        options.OrderType = ImageOrderType.Desc;
        Assert.Equal([original, other], provider.OrderEntries([other, original], options));
    }


    /// <summary>
    /// Grouping orders the directories before the primary key without changing the order within a folder.
    /// </summary>
    [Theory]
    [InlineData(true, ImageOrderType.Asc)]
    [InlineData(true, ImageOrderType.Desc)]
    [InlineData(false, ImageOrderType.Asc)]
    [InlineData(false, ImageOrderType.Desc)]
    public async Task SortFiles_GroupsDirectoriesBeforeOrderingBySize(bool group, ImageOrderType direction)
    {
        var small = CreateFile("album10/c.jpg", 1);
        var medium = CreateFile("album2/b.jpg", 2);
        var large = CreateFile("album2/a.jpg", 3);
        using var provider = new FileSearchProvider();
        var options = new FileSearchOptions
        {
            OrderBy = ImageOrderBy.FileSize,
            OrderType = direction,
            GroupByDir = group,
            SearchSubDirectories = true,
        };
        string[] expected = group ? [medium, large, small] : [small, medium, large];
        if (direction == ImageOrderType.Desc) Array.Reverse(expected);

        Assert.Equal(expected, await SearchPathsAsync(provider, options));
        Assert.Equal(expected, provider.SortFiles([medium, small, large], options));
    }


    /// <summary>
    /// Shuffling preserves every path exactly once and keeps the requested directory groups together.
    /// </summary>
    [Theory]
    [InlineData(true, ImageOrderType.Asc)]
    [InlineData(true, ImageOrderType.Desc)]
    [InlineData(false, ImageOrderType.Asc)]
    public async Task RandomOrder_PreservesContentsAndGrouping(bool grouped, ImageOrderType direction)
    {
        var a = CreateFile("folder2/a.jpg");
        var b = CreateFile("folder2/b.jpg");
        var c = CreateFile("folder10/c.jpg");
        var d = CreateFile("folder10/d.jpg");
        using var provider = new FileSearchProvider();
        var options = new FileSearchOptions
        {
            OrderBy = ImageOrderBy.Random,
            OrderType = direction,
            SearchSubDirectories = true,
            GroupByDir = grouped,
        };
        string[] paths = [a, c, b, d];
        var scanned = await SearchPathsAsync(provider, options);
        var sorted = provider.SortFiles(paths, options).ToArray();

        foreach (var result in new[] { scanned, sorted })
        {
            Assert.Equal(paths.Order(StringComparer.Ordinal), result.Order(StringComparer.Ordinal));
            if (!grouped) continue;
            var directories = result.Select(Path.GetDirectoryName);
            var first = Path.GetDirectoryName(direction == ImageOrderType.Asc ? a : c);
            var last = Path.GetDirectoryName(direction == ImageOrderType.Asc ? c : a);
            Assert.Equal([first, first, last, last], directories);
        }
    }


    /// <summary>
    /// A provider's platform comparer applies to both directory and file names on both sorting paths.
    /// </summary>
    [Fact]
    public async Task NameOrder_UsesThePlatformComparerForBothPaths()
    {
        var a = CreateFile("folder10/page10.png");
        var b = CreateFile("folder10/page2.png");
        var c = CreateFile("folder2/page1.png");
        using var provider = new OrdinalProvider();
        var options = new FileSearchOptions
        {
            SearchSubDirectories = true,
            CompareMode = StringComparison.Ordinal,
        };

        Assert.Equal([a, b, c], await SearchPathsAsync(provider, options));
        Assert.Equal([a, b, c], provider.SortFiles([b, c, a], options));
        options.OrderType = ImageOrderType.Desc;
        Assert.Equal([c, b, a], await SearchPathsAsync(provider, options));
        Assert.Equal([c, b, a], provider.SortFiles([b, a, c], options));
    }


    /// <summary>
    /// The requested case comparison applies independently of a provider's previous search.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NameOrder_HonorsExplicitComparisonMode(bool group)
    {
        var upper = CreateFile("Z/Z.png");
        var lower = CreateFile("a/a.png");
        var options = new FileSearchOptions { SearchSubDirectories = true, GroupByDir = group };
        using var provider = new FileSearchProvider();
        Assert.Equal([lower, upper], await SearchPathsAsync(provider, options));

        var ordinal = new FileSearchOptions
        {
            CompareMode = StringComparison.Ordinal,
            SearchSubDirectories = true,
            GroupByDir = group,
        };
        Assert.Equal([upper, lower], provider.SortFiles([lower, upper], ordinal));
        Assert.Equal([upper, lower], await SearchPathsAsync(provider, ordinal));
        Assert.Equal([lower, upper], provider.SortFiles([upper, lower], options));
    }


    /// <summary>
    /// Sorting virtual names and extensions needs no disk access and leaves duplicate paths intact.
    /// </summary>
    [Theory]
    [InlineData(ImageOrderBy.Name)]
    [InlineData(ImageOrderBy.Extension)]
    public void SortFiles_HandlesUnmaterializedPathsAndEmptyLists(ImageOrderBy order)
    {
        using var provider = new FileSearchProvider();
        var options = new FileSearchOptions { OrderBy = order };
        Assert.Empty(provider.SortFiles([], options));
        Assert.Equal(["2.jpg", "2.jpg", "10.png"], provider.SortFiles(["10.png", "2.jpg", "2.jpg"], options));
    }


    private sealed class SortingProvider : FileSearchProvider
    {
        /// <summary>
        /// Sorts captured metadata independently of the filesystem.
        /// </summary>
        public IEnumerable<FileSearchEntry> OrderEntries(IEnumerable<FileSearchEntry> entries, FileSearchOptions options)
            => OnSorting(entries, options);
    }


    private sealed class OrdinalProvider : FileSearchProvider
    {
        /// <summary>
        /// Ordinal ordering puts 10 before 2, making it distinguishable from the shared natural comparer.
        /// </summary>
        protected override IComparer<string?> CreateNameComparer(bool ascending, bool isFileName)
            => ascending ? StringComparer.Ordinal : Comparer<string?>.Create((x, y) => StringComparer.Ordinal.Compare(y, x));
    }
}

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
using Avalonia.Threading;
using D2Phap;
using ImageGlass.Common;
using ImageGlass.Common.ServiceProviders.FileSearchService;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Win32;

namespace ImageGlass.Win32.Common.ServiceProviders;

public partial class Win32FileSearchProvider : FileSearchProvider
{
    /// <summary>
    /// Serializes shell reads and result delivery with cancellation on the UI thread.
    /// </summary>
    internal virtual void PostToUiThread(Action action) => Dispatcher.UIThread.Post(action);


    /// <summary>
    /// Looks up the folder on the UI thread that owns the shell's COM objects.
    /// </summary>
    internal virtual Task<ShellAppView?> FindOpeningViewOnUiThreadAsync(string dirPath)
        => Dispatcher.UIThread.InvokeAsync(() => new EggShell().FindOpeningView(dirPath, true)).GetTask();


    /// <summary>
    /// Uses Windows logical ordering for both file names and directory paths.
    /// </summary>
    protected override IComparer<string?> CreateNameComparer(bool ascending, bool isFileName)
    {
        return Comparer<string?>.Create(ascending ? CompareNames : (x, y) => CompareNames(y, x));
    }


    /// <summary>
    /// Compares names with <c>StrCmpLogicalW</c>, placing nulls first.
    /// </summary>
    private static int CompareNames(string? x, string? y)
    {
        if (x == y) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        return PInvoke.StrCmpLogical(x, y);
    }


    /// <summary>
    /// Searches files from the provided directories, following these steps:
    /// 
    /// <list type="number">
    /// <item>
    ///   Get files from provided shell view of <see cref="FileSearchOptions.ForegroundShell"/>,
    ///   ignoring the param <c><paramref name="dirs"/></c>.
    /// </item>
    /// <item>
    ///   If not (or error), and <see cref="FileSearchOptions.UseExplorerSortOrder"/> is <c>true</c>,
    ///   try to get the shell view from each param <c><paramref name="dirs"/></c> provided, then do step 1.
    /// </item>
    /// <item>
    ///   If not shell view from step 2, use the normal searching process:
    /// </item>
    /// </list>
    /// 
    /// The shell view only decides <i>which</i> files are listed; their order still comes from
    /// <see cref="FileSearchOptions.OrderBy"/> unless <see cref="FileSearchOptions.UseExplorerSortOrder"/> is <c>true</c>.
    /// 
    /// <inheritdoc/>
    /// </summary>
    public override async Task SearchAsync(IEnumerable<string> dirs, FileSearchOptions options, Action<FileSearchingEventArgs>? progressFn = null)
    {
        Options = options;

        // cancel ongoing search
        CancelSearching();
        var token = _cancelSearching.Token;

        // Publishing on the UI thread serializes old-search cancellation with list updates.
        Action<FileSearchingEventArgs>? publish = progressFn is null
            ? null
            : e => PostToUiThread(() =>
            {
                if (!token.IsCancellationRequested) progressFn(e);
            });


        // 1. get files from the foreground window; a search result has no other source,
        // so the shell is used whenever the caller supplies one
        if (options.ForegroundShell is ShellAppView foregroundView)
        {
            PostToUiThread(() =>
            {
                if (token.IsCancellationRequested) return;

                FindFiles_WithShell(foregroundView, null, options, publish, token);
            });

            return;
        }


        // 2. get files from the given directories
        var fvMap = new ConcurrentDictionary<string, ShellAppView?>();
        var dirList = dirs.ToList();

        if (options.UseExplorerSortOrder)
        {
            // find and save all shell folder view
            foreach (var dirPath in dirList)
            {
                if (token.IsCancellationRequested) return;

                ShellAppView? fv = null;
                try
                {
                    fv = await FindOpeningViewOnUiThreadAsync(dirPath);
                }
                catch
                {
                    // a failing shell (e.g. a third-party file manager) only costs the Explorer order, the dir is still searched below
                }

                _ = fvMap.TryAdd(dirPath, fv);
            }
        }


        // 3. start searching in a separate thread
        await Task.Run(() =>
        {
            foreach (var dirPath in dirList)
            {
                if (token.IsCancellationRequested) break;
                var folderShellView = fvMap.GetValueOrDefault(dirPath);

                // with shell
                if (folderShellView != null)
                {
                    PostToUiThread(() =>
                    {
                        if (!token.IsCancellationRequested)
                        {
                            FindFiles_WithShell(folderShellView, dirPath, options, publish, token);
                        }
                    });
                }

                // without shell
                else
                {
                    FindFiles(dirPath, options, publish, token);
                }
            }
        });


        // dipose shell objects
        fvMap.Clear();
    }


    /// <summary>
    /// Reads a shell view, falling back to the folder when its item list is unavailable.
    /// </summary>
    private void FindFiles_WithShell(ShellAppView view, string? rootDir,
        FileSearchOptions options, Action<FileSearchingEventArgs>? progressFn,
        CancellationToken token)
    {
        // Shell HRESULTs can surface as managed exceptions such as InvalidCastException (#2137).
        IReadOnlyList<string>? shellPaths;
        try { shellPaths = view.GetTabViewItems(); }
        catch { shellPaths = null; }

        if (token.IsCancellationRequested) return;

        // The tab can close after returning usable paths.
        if (rootDir is null)
        {
            try { rootDir = view.GetTabViewPath(); }
            catch { }
        }

        if (shellPaths is null)
        {
            if (!string.IsNullOrWhiteSpace(rootDir))
            {
                FindFiles(rootDir, options, progressFn, token);
            }
            return;
        }


        // directory enumeration provides their filesystem metadata.
        var isFileSystemDirectory = !string.IsNullOrWhiteSpace(rootDir)
            && Path.IsPathFullyQualified(rootDir)
            && Directory.Exists(rootDir);
        var entriesByPath = isFileSystemDirectory
            ? EnumerateFileEntries(rootDir!, options, false, token).ToDictionary(entry => entry.FilePath, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, FileSearchEntry>(StringComparer.OrdinalIgnoreCase);

        if (token.IsCancellationRequested) return;

        var entries = shellPaths
            .Select(path =>
            {
                // ignore special folders
                if (path.StartsWith(EggShell.SPECIAL_DIR_PREFIX, StringComparison.InvariantCultureIgnoreCase)) return null;

                // filter unsupported Shell items
                if (options.AllowedExtensions is not null)
                {
                    var ext = Path.GetExtension(path).ToLowerInvariant();
                    if (!options.AllowedExtensions.Contains(ext)) return null;
                }

                try
                {
                    var entry = entriesByPath.GetValueOrDefault(path) ?? FileSearchEntry.FromPath(path);
                    var attrs = entry.Attributes;

                    // path is dir
                    if (attrs.HasFlag(FileAttributes.Directory)) return null;

                    // path is hidden/system
                    if ((attrs & BHelper.GetSkippedFileAttributes(options.IncludeHidden)) != 0) return null;

                    return entry;
                }
                catch
                {
                    return null;
                }
            })
            .Where(entry => entry is not null)
            .Cast<FileSearchEntry>()
            .ToList();

        // cancel if requested
        if (token.IsCancellationRequested) return;

        // the shell only decided which files are listed; the user's own order still applies
        var results = options.UseExplorerSortOrder
            ? entries
            : OnSorting(entries, options).ToList();

        // emit results
        progressFn?.Invoke(new FileSearchingEventArgs(results));


        // cancel if requested
        if (token.IsCancellationRequested) return;


        // search all sub-directories if root dir is a real filesystem directory.
        // Skip for shell URIs like `search-ms:` or `shell:` which are not valid paths
        // for Directory.EnumerateDirectories and would throw IOException.
        // https://github.com/d2phap/ImageGlass/issues/2189
        if (options.SearchSubDirectories && isFileSystemDirectory)
        {
            // search files for the sub dirs
            // get sub folders
            var subDirList = Directory.EnumerateDirectories(rootDir!, "*",
                BHelper.GetEnumerationOptions(options.IncludeHidden));

            // find files in sub-folders
            foreach (var dirPath in subDirList)
            {
                FindFiles(dirPath, options, progressFn, token);
            }
        }
    }

}

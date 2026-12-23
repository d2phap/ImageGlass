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
using ImageGlass.Common.Types;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Helpers;


public sealed class FileIOTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ig-io-");

    public static bool IsWindows => OperatingSystem.IsWindows();


    /// <summary>
    /// Clean up only this test's files.
    /// </summary>
    public void Dispose() => _root.Delete(recursive: true);


    /// <summary>
    /// A directory probe must leave existing files untouched.
    /// </summary>
    [Fact]
    public void CheckPathWritable_PreservesExistingProbeName()
    {
        var existing = Path.Combine(_root.FullName, "test_write_file.temp");
        File.WriteAllText(existing, "keep");

        Assert.True(BHelper.CheckPathWritable(PathType.Dir, _root.FullName));

        Assert.Equal("keep", File.ReadAllText(existing));
        Assert.Equal(existing, Assert.Single(Directory.GetFiles(_root.FullName)));
    }


    /// <summary>
    /// Successful and failed probes leave no new paths behind.
    /// </summary>
    [Fact]
    public void CheckPathWritable_HandlesFilesDirectoriesAndMissingParents()
    {
        var file = Path.Combine(_root.FullName, "image.jpg");
        var dir = Path.Combine(_root.FullName, "missing");
        File.WriteAllText(file, "keep");

        Assert.True(BHelper.CheckPathWritable(PathType.File, file));
        Assert.Equal("keep", File.ReadAllText(file));
        Assert.False(BHelper.CheckPathWritable(PathType.Dir, file));
        Assert.False(BHelper.CheckPathWritable(PathType.File, _root.FullName));
        Assert.True(BHelper.CheckPathWritable(PathType.Dir, dir));
        Assert.False(Directory.Exists(dir));
        Assert.False(BHelper.CheckPathWritable(PathType.File, Path.Combine(dir, "test")));
        Assert.True(BHelper.CheckPathWritable(PathType.File, dir));
        Assert.False(File.Exists(dir));
    }


    /// <summary>
    /// An open reader permits other readers and renaming the original file.
    /// </summary>
    [Fact]
    public async Task OpenReadShared_AllowsReadersAndRename()
    {
        var path = Path.Combine(_root.FullName, "config.json");
        File.WriteAllText(path, "before");
        using var reader = new StreamReader(BHelper.OpenReadShared(path));

        Assert.Equal("before", File.ReadAllText(path));
        var original = Path.Combine(_root.FullName, "original.json");
        File.Move(path, original);
        await BHelper.WriteAllTextSharedAsync(path, "照片 📷", TestContext.Current.CancellationToken);

        Assert.Equal("before", reader.ReadToEnd());
        Assert.Equal("照片 📷", File.ReadAllText(path));
        Assert.True(File.ReadAllBytes(path).AsSpan().StartsWith(Encoding.UTF8.Preamble));
        Assert.Equal(2, Directory.GetFiles(_root.FullName).Length);
    }


    /// <summary>
    /// Staging a save must never replace or delete an unrelated sibling file.
    /// </summary>
    [Fact]
    public async Task WriteAllTextSharedAsync_PreservesExistingTempFile()
    {
        var path = Path.Combine(_root.FullName, "config.json");
        var other = $"{path}.{Environment.ProcessId}.tmp";
        File.WriteAllText(other, "keep");

        await BHelper.WriteAllTextSharedAsync(path, "saved", TestContext.Current.CancellationToken);

        Assert.Equal("saved", File.ReadAllText(path));
        Assert.Equal("keep", File.ReadAllText(other));
    }


    /// <summary>
    /// Concurrent saves leave one complete payload and no staging files.
    /// </summary>
    [Fact]
    public async Task WriteAllTextSharedAsync_SerializesCompetingWrites()
    {
        var path = Path.Combine(_root.FullName, "settings.json");
        var payloads = Enumerable.Range(1, 12).Select(i => new string((char)('a' + i), 4096 * i)).ToArray();
        var token = TestContext.Current.CancellationToken;

        await Task.WhenAll(payloads.Select(text => BHelper.WriteAllTextSharedAsync(path, text, token)));

        Assert.Contains(File.ReadAllText(path), payloads);
        Assert.Equal(path, Assert.Single(Directory.GetFiles(_root.FullName)));
    }


    /// <summary>
    /// Cancellation before a save leaves the original readable and the next writer unblocked.
    /// </summary>
    [Fact]
    public async Task WriteAllTextSharedAsync_CancellationPreservesContent()
    {
        var path = Path.Combine(_root.FullName, "settings.json");
        File.WriteAllText(path, "before");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            BHelper.WriteAllTextSharedAsync(path, "lost", new CancellationToken(true)));

        Assert.Equal("before", File.ReadAllText(path));
        await BHelper.WriteAllTextSharedAsync(path, "after", TestContext.Current.CancellationToken);
        Assert.Equal("after", File.ReadAllText(path));
    }


    /// <summary>
    /// A permanent failure propagates and releases the path for later saves.
    /// </summary>
    [Fact]
    public async Task SharedFiles_MissingPathsFailAndCanRecover()
    {
        var dir = Path.Combine(_root.FullName, "late");
        var path = Path.Combine(dir, "note");
        var token = TestContext.Current.CancellationToken;

        Assert.Throws<DirectoryNotFoundException>(() => BHelper.OpenReadShared(path));
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => BHelper.WriteAllTextSharedAsync(path, "no", token));
        Directory.CreateDirectory(dir);
        Assert.Throws<FileNotFoundException>(() => BHelper.OpenReadShared(path));

        await BHelper.WriteAllTextSharedAsync(path, "ok", token);
        Assert.Equal("ok", File.ReadAllText(path));
    }


    /// <summary>
    /// A held Windows file can block renames while still allowing the direct-write fallback.
    /// </summary>
    [Fact(Skip = "Uses Windows sharing rules.", SkipUnless = nameof(IsWindows))]
    public async Task WriteAllTextSharedAsync_FallsBackWhenRenameIsDenied()
    {
        var path = Path.Combine(_root.FullName, "settings.json");
        File.WriteAllText(path, "before");

        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            await BHelper.WriteAllTextSharedAsync(path, "after", TestContext.Current.CancellationToken);
        }

        Assert.Equal("after", File.ReadAllText(path));
        Assert.Equal(path, Assert.Single(Directory.GetFiles(_root.FullName)));
    }


    /// <summary>
    /// A lock that outlasts the retry budget preserves the previous content and releases the write gate.
    /// </summary>
    [Fact(Skip = "Uses Windows sharing rules.", SkipUnless = nameof(IsWindows))]
    public async Task WriteAllTextSharedAsync_LockedTargetPreservesOriginalAndCleansUp()
    {
        var path = Path.Combine(_root.FullName, "locked.json");
        var token = TestContext.Current.CancellationToken;
        File.WriteAllText(path, "before");

        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Assert.ThrowsAnyAsync<IOException>(() => BHelper.WriteAllTextSharedAsync(path, "blocked", token));
        }

        Assert.Equal("before", File.ReadAllText(path));
        Assert.Equal(path, Assert.Single(Directory.GetFiles(_root.FullName)));
        await BHelper.WriteAllTextSharedAsync(path, "retry", token);
        Assert.Equal("retry", File.ReadAllText(path));
    }
}

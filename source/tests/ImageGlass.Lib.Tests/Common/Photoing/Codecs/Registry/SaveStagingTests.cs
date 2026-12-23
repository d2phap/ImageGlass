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
using ImageGlass.Common.Photoing;
using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Codecs.Registry;


public sealed class SaveStagingTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("ig-staging-");
    private string Destination => Path.Combine(_directory.FullName, "original.image.PNG");

    public static bool IsWindows => OperatingSystem.IsWindows();


    /// <summary>
    /// The watcher ignores only names starting with the staging prefix.
    /// </summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData("  ", false)]
    [InlineData("photo.ig-save-x.png", false)]
    [InlineData(".ig-save-dir/photo.png", false)]
    [InlineData(".ig-save-x.png", true)]
    [InlineData("folder/.ig-save-x", true)]
    public void IsStagingFile_ChecksOnlyTheFileName(string? path, bool expected)
    {
        Assert.Equal(expected, SaveStaging.IsStagingFile(path));
    }


    /// <summary>
    /// Writers select a format from the extension and need a unique sibling for each save.
    /// </summary>
    [Theory]
    [InlineData("photo")]
    [InlineData("original.image.PNG")]
    [InlineData("folder with spaces/file.jpg")]
    public void BuildTempPath_PreservesDirectoryAndFinalExtension(string path)
    {
        var stage = SaveStaging.BuildTempPath(path);

        Assert.True(SaveStaging.IsStagingFile(stage));
        Assert.Equal(Path.GetDirectoryName(path), Path.GetDirectoryName(stage));
        var name = Path.GetFileName(stage);
        var extension = Path.GetExtension(path);
        Assert.EndsWith(extension, name);
        Assert.Matches(@"^\.ig-save-[0-9a-f]{32}$", name[..^extension.Length]);
        Assert.NotEqual(stage, SaveStaging.BuildTempPath(path));
    }


    /// <summary>
    /// Only completed writes become visible at the destination.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WriteThenPromoteAsync_PublishesCompleteOutput(bool replace)
    {
        if (replace) File.WriteAllText(Destination, "old");

        await SaveStaging.WriteThenPromoteAsync(Destination, stage =>
        {
            Assert.Equal(_directory.FullName, Path.GetDirectoryName(stage));
            Assert.True(SaveStaging.IsStagingFile(stage));
            Assert.False(File.Exists(stage));
            File.WriteAllText(stage, "new");

            if (replace) Assert.Equal("old", File.ReadAllText(Destination));
            else Assert.False(File.Exists(Destination));
            return Task.CompletedTask;
        }, TestContext.Current.CancellationToken);

        AssertOnlyOriginal("new");
    }


    /// <summary>
    /// A writer returning without usable bytes cannot replace the original.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WriteThenPromoteAsync_RejectsMissingOrEmptyOutput(bool createEmpty)
    {
        File.WriteAllText(Destination, "old");

        var error = await Assert.ThrowsAsync<IOException>(() => SaveStaging.WriteThenPromoteAsync(Destination, stage =>
        {
            if (createEmpty) File.WriteAllBytes(stage, []);
            return Task.CompletedTask;
        }, TestContext.Current.CancellationToken));

        Assert.Contains(Destination, error.Message);
        AssertOnlyOriginal("old");
    }


    /// <summary>
    /// Writer errors propagate unchanged and partial bytes are removed.
    /// </summary>
    [Fact]
    public async Task WriteThenPromoteAsync_CleansUpFailedWrite()
    {
        File.WriteAllText(Destination, "old");
        var failure = new InvalidDataException("encoder failed");

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => SaveStaging.WriteThenPromoteAsync(Destination, stage =>
        {
            File.WriteAllText(stage, "partial");
            return Task.FromException(failure);
        }, TestContext.Current.CancellationToken));

        Assert.Same(failure, error);
        AssertOnlyOriginal("old");
    }


    /// <summary>
    /// Cancellation still wins if the writer silently returns after producing some bytes.
    /// </summary>
    [Fact]
    public async Task WriteThenPromoteAsync_CancellationDiscardsPartialOutput()
    {
        File.WriteAllText(Destination, "old");
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var error = await Assert.ThrowsAsync<OperationCanceledException>(() => SaveStaging.WriteThenPromoteAsync(Destination, stage =>
        {
            File.WriteAllText(stage, "partial");
            cancel.Cancel();
            return Task.CompletedTask;
        }, cancel.Token));

        Assert.Equal(cancel.Token, error.CancellationToken);
        AssertOnlyOriginal("old");
    }


    /// <summary>
    /// A completed file remains recoverable if the destination cannot be replaced.
    /// </summary>
    [Fact]
    public async Task WriteThenPromoteAsync_FailedPromotionReportsRecoveryPath()
    {
        Directory.CreateDirectory(Destination);
        var recoveryPath = string.Empty;

        var error = await Assert.ThrowsAsync<IOException>(() => SaveStaging.WriteThenPromoteAsync(Destination, stage =>
        {
            recoveryPath = stage;
            File.WriteAllText(stage, "complete");
            return Task.CompletedTask;
        }, TestContext.Current.CancellationToken));

        Assert.True(Directory.Exists(Destination));
        Assert.Contains(recoveryPath, error.Message);
        Assert.Equal("complete", File.ReadAllText(recoveryPath));
    }


    /// <summary>
    /// Cancelling promotion leaves both complete files in place.
    /// </summary>
    [Fact]
    public async Task PromoteAsync_PreCancelledTokenKeepsBothFiles()
    {
        File.WriteAllText(Destination, "old");
        var stage = SaveStaging.BuildTempPath(Destination);
        File.WriteAllText(stage, "complete");
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => SaveStaging.PromoteAsync(stage, Destination, cancel.Token));

        Assert.Equal("old", File.ReadAllText(Destination));
        Assert.Equal("complete", File.ReadAllText(stage));
    }


    /// <summary>
    /// A mapped reader must retain the old bytes while new readers see the saved image.
    /// </summary>
    [Fact(Skip = "Requires Windows memory-mapped file semantics.", SkipUnless = nameof(IsWindows))]
    public async Task PromoteAsync_ReplacesMappedDestinationWithoutTruncatingTheView()
    {
        File.WriteAllText(Destination, "old");
        var stage = SaveStaging.BuildTempPath(Destination);
        File.WriteAllText(stage, "new");
        using var file = File.Open(Destination, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var mapping = MemoryMappedFile.CreateFromFile(file, null, 0, MemoryMappedFileAccess.Read,
            HandleInheritability.None, leaveOpen: true);
        using var view = mapping.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);

        var result = await SaveStaging.PromoteAsync(stage, Destination, TestContext.Current.CancellationToken);

        Assert.True(result.Ok, result.Error);
        Assert.Equal((byte)'o', view.ReadByte(0));
        AssertOnlyOriginal("new");
    }


    /// <summary>
    /// Windows can allow in-place writes while denying both rename and delete.
    /// </summary>
    [Fact(Skip = "Requires Windows file sharing semantics.", SkipUnless = nameof(IsWindows))]
    public async Task PromoteAsync_OverwritesInPlaceWhenDeleteSharingIsDenied()
    {
        File.WriteAllText(Destination, "old and longer");
        var stage = SaveStaging.BuildTempPath(Destination);
        File.WriteAllText(stage, "new");
        using var held = File.Open(Destination, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        var result = await SaveStaging.PromoteAsync(stage, Destination, TestContext.Current.CancellationToken);

        Assert.True(result.Ok, result.Error);
        AssertOnlyOriginal("new");
    }


    /// <summary>
    /// Only old staging files beside the destination are eligible for cleanup.
    /// </summary>
    [Fact]
    public void SweepStaleTempFiles_LeavesActiveAndUnrelatedFilesAlone()
    {
        var stale = SaveStaging.BuildTempPath(Destination);
        var recent = SaveStaging.BuildTempPath(Destination);
        var nested = Path.Combine(_directory.CreateSubdirectory("child").FullName, Path.GetFileName(stale));
        var old = DateTime.UtcNow.AddMinutes(-20);
        foreach (var path in new[] { stale, nested, Destination })
        {
            File.WriteAllText(path, "old");
            File.SetLastWriteTimeUtc(path, old);
        }
        File.WriteAllText(recent, "recent");

        SaveStaging.SweepStaleTempFiles(Destination);

        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(nested));
        Assert.True(File.Exists(Destination));
        SaveStaging.TryDelete(recent);
        SaveStaging.TryDelete(recent);
        Assert.False(File.Exists(recent));
    }


    /// <summary>
    /// Checks the destination and catches leaked staging files.
    /// </summary>
    private void AssertOnlyOriginal(string contents)
    {
        Assert.Equal(Destination, Assert.Single(Directory.GetFiles(_directory.FullName)));
        Assert.Equal(contents, File.ReadAllText(Destination));
    }


    /// <summary>
    /// Removes this test's private directory, including any recovery files.
    /// </summary>
    public void Dispose() => _directory.Delete(recursive: true);
}

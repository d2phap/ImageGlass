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
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Helpers;


public sealed class SoundTests
{
    /// <summary>
    /// Linux playback tries available backends in order with one intact file argument.
    /// </summary>
    [Fact]
    public async Task PlayLinuxSoundAsync_ProbesInPreferenceOrder()
    {
        const string path = "/tmp/with spaces/notification.wav";
        var starts = new List<ProcessStartInfo>();

        var selected = await BHelper.PlayLinuxSoundAsync(path, null, psi =>
        {
            starts.Add(psi);
            return Task.FromResult(psi.FileName == "ffplay");
        });

        Assert.Equal("ffplay", selected?.Exe);
        Assert.Equal(new[] { "paplay", "pw-play", "aplay", "ffplay" }, starts.Select(p => p.FileName));
        Assert.All(starts, psi =>
        {
            Assert.False(psi.UseShellExecute);
            Assert.True(psi.CreateNoWindow);
            Assert.Equal(path, psi.ArgumentList[^1]);
        });
        Assert.Single(starts[0].ArgumentList);
        Assert.Single(starts[1].ArgumentList);
        Assert.Equal(new[] { "-q", path }, starts[2].ArgumentList);
        Assert.Equal(new[] { "-nodisp", "-autoexit", "-loglevel", "quiet", path }, starts[3].ArgumentList);
    }


    /// <summary>
    /// A working cached player short-circuits probing and a failed one is tried only once.
    /// </summary>
    [Fact]
    public async Task PlayLinuxSoundAsync_ReusesAndInvalidatesTheCache()
    {
        var cached = await BHelper.PlayLinuxSoundAsync("one", null, psi => Task.FromResult(psi.FileName == "aplay"));
        Assert.NotNull(cached);
        var attempts = new List<string>();

        var reused = await BHelper.PlayLinuxSoundAsync("two", cached, psi =>
        {
            attempts.Add(psi.FileName);
            Assert.Equal("two", psi.ArgumentList[^1]);
            return Task.FromResult(true);
        });
        Assert.Same(cached, reused);
        Assert.Equal("aplay", Assert.Single(attempts));

        attempts.Clear();
        var unavailable = await BHelper.PlayLinuxSoundAsync("three", cached, psi =>
        {
            attempts.Add(psi.FileName);
            return Task.FromResult(false);
        });
        Assert.Null(unavailable);
        Assert.Equal(new[] { "aplay", "paplay", "pw-play", "ffplay" }, attempts);
    }


    /// <summary>
    /// Extraction happens once per cached file and recovers when the file is removed.
    /// </summary>
    [Fact]
    public void GetNotificationSoundPath_ReusesExistingFileAndRestoresMissingFile()
    {
        var root = Directory.CreateTempSubdirectory("ig-notification-");
        try
        {
            var path = Path.Combine(root.FullName, "fixture.bin");
            var source = new MemoryStream([1, 2, 3]);
            var cached = BHelper.GetNotificationSoundPath(null, () => path, () => source);

            Assert.Equal(path, cached);
            Assert.False(source.CanRead);
            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
            Assert.Equal(path, BHelper.GetNotificationSoundPath(cached,
                () => throw new InvalidOperationException(), () => throw new InvalidOperationException()));

            File.Delete(path);
            Assert.Equal(path, BHelper.GetNotificationSoundPath(cached, () => path, () => new MemoryStream([4])));
            Assert.Equal(new byte[] { 4 }, File.ReadAllBytes(path));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }


    /// <summary>
    /// A missing resource or inaccessible temporary directory must not interrupt the caller.
    /// </summary>
    [Fact]
    public void GetNotificationSoundPath_HandlesExtractionFailures()
    {
        Assert.Null(BHelper.GetNotificationSoundPath(null, () => throw new UnauthorizedAccessException(),
            () => new MemoryStream()));
        Assert.Null(BHelper.GetNotificationSoundPath(null, () => "missing", () => throw new FileNotFoundException()));
    }
}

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
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Helpers;


public sealed class ProcessHelperTests
{
    /// <summary>
    /// The legacy string format quotes file paths only for executable commands.
    /// </summary>
    [Fact]
    public void BuildExeArgs_TrimsAndExpandsEachMacro()
    {
        const string file = "my photo.jpg";
        Assert.Equal(("viewer", "\"my photo.jpg\" /ref=\"my photo.jpg\""),
            BHelper.BuildExeArgs(" viewer ", "<file> /ref=<file>", file));
        Assert.Equal(("photos:", "open?path=my photo.jpg"),
            BHelper.BuildExeArgs(" photos: ", "open?path=<file>", file));
    }


    /// <summary>
    /// Quoted parts, adjacent fragments, and explicit empty arguments each keep their boundaries.
    /// </summary>
    [Theory]
    [InlineData(null, new string[0])]
    [InlineData("", new string[0])]
    [InlineData("  \t ", new string[0])]
    [InlineData("one\t two \nthree", new[] { "one", "two", "three" })]
    [InlineData("\"\" \"a b\" \"\"", new[] { "", "a b", "" })]
    [InlineData("--name=\"hello world\"tail", new[] { "--name=hello worldtail" })]
    [InlineData("\"C:\\Program Files\\Tool\" /x", new[] { "C:\\Program Files\\Tool", "/x" })]
    [InlineData("<file> \"<file>\"", new[] { "", "" })]
    public void BuildArgumentList_TokenizesBeforeExpansion(string? template, string[] expected)
    {
        Assert.Equal(expected, BHelper.BuildArgumentList(template, ""));
    }


    /// <summary>
    /// File names containing quotes and option-like text cannot introduce extra arguments.
    /// </summary>
    [Fact]
    public void BuildExeArgList_PreservesFileAsOneArgument()
    {
        const string file = "a \"quoted\" --other <file>.jpg";
        var (exe, args) = BHelper.BuildExeArgList("  viewer  ", "--open \"<file>\" --copy=<file>", file);

        Assert.Equal("viewer", exe);
        Assert.Equal(new[] { "--open", file, "--copy=" + file }, args);
        Assert.Empty(BHelper.BuildExeArgList("viewer", null).Args);
    }


    /// <summary>
    /// Protocol handlers receive the entire expanded tail, including spaces.
    /// </summary>
    [Fact]
    public void BuildExeArgList_PreservesProtocolTail()
    {
        var (exe, args) = BHelper.BuildExeArgList(" photos: ", "open?file=<file>&title=two words", "my photo.png");

        Assert.Equal("photos:", exe);
        Assert.Equal("open?file=my photo.png&title=two words", Assert.Single(args));
        Assert.Empty(BHelper.BuildExeArgList("photos:", null).Args);
    }


    /// <summary>
    /// Flatpak host launch translates only the executable and removes the sandbox working directory.
    /// </summary>
    [Fact]
    public void ConfigureFlatpakHostSpawn_WrapsOnceAndKeepsArguments()
    {
        var psi = new ProcessStartInfo("/app/bin/viewer") { WorkingDirectory = "/app" };
        psi.ArgumentList.Add("--open");
        psi.ArgumentList.Add("one file");
        psi.ArgumentList.Add("");

        BHelper.ConfigureFlatpakHostSpawn(psi, path => path.Replace("/app", "/host"));
        BHelper.ConfigureFlatpakHostSpawn(psi, _ => throw new InvalidOperationException());

        Assert.Equal("flatpak-spawn", psi.FileName);
        Assert.Empty(psi.WorkingDirectory);
        Assert.Equal(new[] { "--host", "/host/bin/viewer", "--open", "one file", "" }, psi.ArgumentList);
    }


    /// <summary>
    /// A shell command, an empty path or an existing wrapper is left alone.
    /// </summary>
    [Theory]
    [InlineData("viewer", true)]
    [InlineData("", false)]
    [InlineData("flatpak-spawn", false)]
    public void ApplyFlatpakHostSpawn_SkipsUnsupportedLaunches(string path, bool shell)
    {
        var psi = new ProcessStartInfo(path) { WorkingDirectory = "start", UseShellExecute = shell };
        BHelper.ApplyFlatpakHostSpawn(psi);
        BHelper.ConfigureFlatpakHostSpawn(psi, _ => throw new InvalidOperationException());
        Assert.Equal(path, psi.FileName);
        Assert.Equal("start", psi.WorkingDirectory);
        Assert.Empty(psi.ArgumentList);
    }


    /// <summary>
    /// Normal shell launches keep each argument separate and do not request elevation.
    /// </summary>
    [Fact]
    public void ConfigureExeStart_DistinguishesDirectAndProtocolCommands()
    {
        var normal = new ProcessStartInfo();
        BHelper.ConfigureExeStart(normal, "viewer", ["my file", ""], false, OSType.Windows);
        Assert.True(normal.UseShellExecute);
        Assert.Equal("viewer", normal.FileName);
        Assert.Empty(normal.Verb);
        Assert.Equal(new[] { "my file", "" }, normal.ArgumentList);

        var protocol = new ProcessStartInfo();
        BHelper.ConfigureExeStart(protocol, "photos:", ["open?", "id=1"], true, OSType.Linux);
        Assert.True(protocol.UseShellExecute);
        Assert.Equal("photos:open?id=1", protocol.FileName);
        Assert.Empty(protocol.ArgumentList);
        Assert.Empty(protocol.Verb);
    }


    /// <summary>
    /// Elevated launches use platform-specific verbs or wrappers.
    /// </summary>
    [Fact]
    public void ConfigureExeStart_PreservesArgumentsAcrossElevation()
    {
        var windows = new ProcessStartInfo();
        BHelper.ConfigureExeStart(windows, "my viewer", ["my file"], true, OSType.Windows);
        Assert.True(windows.UseShellExecute);
        Assert.Equal("my viewer", windows.FileName);
        Assert.Equal("runas", windows.Verb);
        Assert.Equal("my file", Assert.Single(windows.ArgumentList));

        var linux = new ProcessStartInfo();
        BHelper.ConfigureExeStart(linux, "my viewer", ["my file"], true, OSType.Linux);
        Assert.False(linux.UseShellExecute);
        Assert.Equal("pkexec", linux.FileName);
        Assert.Equal(new[] { "my viewer", "my file" }, linux.ArgumentList);

        var mac = new ProcessStartInfo();
        BHelper.ConfigureExeStart(mac, "/my viewer", ["O'Brien", "a\"b", @"c\d"], true, OSType.Mac);
        Assert.False(mac.UseShellExecute);
        Assert.Equal("osascript", mac.FileName);
        Assert.Equal(new[]
        {
            "-e",
            """do shell script "'/my viewer' 'O'\\''Brien' 'a\"b' 'c\\d'" with administrator privileges""",
        }, mac.ArgumentList);
    }


    /// <summary>
    /// Only an explicit admin request retries, and only once.
    /// </summary>
    [Theory]
    [InlineData(IgExitCode.Done, IgExitCode.Error, IgExitCode.Done, false)]
    [InlineData(IgExitCode.Error_FileNotFound, IgExitCode.Done, IgExitCode.Error_FileNotFound, false)]
    [InlineData(IgExitCode.AdminRequired, IgExitCode.Done, IgExitCode.Done, true)]
    [InlineData(IgExitCode.AdminRequired, IgExitCode.AdminRequired, IgExitCode.AdminRequired, true)]
    public async Task RunWithElevationRetryAsync_HandlesExitCodes(IgExitCode first, IgExitCode second,
        IgExitCode expected, bool retry)
    {
        var attempts = new List<bool>();
        var result = await BHelper.RunWithElevationRetryAsync(admin =>
        {
            attempts.Add(admin);
            return Task.FromResult((int)(admin ? second : first));
        });

        Assert.Equal(expected, result);
        Assert.Equal(retry ? new[] { false, true } : new[] { false }, attempts);
    }


    /// <summary>
    /// Invalid requests and launch failures map to error codes without showing dialogs.
    /// </summary>
    [Fact]
    public async Task RunExeCmd_HandlesFailedLaunches()
    {
        Assert.Equal((int)IgExitCode.Error, await BHelper.RunExeAsync(""));
        Assert.Equal(IgExitCode.Error, await BHelper.RunExeCmd("  "));
        Assert.Equal(IgExitCode.Error, await BHelper.RunWithElevationRetryAsync(_ => throw new Win32Exception()));
    }


    /// <summary>
    /// A missing executable propagates only from the fire-and-forget helper.
    /// </summary>
    [Fact]
    public void RunProcess_MissingExecutableHandlesFailure()
    {
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".exe");
        Assert.Throws<Win32Exception>(() => BHelper.RunProcess(missing, ""));
        Assert.Empty(BHelper.RunProcessAndReadOutput(missing, ""));
    }


    /// <summary>
    /// A local noninteractive command returns its complete standard output.
    /// </summary>
    [Fact]
    public void RunProcessAndReadOutput_CapturesStandardOutput()
    {
        var output = OperatingSystem.IsWindows()
            ? BHelper.RunProcessAndReadOutput(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c echo ImageGlass")
            : BHelper.RunProcessAndReadOutput("/bin/echo", "ImageGlass");
        Assert.Equal("ImageGlass" + Environment.NewLine, output);
    }


    /// <summary>
    /// Both synchronous bridges wait through asynchronous work and preserve the caller's cultures.
    /// </summary>
    [Fact]
    public void RunSync_WaitsAndPreservesCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        var previousUi = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
            var cultures = BHelper.RunSync(async () =>
            {
                await Task.Yield();
                return (CultureInfo.CurrentCulture.Name, CultureInfo.CurrentUICulture.Name);
            });
            Assert.Equal(("fr-FR", "vi-VN"), cultures);

            var completed = false;
            BHelper.RunSync(async () =>
            {
                await Task.Yield();
                completed = true;
            });
            Assert.True(completed);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
            CultureInfo.CurrentUICulture = previousUi;
        }
    }


    /// <summary>
    /// Exceptions pass through without AggregateException wrapping.
    /// </summary>
    [Fact]
    public void RunSync_PropagatesOriginalException()
    {
        var error = new InvalidOperationException("failed");
        Assert.Same(error, Assert.Throws<InvalidOperationException>(() => BHelper.RunSync(() => Task.FromException(error))));
        Assert.Same(error, Assert.Throws<InvalidOperationException>(() => BHelper.RunSync<int>(() => Task.FromException<int>(error))));
    }


    /// <summary>
    /// A process never visits itself and every enumerated handle is disposed.
    /// </summary>
    [Fact]
    public void VisitOtherInstances_ExcludesCurrentProcess()
    {
        var current = Process.GetCurrentProcess();
        var visited = false;

        Assert.False(BHelper.VisitOtherInstances([current], Environment.ProcessId, _ => visited = true));
        Assert.False(visited);
        Assert.ThrowsAny<InvalidOperationException>(() => current.Id);
        Assert.False(BHelper.VisitOtherInstances([], Environment.ProcessId, null));
    }


    /// <summary>
    /// An unavailable instance cannot prevent processing later entries.
    /// </summary>
    [Fact]
    public void VisitOtherInstances_ContinuesAfterFailureAndReleasesHandles()
    {
        var processes = new[] { Process.GetCurrentProcess(), Process.GetCurrentProcess() };
        var visited = new List<Process>();

        var found = BHelper.VisitOtherInstances(processes, -1, process =>
        {
            visited.Add(process);
            if (visited.Count == 1) throw new InvalidOperationException();
        });

        Assert.True(found);
        Assert.Equal(processes, visited);
        Assert.All(processes, process => Assert.ThrowsAny<InvalidOperationException>(() => process.Id));
        Assert.True(BHelper.VisitOtherInstances([Process.GetCurrentProcess()], -1, null));
    }


    /// <summary>
    /// The old instance releases its lock before starting the replacement.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RestartApp_ReleasesInstanceBeforeRelaunch(bool suppressQuickSetup)
    {
        var steps = new List<string>();

        BHelper.RestartApp(suppressQuickSetup, () => steps.Add("release"), (path, args) =>
        {
            steps.Add("launch");
            Assert.Equal(BHelper.AppRelaunchPath, path);
            Assert.Equal(suppressQuickSetup ? new[] { "--ig-no-quick-setup" } : Array.Empty<string>(), args);
        }, () => steps.Add("shutdown"));

        Assert.Equal(new[] { "release", "launch", "shutdown" }, steps);
    }
}

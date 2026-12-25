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
using System.IO;
using System.Linq;
using System.Web;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Helpers;


public sealed partial class PathTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ig-path-");


    /// <summary>
    /// Clean up the isolated file tree.
    /// </summary>
    public void Dispose() => _root.Delete(recursive: true);


    /// <summary>
    /// Create a real file, including any nested parent folders.
    /// </summary>
    private string AddFile(string relativePath, string content = "")
    {
        var path = Path.GetFullPath(relativePath, _root.FullName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }


    /// <summary>
    /// Only recognized top-level folders are created automatically.
    /// </summary>
    [Fact]
    public void GetConfigDir_CreatesOnlyBuiltInFolders()
    {
        var root = Path.Combine(_root.FullName, "profile");
        Assert.Equal(root, BHelper.GetConfigDir(root));
        Assert.True(Directory.Exists(root));

        foreach (var dir in new[] { Dir.Themes, Dir.ExtIcons, Dir.Language, Dir.Plugins, Dir.Cache,
            Dir.Temporary, Dir.Logs, Dir.Transitions })
        {
            var path = BHelper.GetConfigDir(root, dir, "nested", "file.json");
            Assert.Equal(Path.Combine(root, dir, "nested", "file.json"), path);
            Assert.True(Directory.Exists(Path.Combine(root, dir)));
            Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
        }

        Assert.Equal(Path.Combine(root, "custom", "image"), BHelper.GetConfigDir(root, "custom", "image"));
        Assert.False(Directory.Exists(Path.Combine(root, "custom")));
    }


    /// <summary>
    /// Path lookup still works when creating the config directory fails.
    /// </summary>
    [Fact]
    public void GetConfigDir_ReturnsPathWhenDirectoryIsBlocked()
    {
        var blocked = AddFile("blocked", "keep");
        Assert.Equal(Path.Combine(blocked, Dir.Cache), BHelper.GetConfigDir(blocked, Dir.Cache));
        Assert.Equal("keep", File.ReadAllText(blocked));
    }


    /// <summary>
    /// Flatpak paths translate only at whole directory boundaries.
    /// </summary>
    [Fact]
    public void ParseAppDirMount_RoundTripsHostAndSandboxPaths()
    {
        var mount = BHelper.ParseAppDirMount(["[Instance]", "runtime-path=/other", "app-path= /host/files/// "]);
        Assert.NotNull(mount);
        var (mounted, real) = mount.Value;
        Assert.Equal("/app", mounted);
        Assert.Equal("/host/files", real);
        Assert.Equal(real, BHelper.ToHostPath("/app", mount));
        Assert.Equal("/host/files/bin/ig", BHelper.ToHostPath("/app/bin/ig", mount));
        Assert.Equal("/app/bin/ig", BHelper.ToProcessPath("/host/files/bin/ig", mount));
        Assert.Equal("/appdata", BHelper.ToHostPath("/appdata", mount));
        Assert.Equal("/APP", BHelper.ToHostPath("/APP", mount));
        Assert.Null(BHelper.ParseAppDirMount(["runtime-path=/other"]));
        Assert.Null(BHelper.ParseAppDirMount(["app-path= /"]));
        Assert.Empty(BHelper.GetRealPlatformPath(null));
        Assert.Equal("/app/file", BHelper.ToHostPath("/app/file", null));
        Assert.Equal("/host/file", BHelper.ToProcessPath("/host/file", null));
    }


    /// <summary>
    /// Lookup distinguishes a real file, a directory and an unknown location.
    /// </summary>
    [Fact]
    public void CheckPath_HandlesMissingAndInvalidInputs()
    {
        Assert.Equal(PathType.File, BHelper.CheckPath(AddFile("photo.jpg")));
        Assert.Equal(PathType.Dir, BHelper.CheckPath(_root.FullName));
        Assert.Equal(PathType.Unknown, BHelper.CheckPath(Path.Combine(_root.FullName, "missing")));
        Assert.Equal(PathType.Unknown, BHelper.CheckPath("\0"));
        Assert.Equal(PathType.Unknown, BHelper.CheckPath(" "));
        Assert.Equal(PathType.Unknown, BHelper.CheckPath(null));
        Assert.False(BHelper.CheckPathWritable(PathType.Unknown, _root.FullName));
    }


    /// <summary>
    /// Lexical containment rejects sibling prefixes and traversal out of the root.
    /// </summary>
    [Fact]
    public void IsPathContainedIn_NormalizesAndChecksWholeSegments()
    {
        var root = Path.Combine(_root.FullName, "album");
        Assert.True(BHelper.IsPathContainedIn(root, root + Path.DirectorySeparatorChar));
        Assert.True(BHelper.IsPathContainedIn(Path.Combine(root, ".", "a", "..", "b"), root));
        Assert.False(BHelper.IsPathContainedIn(root + "-copy", root));
        Assert.False(BHelper.IsPathContainedIn(Path.Combine(root, "..", "other"), root));
        Assert.Equal(!OperatingSystem.IsLinux(), BHelper.IsPathContainedIn(root.ToUpperInvariant(), root));
        Assert.False(BHelper.IsPathContainedIn(null, root));
        Assert.False(BHelper.IsPathContainedIn(root, ""));
        Assert.False(BHelper.IsPathContainedIn("\0", root));
        Assert.False(BHelper.IsPathContainedIn(root, "\0"));
    }


    /// <summary>
    /// A selection can include a directory, duplicate files and missing entries.
    /// </summary>
    [Fact]
    public void GetDistinctDirsFromPaths_ReturnsEachDirectoryAndFileOnce()
    {
        var file = AddFile("one/a.jpg");
        var other = AddFile("one/b.jpg");
        var folder = _root.CreateSubdirectory("two").FullName;
        var (dirs, files) = BHelper.GetDistinctDirsFromPaths(
            [file, file, other, folder, folder, Path.Combine(folder, "missing")]);

        Assert.Equal(new[] { Path.GetDirectoryName(file), folder }.Order(), dirs.Order());
        Assert.Equal(new[] { file, other }.Order(), files.Order());
        var empty = BHelper.GetDistinctDirsFromPaths([]);
        Assert.Empty(empty.DirPaths);
        Assert.Empty(empty.FilePaths);
    }


    /// <summary>
    /// Shortcuts can resolve to a folder or a file, or point to an unavailable target.
    /// </summary>
    [Fact]
    public void GetDistinctDirsFromPaths_DeduplicatesResolvedTargets()
    {
        var file = AddFile("one/file.png");
        var folder = _root.CreateSubdirectory("two").FullName;
        var links = new Dictionary<string, string?>
        {
            [AddFile("file.LNK")] = file,
            [AddFile("folder.lnk")] = folder,
            [AddFile("broken.lnk")] = Path.Combine(folder, "missing"),
            [AddFile("empty.lnk")] = null,
        };

        var (dirs, files) = BHelper.GetDistinctDirsFromPaths(links.Keys.Append(file), path => links[path]);

        Assert.Equal(new[] { Path.GetDirectoryName(file), folder }.Order(), dirs.Order());
        Assert.Equal(file, Assert.Single(files));
    }


    /// <summary>
    /// Protocol decoding precedes unquoting and shortcut resolution.
    /// </summary>
    [Theory]
    [InlineData("\"my photo.LNK\"")]
    [InlineData("imageglass:%22my%20photo.LNK%22")]
    [InlineData("IMAGEGLASS:my%20photo%2Elnk")]
    public void ResolvePath_ResolvesDecodedShortcut(string input)
    {
        var target = AddFile("target.jpg");

        var actual = BHelper.ResolvePath(input, OSType.Windows, path =>
        {
            Assert.Equal("my photo.lnk", path, ignoreCase: true);
            return target;
        });

        Assert.Equal(target, actual);
    }


    /// <summary>
    /// A bare command may only resolve through a separate, absolute PATH directory.
    /// </summary>
    [Theory]
    [InlineData("exifglass")]
    [InlineData("exifglass.exe")]
    public void FindWindowsCommand_SkipsImplicitAndRelativeLocations(string name)
    {
        var current = Path.GetDirectoryName(AddFile("photos/exifglass.exe"))!;
        var app = Path.GetDirectoryName(AddFile("app/exifglass.exe"))!;
        var expected = AddFile("program files/exifglass.exe");
        var paths = string.Join(Path.PathSeparator, "", ".", "photos", Path.Combine(current, "."), app + Path.DirectorySeparatorChar);

        Assert.Throws<FileNotFoundException>(() => BHelper.FindWindowsCommand(name, paths, current, app));
        paths += $"{Path.PathSeparator}\"{Path.GetDirectoryName(expected)}\"";
        Assert.Equal(expected, BHelper.FindWindowsCommand(name, paths, current, app));
    }


    /// <summary>
    /// Shell registrations must point to existing absolute paths.
    /// </summary>
    [Fact]
    public void FindWindowsCommand_OnlyAcceptsInstalledEditors()
    {
        var editor = AddFile("apps/editor.exe");
        var root = _root.FullName;
        Assert.Equal(editor, BHelper.FindWindowsCommand("editor", "", root, root,
            name => name == "editor.exe" ? editor : null));
        Assert.Throws<FileNotFoundException>(() =>
            BHelper.FindWindowsCommand("editor", "", root, root, _ => "editor.exe"));
        Assert.Throws<FileNotFoundException>(() =>
            BHelper.FindWindowsCommand("editor", "", root, root, _ => Path.Combine(root, "missing.exe")));
    }


    /// <summary>
    /// The command lookup accepts a filename only, even when a relative target exists.
    /// </summary>
    [Theory]
    [InlineData("../viewer.exe")]
    [InlineData("viewer.")]
    [InlineData("viewer ")]
    public void FindWindowsCommand_RejectsAmbiguousNames(string name)
    {
        var viewer = AddFile("viewer.exe");
        var bin = _root.CreateSubdirectory("bin").FullName;
        Assert.Throws<FileNotFoundException>(() =>
            BHelper.FindWindowsCommand(name, bin, _root.FullName, _root.FullName, _ => viewer));
    }


    /// <summary>
    /// Editing apps can use an environment variable as the root of a quoted or unquoted path.
    /// </summary>
    [Theory]
    [InlineData(@"%APPDATA%\app\app.exe")]
    [InlineData(@"""%APPDATA%\app\app.exe""")]
    public void ResolveExecutablePath_ExpandsEditingAppPath(string executable)
    {
        if (!OperatingSystem.IsWindows()) return;

        var expected = Path.Combine(Environment.GetEnvironmentVariable("APPDATA")!, "app", "app.exe");
        var resolved = BHelper.ResolveExecutablePath(executable, useShellExecute: true);
        var command = BHelper.BuildExeArgList(resolved, "<file>", @"C:\My Photos\photo.png");
        Assert.Equal(expected, command.Executable);
        Assert.Equal(@"C:\My Photos\photo.png", Assert.Single(command.Args));
    }


    /// <summary>
    /// Explicit tool locations and app protocols do not depend on command lookup.
    /// </summary>
    [Fact]
    public void ResolveExecutablePath_PreservesConfiguredLocations()
    {
        var path = AddFile("tools/exifglass.exe");
        Assert.Equal(path, BHelper.ResolveExecutablePath($"\"{path}\""));
        Assert.Equal("ms-settings:", BHelper.ResolveExecutablePath("ms-settings:"));

        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "tools", "editor.exe"),
            BHelper.ResolveExecutablePath(@"tools\editor.exe"));
        Assert.Equal(Path.Combine(Environment.GetEnvironmentVariable("TEMP")!, "editor.exe"),
            BHelper.ResolveExecutablePath(@"%TEMP%\editor.exe"));
        Assert.Equal("ms-settings:display", BHelper.ResolveExecutablePath("ms-settings:display", useShellExecute: true));
        const string url = "https://example.org/album";
        Assert.Equal(url, BHelper.ResolveExecutablePath(url, useShellExecute: true));
        Assert.Throws<FileNotFoundException>(() =>
            BHelper.ResolveExecutablePath($"ig-unknown-{Guid.NewGuid():N}", useShellExecute: true));
    }


    /// <summary>
    /// Existing literal names take priority over environment-variable expansion.
    /// </summary>
    [Fact]
    public void ResolvePath_PreservesLiteralNamesAndExpandsMissingOnes()
    {
        var variable = OperatingSystem.IsWindows() ? "TEMP" : "HOME";
        var token = $"%{variable}%";
        var literal = AddFile($"{token} 100%.png");

        Assert.Equal(literal, BHelper.ResolvePath(literal));
        var quoted = Uri.EscapeDataString($"\"{literal}\"");
        Assert.Equal(literal, BHelper.ResolvePath($"imageglass:{quoted}"));
        Assert.Equal(Environment.GetEnvironmentVariable(variable), BHelper.ResolvePath(token));
        Assert.Equal(Path.GetFullPath("."), BHelper.ResolvePath("."));
        Assert.Equal("missing-command-ig", BHelper.ResolvePath("missing-command-ig"));
        Assert.Equal("broken.lnk", BHelper.ResolvePath("broken.lnk", OSType.Windows, _ => null));
        Assert.Empty(BHelper.ResolvePath(null));
        Assert.Empty(BHelper.ResolvePath(""));
    }


    /// <summary>
    /// macOS bundles honor the declared executable before falling back to the folder name.
    /// </summary>
    [Fact]
    public void ResolvePath_MacBundleHandlesMetadataAndMissingExecutables()
    {
        var app = _root.CreateSubdirectory("Example.app").FullName;
        var plist = AddFile("Example.app/Contents/Info.plist",
            "<plist><dict><key>CFBundleExecutable</key><string> Viewer </string></dict></plist>");
        var executable = AddFile("Example.app/Contents/MacOS/Viewer");

        Assert.Equal(executable, BHelper.ResolvePath(app, OSType.Mac, _ => null));
        Assert.Equal(app, BHelper.ResolvePath(app, OSType.Windows, _ => null));
        File.WriteAllText(plist, "<broken");
        Assert.Equal(app, BHelper.ResolvePath(app, OSType.Mac, _ => null));
        var fallback = AddFile("Example.app/Contents/MacOS/Example");
        Assert.Equal(fallback, BHelper.ResolvePath(app, OSType.Mac, _ => null));
        File.Delete(plist);
        Assert.Equal(fallback, BHelper.ResolvePath(app, OSType.Mac, _ => null));
    }


    /// <summary>
    /// Configuration overrides quote values including whitespace and skip nulls.
    /// </summary>
    [Fact]
    public void BuildConfigCmdLine_QuotesValues()
    {
        Assert.Equal("-p:Language=\"My language\"", BHelper.BuildConfigCmdLine("Language", "My language"));
        Assert.Equal("-p:Enabled=\"False\"", BHelper.BuildConfigCmdLine("Enabled", false));
        Assert.Empty(BHelper.BuildConfigCmdLine("Language", null));
    }


    /// <summary>
    /// Campaigns replace stale tags and preserve the original query and fragment.
    /// </summary>
    [Theory]
    [InlineData("https://imageglass.org")]
    [InlineData("http://Docs.ImageGlass.org")]
    public void BuildLaunchUri_TagsImageGlassWebLinks(string origin)
    {
        var uri = BHelper.BuildLaunchUri($"{origin}/help?lang=vi&utm_source=old#photos", "help & tips", () => "10.1");

        Assert.NotNull(uri);
        var query = HttpUtility.ParseQueryString(uri.Query);
        Assert.Equal("/help", uri.AbsolutePath);
        Assert.Equal("#photos", uri.Fragment);
        Assert.Equal("vi", query["lang"]);
        Assert.Equal("app_10.1", query["utm_source"]);
        Assert.Equal("app_click", query["utm_medium"]);
        Assert.Equal("help & tips", query["utm_campaign"]);
    }


    /// <summary>
    /// External sites and deep links must never receive the app version or campaign.
    /// </summary>
    [Theory]
    [InlineData("https://github.com/ImageGlass?x=1")]
    [InlineData("https://notimageglass.org/")]
    [InlineData("https://imageglass.org.example.com/")]
    [InlineData("ms-settings:defaultapps?registeredAppMachine=ImageGlass")]
    [InlineData("mailto:example@imageglass.org?subject=Help")]
    [InlineData("custom://imageglass.org/open?file=a%20b")]
    public void BuildLaunchUri_LeavesOtherLinksUntouched(string url)
    {
        var uri = BHelper.BuildLaunchUri(url, "campaign", () => throw new InvalidOperationException());
        Assert.Equal(url, uri?.OriginalString);
    }


    /// <summary>
    /// Only absolute URLs can be submitted to the platform launcher.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("relative/url")]
    public void BuildLaunchUri_RejectsInvalidUrls(string? text)
    {
        Assert.Null(BHelper.BuildLaunchUri(text, "test", () => "10"));
    }


    /// <summary>
    /// The shell controls recycling and the filesystem fallback handles missing files quietly.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DeleteFile_UsesTheShellWhenAvailable(bool recycle)
    {
        var file = AddFile("picture.jpg");
        var requests = new List<(string Path, bool Recycle)>();

        BHelper.DeleteFile(file, recycle, (path, useBin) => requests.Add((path, useBin)));

        Assert.Equal((file, recycle), Assert.Single(requests));
        Assert.True(File.Exists(file));
        BHelper.DeleteFile(file, recycle, null);
        Assert.False(File.Exists(file));
        BHelper.DeleteFile(file, recycle, null);
        BHelper.DeleteFile(_root.FullName, recycle, null);
        Assert.True(Directory.Exists(_root.FullName));
    }


    /// <summary>
    /// Streaming selections must be enumerated only once.
    /// </summary>
    [Fact]
    public void GetDistinctDirsFromPaths_ConsumesEachEntryOnce()
    {
        var file = AddFile("photo.jpg");
        var reads = 0;
        var input = new[] { file }.Where(_ =>
        {
            reads++;
            return true;
        });

        var selection = BHelper.GetDistinctDirsFromPaths(input);

        Assert.Equal(file, Assert.Single(selection.FilePaths));
        Assert.Equal(1, reads);
    }
}

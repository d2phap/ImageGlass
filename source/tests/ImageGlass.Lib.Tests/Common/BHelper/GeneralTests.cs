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
using Avalonia;
using ImageGlass.Common;
using ImageGlass.Common.Types;
using System;
using System.Linq;
using System.Runtime.InteropServices;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Helpers;


public sealed class GeneralTests
{
    /// <summary>
    /// Platform tokens describe the host used by the launcher and package selector.
    /// </summary>
    [Fact]
    public void PlatformProperties_MatchHostAndRelaunchTarget()
    {
        var os = OperatingSystem.IsWindows() ? OSType.Windows
            : OperatingSystem.IsMacOS() ? OSType.Mac
            : OperatingSystem.IsLinux() ? OSType.Linux : OSType.Unknown;
        var arch = RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
        var appImage = Environment.GetEnvironmentVariable("APPIMAGE");

        Assert.Equal(os, BHelper.OS);
        Assert.Equal(arch is "arm64" or "x64" or "x86" ? arch : "other", BHelper.ArchToken);
        Assert.Equal(OperatingSystem.IsWindowsVersionAtLeast(10) && !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000),
            BHelper.IsWindows10);
        Assert.Equal(Environment.ProcessPath, BHelper.AppExePath);
        Assert.Equal(string.IsNullOrEmpty(appImage) ? Environment.ProcessPath : appImage, BHelper.AppRelaunchPath);
        Assert.Equal(os == OSType.Linux && !string.IsNullOrEmpty(appImage), BHelper.IsAppImage);
        Assert.Equal(os == OSType.Linux && System.IO.File.Exists("/.flatpak-info"), BHelper.IsFlatpakSandbox);
    }


    /// <summary>
    /// A wrapped range contains each neighbor once and honors center exclusion even on small lists.
    /// </summary>
    [Theory]
    [InlineData(0, 2, 10, true, new[] { 0, 1, 2, 8, 9 })]
    [InlineData(4, 1, 5, false, new[] { 0, 3 })]
    [InlineData(2, 2, 4, false, new[] { 0, 1, 3 })]
    [InlineData(0, 5, 3, false, new[] { 1, 2 })]
    [InlineData(0, 2, 1, true, new[] { 0 })]
    [InlineData(0, 2, 1, false, new int[0])]
    [InlineData(1, 0, 2, true, new[] { 1 })]
    [InlineData(1, 0, 2, false, new int[0])]
    [InlineData(-1, 2, 4, true, new int[0])]
    [InlineData(4, 2, 4, true, new int[0])]
    [InlineData(0, 1, 0, true, new int[0])]
    public void GenerateWrappedIndexes_RespectsBounds(int center, uint range, uint count, bool include, int[] expected)
    {
        var indexes = BHelper.GenerateWrappedIndexes(center, range, count, include);

        Assert.Equal(expected, indexes.Order());
    }


    /// <summary>
    /// Looping and clamping diverge only beyond the list ends.
    /// </summary>
    [Theory]
    [InlineData(7, 0, 0, 0)]
    [InlineData(0, 1, 0, 0)]
    [InlineData(-11, 5, 4, 0)]
    [InlineData(-5, 5, 0, 0)]
    [InlineData(3, 5, 3, 3)]
    [InlineData(5, 5, 0, 4)]
    [InlineData(11, 5, 1, 4)]
    [InlineData(int.MinValue, 5, 2, 0)]
    [InlineData(int.MaxValue, 5, 2, 4)]
    public void ComputeIndexInRange_WrapsOrClamps(int index, uint count, int wrapped, int clamped)
    {
        Assert.Equal(wrapped, BHelper.ComputeIndexInRange(index, count, true));
        Assert.Equal(clamped, BHelper.ComputeIndexInRange(index, count, false));
    }


    /// <summary>
    /// Scale the longer edge while keeping the aspect ratio.
    /// </summary>
    [Theory]
    [InlineData(400, 200, 100, 50)]
    [InlineData(20, 40, 50, 100)]
    [InlineData(50, 50, 100, 100)]
    [InlineData(0, 0, 0, 0)]
    public void ResizeRatio_PreservesProportions(double width, double height, double expectedWidth, double expectedHeight)
    {
        Assert.Equal(new Size(expectedWidth, expectedHeight), BHelper.ResizeRatio(new Size(width, height), 100));
    }


    /// <summary>
    /// Unrecognized values remain distinct from false.
    /// </summary>
    [Theory]
    [InlineData("True", true)]
    [InlineData("fAlSe", false)]
    [InlineData("0", null)]
    [InlineData(" true ", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ConvertStringToBool_RecognizesOnlyBooleanNames(string? text, bool? expected)
    {
        Assert.Equal(expected, BHelper.ConvertStringToBool(text));
    }


    /// <summary>
    /// A huge range stops once every eligible neighbor is present.
    /// </summary>
    [Fact]
    public void GenerateWrappedIndexes_CapsTheRangeAtOneCycle()
    {
        Assert.Equal(new[] { 0, 2 }, BHelper.GenerateWrappedIndexes(1, uint.MaxValue, 3, false).Order());
        Assert.Equal(new[] { 0, 1, int.MaxValue - 3, int.MaxValue - 2 },
            BHelper.GenerateWrappedIndexes(int.MaxValue - 1, 2, int.MaxValue, false).Order());
    }


    /// <summary>
    /// Crash reports retain nested exceptions while the in-app summary separates diagnostics.
    /// </summary>
    [Fact]
    public void ErrorDetails_IncludeVersionSourceAndOriginalException()
    {
        var error = new InvalidOperationException("decode failed", new FormatException("bad header")) { Source = "Codec" };

        var report = BHelper.FormatExceptionDetails(error, "10.1.2");
        var (info, details) = BHelper.FormatInAppError(error, "10.1.2");

        Assert.Contains(BHelper.AppDisplayName + " v10.1.2", report);
        Assert.Contains(Environment.Version.ToString(), report);
        Assert.Contains(error.ToString(), report);
        Assert.Contains(BHelper.AppDisplayName + " 10.1.2", info);
        Assert.Contains(BHelper.OS.ToString(), info);
        Assert.DoesNotContain(error.Message, info);
        Assert.Contains("Codec ▶ System.InvalidOperationException ▶ decode failed", details);
    }


    /// Every frame gets its own marker regardless of the source platform.
    [Fact]
    public void FormatInAppError_HandlesMixedStackTraceLineEndings()
    {
        var (_, details) = BHelper.FormatInAppError(new MixedLineEndingException(), "10");
        Assert.Contains("▶first\r\n▶second\r\n▶third", details);
    }


    private sealed class MixedLineEndingException : Exception
    {
        public override string StackTrace => "first\nsecond\r\nthird";
    }
}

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
using ImageGlass.Win32.Common.ServiceProviders;
using System;
using System.IO;
using Xunit;

namespace ImageGlass.Win32.Tests.Common.ServiceProviders;


public class Win32ShellProviderTests
{
    /// <summary>
    /// Explorer and Paint use the known folders for the running version of Windows.
    /// </summary>
    [Fact]
    public void ShellApplications_UseKnownFolders()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var paint = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)
            ? Path.Combine(local, @"Microsoft\WindowsApps\mspaint.exe")
            : Path.Combine(Environment.SystemDirectory, "mspaint.exe");

        Assert.Equal(Path.Combine(windows, "explorer.exe"), Win32ShellProvider.ExplorerPath);
        Assert.Equal(paint, Win32ShellProvider.GetPaintPath());
    }


    /// <summary>
    /// Open With must use the system copies of both the executable and the shell library.
    /// </summary>
    [Fact]
    public void OpenWith_UsesSystemFiles()
    {
        const string filePath = @"C:\My Photos\photo.jpg";
        var info = Win32ShellProvider.CreateOpenWithStartInfo(filePath);
        var shell = Path.Combine(Environment.SystemDirectory, "shell32.dll");
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "rundll32.exe"), info.FileName);
        Assert.Equal($"\"{shell}\",OpenAs_RunDLL {filePath}", info.Arguments);
    }
}

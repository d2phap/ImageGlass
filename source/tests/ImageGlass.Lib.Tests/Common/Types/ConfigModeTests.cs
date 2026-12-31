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
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Types;


public sealed class ConfigModeTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("ig-portable-");
    private string Marker => Path.Combine(_directory.FullName, Const.PORTABLE_MARKER_FILE);
    private string Probe => $"{Marker}.{Environment.ProcessId}.tmp";


    /// <summary>
    /// Remove the isolated startup directory.
    /// </summary>
    public void Dispose() => _directory.Delete(recursive: true);


    /// <summary>
    /// The process state reflects the marker in the startup directory.
    /// </summary>
    [Fact]
    public void Startup_UsesBaseDirectory()
    {
        Assert.Equal(BHelper.BaseDir(".igportable"), ConfigMode.PortableMarkerPath);
        Assert.Equal(File.Exists(ConfigMode.PortableMarkerPath), ConfigMode.IsPortable);
        if (!ConfigMode.IsPortable) Assert.Null(ConfigMode.PortableError);
    }


    /// <summary>
    /// No marker means no write probe.
    /// </summary>
    [Fact]
    public void Resolve_WithoutMarkerDoesNotProbe()
    {
        Directory.CreateDirectory(Probe);
        var result = ConfigMode.Resolve(Marker);
        Assert.False(result.IsPortable);
        Assert.Null(result.Error);
    }


    /// <summary>
    /// A backup tool may have the marker open exclusively at startup.
    /// </summary>
    [Fact]
    public void Resolve_ProbesBesideLockedMarkerAndRemovesProbe()
    {
        using var marker = File.Create(Marker);
        marker.WriteByte(42);
        var result = ConfigMode.Resolve(Marker);

        Assert.True(result.IsPortable);
        Assert.Null(result.Error);
        Assert.False(File.Exists(Probe));
        Assert.Equal(1, marker.Length);
    }


    /// <summary>
    /// A colliding probe must report the error and preserve both files.
    /// </summary>
    [Fact]
    public void Resolve_NeverOverwritesAnExistingProbe()
    {
        File.WriteAllText(Marker, "marker");
        File.WriteAllText(Probe, "keep");
        var result = ConfigMode.Resolve(Marker);

        Assert.True(result.IsPortable);
        Assert.IsAssignableFrom<IOException>(result.Error);
        Assert.Equal("keep", File.ReadAllText(Probe));
        Assert.Equal("marker", File.ReadAllText(Marker));
    }
}

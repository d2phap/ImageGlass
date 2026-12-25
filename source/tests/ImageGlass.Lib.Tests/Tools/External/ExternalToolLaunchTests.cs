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
using ImageGlass.Tools;
using System;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Tools.External;


public class ExternalToolLaunchTests
{
    /// <summary>
    /// Both launch modes expose the original registration as a non-hosted tool.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Proxy_ExposesExternalRegistration(bool integrated)
    {
        var tool = new ExternalTool { ToolId = "ext.viewer", IsIntegrated = integrated };
        using var manager = new ToolProcessManager();

        var proxy = new ExternalToolProxy(tool, manager);

        Assert.Equal(tool.ToolId, proxy.ToolId);
        Assert.Same(tool, proxy.Tool);
        Assert.False(proxy.IsHosted);
    }


    /// <summary>
    /// Neither launch mode can succeed without an executable.
    /// </summary>
    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "")]
    [InlineData(false, "   ")]
    [InlineData(true, "   ")]
    public async Task TryLaunchAsync_BlankExecutableReturnsFailure(bool integrated, string executable)
    {
        var tool = new ExternalTool { ToolId = "ext.viewer", IsIntegrated = integrated, Executable = executable };
        using var manager = new ToolProcessManager();
        var proxy = new ExternalToolProxy(tool, manager);

        var result = await proxy.TryLaunchAsync(new ToolExecutionContext { Window = null! });

        Assert.False(result.Success);
        Assert.Null(result.Error);
        Assert.False(manager.IsRunning(tool.ToolId));
    }


    /// <summary>
    /// Both launch modes report missing commands as failures before waiting for a pipe.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TryLaunchAsync_MissingCommandFails(bool integrated)
    {
        var name = $"ig-missing-{Guid.NewGuid():N}";
        var tool = new ExternalTool { ToolId = "ext.viewer", IsIntegrated = integrated, Executable = name };
        using var manager = new ToolProcessManager();
        var proxy = new ExternalToolProxy(tool, manager);

        var result = await proxy.TryLaunchAsync(new ToolExecutionContext { Window = null! });

        Assert.False(result.Success);
        Assert.Contains(name, result.Error);
        Assert.False(manager.IsRunning(tool.ToolId));
    }


    /// <summary>
    /// An empty executable must leave no integrated process to reuse.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task StartToolAsync_BlankExecutableLeavesToolUnregistered(string executable)
    {
        var tool = new ExternalTool { ToolId = "ext.viewer", IsIntegrated = true, Executable = executable };
        using var manager = new ToolProcessManager();

        var (info, error) = await manager.StartToolAsync(tool);

        Assert.Null(info);
        Assert.Null(error);
        Assert.False(manager.IsRunning(tool.ToolId));
    }
}

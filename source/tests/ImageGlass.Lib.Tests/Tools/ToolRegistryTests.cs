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
using ImageGlass.Common.ServiceProviders;
using ImageGlass.Tools;
using ImageGlass.UI.Viewer;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Tools;


public class ToolRegistryTests
{
    /// <summary>
    /// Saved tool IDs must resolve to the right launch mode without constructing a window.
    /// </summary>
    [Fact]
    public void RegisterBuiltInTools_RegistersHostedFactoriesAndStandaloneTools()
    {
        using var registry = new ToolRegistry();
        AppAPIProvider.RegisterBuiltInTools(registry);

        string[] hosted = ["Tool_ColorPicker", "Tool_CropImage", "Tool_FrameNav", "Tool_HdrToneMapper", "Tool_Projector"];
        foreach (var id in hosted)
        {
            var adapter = Assert.IsType<ToolControlAdapter>(registry.Get(id));
            Assert.Equal(id, adapter.ToolId);
            Assert.True(adapter.IsHosted);
        }

        var resizer = Assert.IsType<ImageResizerTool>(registry.Get("Tool_ImageResizer"));
        var compression = Assert.IsType<LosslessCompressionTool>(registry.Get("Tool_LosslessCompression"));
        Assert.False(resizer.IsHosted);
        Assert.False(compression.IsHosted);
        Assert.Empty(registry.GetAllExternalToolManifests());
    }


    /// <summary>
    /// Replacing an ID removes the old manifest without leaving a duplicate entry.
    /// </summary>
    [Fact]
    public void Register_ReplacesExistingTool()
    {
        using var registry = new ToolRegistry();
        var tool = new ExternalTool { ToolId = "ext.test" };
        Assert.False(registry.Contains(tool.ToolId));
        Assert.Null(registry.Get(tool.ToolId));

        registry.Register(tool.ToolId, new ExternalToolProxy(tool, registry.ExternalTools));
        var replacement = new ExternalTool { ToolId = tool.ToolId, Executable = "replacement" };
        registry.Register(tool.ToolId, new ExternalToolProxy(replacement, registry.ExternalTools));

        Assert.True(registry.Contains(tool.ToolId));
        Assert.Equal(tool.ToolId, Assert.Single(registry.GetAllToolIds()));
        Assert.Same(replacement, Assert.Single(registry.GetAllExternalToolManifests()));
    }


    /// <summary>
    /// Reloading external tools preserves hosted tools and built-in standalone tools.
    /// </summary>
    [Fact]
    public void RemoveExternalTools_OnlyRemovesExternalProxies()
    {
        using var registry = new ToolRegistry();
        AppAPIProvider.RegisterBuiltInTools(registry);
        var builtins = registry.GetAllToolIds().ToDictionary(id => id, registry.Get);
        var detached = new ExternalTool { ToolId = "ext.viewer" };
        var integrated = new ExternalTool { ToolId = "ext.metadata", IsIntegrated = true };
        registry.Register(detached.ToolId, new ExternalToolProxy(detached, registry.ExternalTools));
        registry.Register(integrated.ToolId, new ExternalToolProxy(integrated, registry.ExternalTools));

        Assert.Equivalent(new[] { detached, integrated }, registry.GetAllExternalToolManifests());
        registry.RemoveExternalTools();
        registry.RemoveExternalTools();

        Assert.Empty(registry.GetAllExternalToolManifests());
        Assert.Equal(builtins.Keys.Order(), registry.GetAllToolIds().Order());
        foreach (var (id, tool) in builtins) Assert.Same(tool, registry.Get(id));
        Assert.False(registry.ExternalTools.IsDisposed);
    }


    /// <summary>
    /// The registry owns the lifetime of its external process manager.
    /// </summary>
    [Fact]
    public void Dispose_ReleasesProcessManager()
    {
        var registry = new ToolRegistry();
        registry.Dispose();
        Assert.True(registry.ExternalTools.IsDisposed);
    }


    /// <summary>
    /// A first save must survive the config getter and a reset must leave unrelated entries intact.
    /// </summary>
    [Fact]
    public void ToolSettings_FirstWriteUpdateAndRemovalUseTheToolId()
    {
        var config = new Config();
        var tool = new TestTool();
        ToolRegistry.LoadToolSettings(tool, config);
        Assert.Null(Assert.Single(tool.Loaded));

        ToolRegistry.SetToolSettings(tool.ToolId, JsonSerializer.SerializeToElement(1), config);
        ToolRegistry.LoadToolSettings(tool, config);
        Assert.Equal(1, tool.Loaded[^1]?.GetInt32());

        ToolRegistry.SetToolSettings("other", JsonSerializer.SerializeToElement(9), config);
        ToolRegistry.SetToolSettings(tool.ToolId.ToUpperInvariant(), JsonSerializer.SerializeToElement(2), config);
        ToolRegistry.LoadToolSettings(tool, config);
        Assert.Equal(2, tool.Loaded[^1]?.GetInt32());

        ToolRegistry.SetToolSettings(tool.ToolId, null, config);
        ToolRegistry.LoadToolSettings(tool, config);
        Assert.Null(tool.Loaded[^1]);
        Assert.Equal(9, Assert.Single(config.ToolSettings).Value.GetInt32());
    }


    /// <summary>
    /// Saves once after the tool runs and preserves the original exception.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteNonHostedToolAsync_SavesAfterCompletionOrFailure(bool fail)
    {
        var error = fail ? new InvalidOperationException("Execution failed") : null;
        var tool = new TestTool { Error = error };
        var context = new ToolExecutionContext { Window = null! };
        var saved = new List<ITool>();

        var task = ToolRegistry.ExecuteNonHostedToolAsync(tool, context, saved.Add);
        Assert.Same(context, tool.Context);
        Assert.Empty(saved);
        tool.Finish.SetResult();

        if (fail) Assert.Same(error, await Assert.ThrowsAsync<InvalidOperationException>(() => task));
        else await task;
        Assert.Same(tool, Assert.Single(saved));
    }


    private sealed class TestTool : ITool
    {
        public string ToolId => "test.tool";
        public bool IsHosted => false;
        public object? Settings => null;
        public ViewerControl Viewer { get; set; } = null!;
        public List<JsonElement?> Loaded { get; } = [];
        public ToolExecutionContext? Context { get; private set; }
        public Exception? Error { get; init; }
        public TaskCompletionSource Finish { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);


        /// <summary>
        /// Records every load, including the absence of saved settings.
        /// </summary>
        public void LoadSettings(JsonElement? jsonEl) => Loaded.Add(jsonEl);


        /// <summary>
        /// Waits until the test allows execution to complete.
        /// </summary>
        public async Task ExecuteAsync(ToolExecutionContext context)
        {
            Context = context;
            await Finish.Task;
            if (Error is not null) throw Error;
        }
    }
}

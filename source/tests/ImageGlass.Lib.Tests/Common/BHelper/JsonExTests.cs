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
using ImageGlass.Common.Types.JsonTypeConverters;
using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Helpers;


[JsonSerializable(typeof(HelperSettings))]
internal partial class HelperJsonContext : JsonSerializerContext;


internal sealed class HelperSettings
{
    public string? Label { get; set; }
    public string? Optional { get; set; }
    public double Scale { get; set; }
    public DateTime Created { get; set; }
    public bool IsReady => Label != null;
}


public sealed class JsonExTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ig-json-");
    private readonly HelperJsonContext _context = new(BHelper.CreateJsonOptions());

    private string FilePath => Path.Combine(_root.FullName, "settings.json");


    /// <summary>
    /// Remove the settings fixture.
    /// </summary>
    public void Dispose() => _root.Delete(recursive: true);


    /// <summary>
    /// Each caller gets its own options and ImageGlass converters.
    /// </summary>
    [Fact]
    public void CreateJsonOptions_RegistersConvertersAndIsolatesOptions()
    {
        var options = BHelper.CreateJsonOptions();

        Assert.Contains(options.Converters, c => c is JsonDateTimeConverter);
        Assert.Contains(options.Converters, c => c is JsonHotkeyArrayConverter);
        Assert.True(options.IgnoreReadOnlyFields);
        options.Converters.Clear();
        Assert.NotEmpty(BHelper.CreateJsonOptions().Converters);
    }


    /// <summary>
    /// Manual settings edits can include comments and a trailing comma.
    /// </summary>
    [Fact]
    public void ReadJsonDocFromFile_AcceptsAnnotatedDocumentsAndReleasesFile()
    {
        Assert.Null(BHelper.ReadJsonDocFromFile(FilePath));
        File.WriteAllText(FilePath, """{ /* comment */ "count": 4, }""");

        using var doc = BHelper.ReadJsonDocFromFile(FilePath);
        File.Delete(FilePath);

        Assert.NotNull(doc);
        Assert.Equal(4, doc.RootElement.GetProperty("count").GetInt32());
    }


    /// <summary>
    /// Typed readers honor the supplied metadata for quoted numbers and mixed-case keys.
    /// </summary>
    [Fact]
    public async Task ReadJsonFromFile_SyncAndAsyncUseSameOptions()
    {
        File.WriteAllText(FilePath, """{"lABEl":"Gallery","scale":"1.25",}""");

        var sync = BHelper.ReadJsonFromFile(FilePath, _context.HelperSettings);
        var asyncResult = await BHelper.ReadJsonFromFileAsync(FilePath, _context.HelperSettings);

        Assert.Equal("Gallery", sync?.Label);
        Assert.Equal(1.25, sync?.Scale);
        Assert.Equal(sync?.Label, asyncResult?.Label);
        Assert.Equal(sync?.Scale, asyncResult?.Scale);
    }


    /// <summary>
    /// Bad JSON is distinguishable from a missing document or a literal null.
    /// </summary>
    [Fact]
    public async Task ReadJsonFromFile_ReportsMalformedDocumentsAndHandlesNull()
    {
        File.WriteAllText(FilePath, "{");
        Assert.ThrowsAny<JsonException>(() => BHelper.ReadJsonDocFromFile(FilePath));
        Assert.ThrowsAny<JsonException>(() => BHelper.ReadJsonFromFile(FilePath, _context.HelperSettings));
        await Assert.ThrowsAnyAsync<JsonException>(() => BHelper.ReadJsonFromFileAsync(FilePath, _context.HelperSettings));

        File.WriteAllText(FilePath, "null");
        Assert.Null(BHelper.ReadJsonFromFile(FilePath, _context.HelperSettings));
        Assert.Null(await BHelper.ReadJsonFromFileAsync(FilePath, _context.HelperSettings));
    }


    /// <summary>
    /// On-disk settings keep readable text and dates and omit null or computed properties.
    /// </summary>
    [Fact]
    public async Task WriteJsonToFileAsync_RoundTripsWithImageGlassOptions()
    {
        var settings = new HelperSettings
        {
            Label = "Ảnh <A&B>",
            Scale = double.NaN,
            Created = new DateTime(2026, 10, 25, 8, 30, 12),
        };

        await BHelper.WriteJsonToFileAsync(FilePath, settings, _context.HelperSettings, TestContext.Current.CancellationToken);

        var json = File.ReadAllText(FilePath);
        Assert.Contains("\n", json);
        Assert.Contains(settings.Label, json);
        Assert.Contains(settings.Created.ToString(Const.DATETIME_FORMAT, CultureInfo.InvariantCulture), json);
        Assert.DoesNotContain(nameof(HelperSettings.Optional), json);
        Assert.DoesNotContain(nameof(HelperSettings.IsReady), json);

        var saved = await BHelper.ReadJsonFromFileAsync(FilePath, _context.HelperSettings);
        Assert.NotNull(saved);
        Assert.Equal(settings.Created, saved.Created);
        Assert.Equal(settings.Label, saved.Label);
        Assert.True(double.IsNaN(saved.Scale));
    }


    /// <summary>
    /// Canceled saves cannot overwrite a valid document.
    /// </summary>
    [Fact]
    public async Task WriteJsonToFileAsync_ForwardsCancellation()
    {
        File.WriteAllText(FilePath, "{}");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            BHelper.WriteJsonToFileAsync(FilePath, new HelperSettings(), _context.HelperSettings, new CancellationToken(true)));

        Assert.Equal("{}", File.ReadAllText(FilePath));
    }
}

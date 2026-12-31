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
using Avalonia.Input;
using ImageGlass.Common.Types;
using ImageGlass.Common.Types.JsonTypeConverters;
using System.Buffers;
using System.Linq;
using System.Text;
using System.Text.Json;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Types.JsonTypeConverters;


public sealed class JsonHotkeyConverterTests
{
    private static readonly ConverterJsonContext _context = ConverterJsonContext.App;


    /// <summary>
    /// Legacy key names are saved in the platform-independent spelling.
    /// </summary>
    [Theory]
    [InlineData("Control+Shift+1", Key.D1, KeyModifiers.Control | KeyModifiers.Shift, "Ctrl+Shift+1")]
    [InlineData("⌘+←", Key.Left, KeyModifiers.Meta, "Cmd+Left")]
    [InlineData("ctrl++", Key.OemPlus, KeyModifiers.Control, "Ctrl++")]
    [InlineData("Option+Add", Key.Add, KeyModifiers.Alt, "Alt+Add")]
    [InlineData("Backspace", Key.Back, KeyModifiers.None, "Backspace")]
    public void Hotkey_NormalizesAliases(string text, Key key, KeyModifiers modifiers, string invariant)
    {
        var hotkey = JsonSerializer.Deserialize($"\"{text}\"", _context.Hotkey);

        Assert.NotNull(hotkey);
        Assert.Equal(key, hotkey.Key);
        Assert.Equal(modifiers, hotkey.Modifiers);
        Assert.Equal(invariant, JsonSerializer.SerializeToElement(hotkey, _context.Hotkey).GetString());
    }


    /// <summary>
    /// Unassigned and unrecognized shortcuts have no binding.
    /// </summary>
    [Theory]
    [InlineData("null")]
    [InlineData("\" \"")]
    [InlineData("\"Ctrl+InvalidKey\"")]
    [InlineData("\"BadModifier+F1\"")]
    public void Hotkey_InvalidBindingReturnsNull(string json)
    {
        Assert.Null(JsonSerializer.Deserialize(json, _context.Hotkey));
    }


    /// <summary>
    /// An unsupported nested entry cannot contribute a key or consume the next binding.
    /// </summary>
    [Fact]
    public void Array_SkipsNonStringsAndBadBindings()
    {
        const string json = """["F1",null,42,true,"BadKey",["F2"],{"Key":"F3"},"Ctrl++","F1"]""";
        var hotkeys = JsonSerializer.Deserialize(json, _context.HotkeyArray)!;

        Assert.Equal(new[] { "F1", "Ctrl++", "F1" }, hotkeys.Select(h => h.InvariantKeyString));
    }


    /// <summary>
    /// Missing bindings are omitted and remaining keys retain their order.
    /// </summary>
    [Fact]
    public void Array_WritesOnlyAssignedHotkeys()
    {
        Hotkey[] keys = [new(KeyModifiers.Meta, Key.D2), null!, new(Key.OemBackslash)];
        var saved = JsonSerializer.SerializeToElement(keys, _context.HotkeyArray);

        Assert.Equal(new[] { "Cmd+2", "\\" }, saved.EnumerateArray().Select(item => item.GetString()));
        var restored = saved.Deserialize(_context.HotkeyArray)!;
        Assert.Equal(KeyModifiers.Meta, restored[0].Modifiers);
        Assert.Equal(Key.D2, restored[0].Key);
        Assert.Equal(Key.OemBackslash, restored[1].Key);
    }


    /// <summary>
    /// Null settings stay distinct from an empty list of shortcuts.
    /// </summary>
    [Fact]
    public void NullAndEmptyBindings_RoundTrip()
    {
        Assert.Equal("null", JsonSerializer.Serialize(null!, _context.Hotkey));
        Assert.Equal("null", JsonSerializer.Serialize(null!, _context.HotkeyArray));
        Assert.Null(JsonSerializer.Deserialize("null", _context.HotkeyArray));
        Assert.Equal("[]", JsonSerializer.Serialize([], _context.HotkeyArray));
        Assert.Empty(JsonSerializer.Deserialize("[]", _context.HotkeyArray)!);
    }


    /// <summary>
    /// JsonSerializer normally handles null before invoking the converter.
    /// </summary>
    [Fact]
    public void Array_WriteAcceptsNullDirectly()
    {
        var buffer = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(buffer);
        new JsonHotkeyArrayConverter().Write(writer, null, _context.Options);
        writer.Flush();

        Assert.Equal("null", Encoding.UTF8.GetString(buffer.WrittenSpan));
    }


    /// <summary>
    /// A stale non-array value means there are no usable bindings.
    /// </summary>
    [Theory]
    [InlineData("\"Ctrl+A\"")]
    [InlineData("""{"key":"A"}""")]
    public void Array_IgnoresUnexpectedShape(string json)
    {
        Assert.Empty(JsonSerializer.Deserialize(json, _context.HotkeyArray)!);
    }
}

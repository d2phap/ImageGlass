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
using ImageGlass.Common;
using ImageGlass.Common.Types;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Types;


public sealed class HotkeyTests
{
    /// <summary>
    /// Default shortcuts follow the platform while saved bindings keep the physical modifier.
    /// </summary>
    [Fact]
    public void Defaults_FollowPlatform()
    {
        Assert.Equal(BHelper.OS == OSType.Mac ? KeyModifiers.Meta : KeyModifiers.Control, Hotkey.Ctrl);
        Assert.Equal(BHelper.OS == OSType.Mac ? Key.Back : Key.Delete, Hotkey.Delete);
        Assert.Equal(Key.None, new Hotkey().Key);
        Assert.Equal(KeyModifiers.None, new Hotkey(Key.F1).Modifiers);
    }


    /// <summary>
    /// Both input adapters preserve the key and every modifier.
    /// </summary>
    [Fact]
    public void Constructors_RoundTripKeyGestureAndEvent()
    {
        const KeyModifiers modifiers = KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.Meta;
        var gesture = new KeyGesture(Key.D2, modifiers);
        var fromEvent = new Hotkey(new KeyEventArgs { Key = Key.D2, KeyModifiers = modifiers });
        var fromGesture = new Hotkey(gesture);

        Assert.Equal(gesture, fromEvent.ToGesture());
        Assert.True(fromGesture.IsSame(fromEvent));
        Assert.True(fromEvent.Control);
        Assert.True(fromEvent.Alt);
        Assert.True(fromEvent.Shift);
        Assert.Equal("Ctrl+Shift+Alt+Cmd+2", fromEvent.InvariantKeyString);
        Assert.Equal(gesture.ToString("p", null), fromEvent.ToString());
        Assert.Equal(fromEvent.KeyString, fromGesture.KeyString);
    }


    /// <summary>
    /// Key matching must be symmetric even when a shortcut has additional modifiers.
    /// </summary>
    [Theory]
    [InlineData(KeyModifiers.None, KeyModifiers.Meta)]
    [InlineData(KeyModifiers.Control, KeyModifiers.Control | KeyModifiers.Shift)]
    [InlineData(KeyModifiers.Shift, KeyModifiers.Alt)]
    [InlineData(KeyModifiers.Meta, KeyModifiers.Control)]
    public void IsSame_RequiresTheSameModifiers(KeyModifiers left, KeyModifiers right)
    {
        var shortcut = new Hotkey(left, Key.W);
        var other = new Hotkey(right, Key.W);

        Assert.True(shortcut.IsSame(Key.W, left));
        Assert.False(shortcut.IsSame(Key.Q, left));
        Assert.False(shortcut.IsSame(null));
        Assert.False(shortcut.IsSame(other));
        Assert.False(other.IsSame(shortcut));
    }


    /// <summary>
    /// Operator symbols must not collapse numpad shortcuts onto the main keyboard.
    /// </summary>
    [Theory]
    [InlineData("+", Key.OemPlus, "+")]
    [InlineData("Ctrl++", Key.OemPlus, "Ctrl++")]
    [InlineData("Ctrl+Add", Key.Add, "Ctrl+Add")]
    [InlineData("Subtract", Key.Subtract, "Subtract")]
    [InlineData("Ctrl+-", Key.OemMinus, "Ctrl+-")]
    [InlineData("⌃+⇧+⌥+⌘+⌫", Key.Back, "Ctrl+Shift+Alt+Cmd+Backspace")]
    [InlineData(" super + oPtIoN + esc ", Key.Escape, "Alt+Cmd+Escape")]
    [InlineData("Ctrl+Ctrl+7", Key.D7, "Ctrl+7")]
    [InlineData("Win+Up Arrow", Key.Up, "Cmd+Up")]
    [InlineData("Cmd+\\", Key.OemBackslash, "Cmd+\\")]
    [InlineData("\"", Key.OemQuotes, "'")]
    [InlineData("*", Key.Multiply, "Multiply")]
    public void ParseFrom_NormalizesShortcuts(string input, Key key, string expected)
    {
        var hotkey = Hotkey.ParseFrom(input);
        Assert.NotNull(hotkey);
        Assert.Equal(key, hotkey.Key);
        Assert.Equal(expected, hotkey.InvariantKeyString);
        Assert.True(hotkey.IsSame(Hotkey.ParseFrom(expected)));
    }


    /// <summary>
    /// Numeric enum IDs and comma-combined key names are not single key presses.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("None")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+++")]
    [InlineData("42")]
    [InlineData("F1, F2")]
    [InlineData("F1+F2")]
    [InlineData("Shift+NotAKey")]
    public void ParseFrom_RejectsInvalidInput(string? text)
    {
        Assert.Null(Hotkey.ParseFrom(text));
    }
}

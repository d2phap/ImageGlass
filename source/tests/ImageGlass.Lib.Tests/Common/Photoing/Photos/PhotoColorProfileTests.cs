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
using ImageGlass.Common.Photoing;
using System;
using System.Buffers.Binary;
using System.Text;
using Xunit;

namespace ImageGlass.Lib.Tests.Common.Photoing.Photos;


public class PhotoColorProfileTests
{
    private const int DescriptionOffset = 156;


    /// <summary>
    /// ICC v2 stores a byte count including the terminating NUL.
    /// </summary>
    [Fact]
    public void GetIccDescription_ReadsAsciiAndStopsAtFirstNul()
    {
        var text = "sRGB\0unused\0"u8;
        var profile = CreateProfile("desc", 12 + text.Length);
        WriteInt(profile, DescriptionOffset + 8, text.Length);
        text.CopyTo(profile.AsSpan(DescriptionOffset + 12));

        Assert.Equal("sRGB", new PhotoColorProfile(profile).GetIccDescription());
    }


    /// <summary>
    /// ICC v4 localized descriptions use big-endian UTF-16 and offsets relative to the tag.
    /// </summary>
    [Theory]
    [InlineData("Display P3")]
    [InlineData("Écran 日本語")]
    public void GetIccDescription_ReadsFirstLocalizedRecord(string name)
    {
        var text = Encoding.BigEndianUnicode.GetBytes(name + "\0");
        var profile = CreateProfile("mluc", 40 + text.Length + 4);
        WriteInt(profile, DescriptionOffset + 8, 2);
        WriteInt(profile, DescriptionOffset + 12, 12);
        "enUS"u8.CopyTo(profile.AsSpan(DescriptionOffset + 16));
        WriteInt(profile, DescriptionOffset + 20, text.Length);
        WriteInt(profile, DescriptionOffset + 24, 40);
        "frFR"u8.CopyTo(profile.AsSpan(DescriptionOffset + 28));
        WriteInt(profile, DescriptionOffset + 32, 4);
        WriteInt(profile, DescriptionOffset + 36, 40 + text.Length);
        text.CopyTo(profile, DescriptionOffset + 40);
        Encoding.BigEndianUnicode.GetBytes("P3").CopyTo(profile, DescriptionOffset + 40 + text.Length);

        Assert.Equal(name, new PhotoColorProfile(profile).GetIccDescription());
    }


    /// <summary>
    /// A missing or truncated tag table cannot supply a description.
    /// </summary>
    [Fact]
    public void GetIccDescription_HandlesMissingOrTruncatedData()
    {
        Assert.Empty(new PhotoColorProfile(null).GetIccDescription());
        Assert.Empty(new PhotoColorProfile([]).GetIccDescription());
        var profile = CreateProfile("desc", 16);
        WriteInt(profile, DescriptionOffset + 8, 4);
        "RGB\0"u8.CopyTo(profile.AsSpan(DescriptionOffset + 12));

        for (var length = 0; length < profile.Length; length++)
        {
            Assert.Empty(new PhotoColorProfile(profile[..length]).GetIccDescription());
        }
        Assert.Equal("RGB", new PhotoColorProfile(profile).GetIccDescription());
    }


    /// <summary>
    /// An invalid directory, element type or string range fails without reading past the tag.
    /// </summary>
    [Theory]
    [InlineData("desc", 128, 1)]
    [InlineData("desc", 148, -1)]
    [InlineData("desc", 148, int.MaxValue)]
    [InlineData("desc", 152, 7)]
    [InlineData("desc", 152, 1000)]
    [InlineData("desc", DescriptionOffset + 8, 60)]
    [InlineData("text", DescriptionOffset + 8, 4)]
    [InlineData("mluc", DescriptionOffset + 8, 0)]
    [InlineData("mluc", DescriptionOffset + 12, 8)]
    [InlineData("mluc", DescriptionOffset + 20, 100)]
    [InlineData("mluc", DescriptionOffset + 24, -1)]
    public void GetIccDescription_RejectsInvalidFields(string type, int field, int value)
    {
        var profile = CreateProfile(type, 40);
        if (type == "mluc")
        {
            WriteInt(profile, DescriptionOffset + 8, 1);
            WriteInt(profile, DescriptionOffset + 12, 12);
            WriteInt(profile, DescriptionOffset + 20, 4);
            WriteInt(profile, DescriptionOffset + 24, 28);
            "\0R\0G"u8.CopyTo(profile.AsSpan(DescriptionOffset + 28));
        }
        else
        {
            WriteInt(profile, DescriptionOffset + 8, 4);
            "RGB\0"u8.CopyTo(profile.AsSpan(DescriptionOffset + 12));
        }
        WriteInt(profile, field, value);

        Assert.Empty(new PhotoColorProfile(profile).GetIccDescription());
    }


    /// <summary>
    /// Places the description second so tag lookup must skip an unrelated entry.
    /// </summary>
    private static byte[] CreateProfile(string type, int size)
    {
        var profile = new byte[DescriptionOffset + size];
        WriteInt(profile, 128, 2);
        "cprt"u8.CopyTo(profile.AsSpan(132));
        "desc"u8.CopyTo(profile.AsSpan(144));
        WriteInt(profile, 148, DescriptionOffset);
        WriteInt(profile, 152, size);
        Encoding.ASCII.GetBytes(type).CopyTo(profile, DescriptionOffset);
        return profile;
    }


    /// <summary>
    /// Writes an ICC integer in network byte order.
    /// </summary>
    private static void WriteInt(byte[] data, int index, int value)
        => BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(index), value);
}

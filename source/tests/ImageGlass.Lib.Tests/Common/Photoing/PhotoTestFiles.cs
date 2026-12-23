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
using SkiaSharp;
using System;
using System.IO;

namespace ImageGlass.Lib.Tests.Common.Photoing;


internal sealed class PhotoTestFiles : IDisposable
{
    public DirectoryInfo Root { get; } = Directory.CreateTempSubdirectory("ig-photoing-");


    /// <summary>
    /// Resolves a fixture inside this test's private directory.
    /// </summary>
    public string FileName(string name) => Path.Combine(Root.FullName, name);


    /// <summary>
    /// Creates an opaque image with predictable dimensions and color.
    /// </summary>
    public static SKImage Image(int width = 6, int height = 3, SKColor? color = null)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        bitmap.Erase(color ?? SKColors.Red);
        return SKImage.FromBitmap(bitmap);
    }


    /// <summary>
    /// Writes a real PNG even when the test supplies a misleading extension.
    /// </summary>
    public string Png(string name = "test.png", int width = 6, int height = 3)
    {
        using var image = Image(width, height);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        var path = FileName(name);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }


    /// <summary>
    /// Removes this test's images and any nested output directories.
    /// </summary>
    public void Dispose() => Root.Delete(recursive: true);
}

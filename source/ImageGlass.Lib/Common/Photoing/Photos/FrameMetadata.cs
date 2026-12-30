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
using ImageMagick;
using SkiaSharp;

namespace ImageGlass.Common.Photoing;


public class FrameMetadata
{
    public MagickColor BackgroundColor { get; internal set; } = MagickColors.Transparent;
    public uint Width { get; internal set; } = 0;
    public uint Height { get; internal set; } = 0;
    public int X { get; internal set; } = 0;
    public int Y { get; internal set; } = 0;

    // Multi-page images can have a different density (in pixels per inch) and orientation on each page.
    public Density? Density { get; internal set; }
    public SKEncodedOrigin? Orientation { get; internal set; }


    /// <summary>
    /// Gets the animation frames info.
    /// </summary>
    public SKCodecFrameInfo? Animation { get; internal set; }

}


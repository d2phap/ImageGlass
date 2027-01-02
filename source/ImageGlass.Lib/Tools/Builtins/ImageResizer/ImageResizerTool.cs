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
using ImageGlass.Common.Extensions;
using ImageGlass.Common.Localization;
using ImageGlass.Common.Photoing;
using ImageGlass.UI.Viewer;
using ImageGlass.UI.Windowing;
using System.Threading.Tasks;

namespace ImageGlass.Tools;

/// <summary>
/// Non-hosted tool for the Image Resizer.
/// </summary>
public sealed class ImageResizerTool : ITool
{
    public static string TOOL_ID => "Tool_ImageResizer";

    public string ToolId => TOOL_ID;
    public bool IsHosted => false;
    public object? Settings { get; private set; }
    public ViewerControl Viewer { get; set; } = null!;


    public async Task ExecuteAsync(ToolExecutionContext context)
    {
        if (Core.IsBusy) return;

        Core.IsBusy = true;

        try
        {
            // Use the displayed frame and its edits for both the size check and the pixel copy.
            using var shownState = Viewer.CaptureImageState();
            if (shownState is null) return;

            var image = shownState.Image;
            if (image.IsDisposed()) return;

            // A new file can be opened while the dialog is shown, which resets this state.
            var isPastedImage = Core.IsPastedImage;

            // Even a downscale needs the full source in a single BGRA buffer for Magick.
            if (!SkiaCodec.CanResize(image.Width, image.Height))
            {
                await ModalWindow.ShowErrorAsync(context.Window, new ModalWindowOptions
                {
                    Title = Core.Lang[LangId.Menu_MnuResizeTool],
                    Heading = Core.Lang[LangId.Tool_Resizer_Errors_SourceTooLarge, image.Width, image.Height],
                });
                return;
            }

            using var srcBmp = shownState.CopyPixels();
            if (srcBmp.IsDisposed())
            {
                await ModalWindow.ShowErrorAsync(context.Window, new ModalWindowOptions
                {
                    Title = Core.Lang[LangId.Menu_MnuResizeTool],
                    Heading = Core.Lang[LangId.Tool_Resizer_Errors_ResizeFailed],
                });
                return;
            }

            var resizerWindow = new ImageResizerWindow(srcBmp);
            var result = await resizerWindow.ShowAsync(context.Window);

            // Cancel can close the window before the worker releases the source pixels.
            await resizerWindow.ResizeTask;

            if (result == DialogExitCode.OK && !resizerWindow.OutputBitmap.IsDisposed())
            {
                // Keep the result in memory so the original file stays unchanged until the user saves.
                var photo = new Photo(resizerWindow.OutputBitmap);
                await Core.LoadClipboardPhotoAsync(photo, isPastedImage);
            }
        }
        finally
        {
            Core.IsBusy = false;
        }
    }
}

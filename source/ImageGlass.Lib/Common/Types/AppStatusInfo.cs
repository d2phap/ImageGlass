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
using Avalonia;
using Avalonia.Threading;
using ImageGlass.Common.Extensions;
using ImageGlass.Common.Localization;
using ImageGlass.Common.Photoing;
using ImageGlass.Common.Types;
using ImageGlass.UI.Viewer;
using ImageGlass.UI.Viewer.ZoomAndPan;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;

namespace ImageGlass.Common;

public partial class AppStatusInfo : PhDisposable
{
    /// <summary>
    /// Gets the tag of the item naming a clipboard image, which no image info tag stands for.
    /// </summary>
    public const string CLIPBOARD_TAG = "ClipboardImage";

    /// <summary>
    /// Gets the separator between the items of the status text.
    /// </summary>
    public const string TEXT_SEPARATOR = "   |   ";

    private readonly ViewerControl _viewer;
    private string? _filePath = null;

    public event EventHandler? Changed;


    internal const string AppName = nameof(AppName);
    internal const string Name = nameof(Name);
    internal const string Path = nameof(Path);
    internal const string FileSize = nameof(FileSize);
    internal const string ModifiedDateTime = nameof(ModifiedDateTime);
    internal const string Dimension = nameof(Dimension);
    internal const string FrameCount = nameof(FrameCount);
    internal const string ListCount = nameof(ListCount);
    internal const string Zoom = nameof(Zoom);
    internal const string ExifRating = nameof(ExifRating);
    internal const string ExifDateTime = nameof(ExifDateTime);
    internal const string ExifDateTimeOriginal = nameof(ExifDateTimeOriginal);
    internal const string DateTimeAuto = nameof(DateTimeAuto);
    internal const string HdrInfo = nameof(HdrInfo);
    internal const string ColorSpace = nameof(ColorSpace);
    internal const string DPI = nameof(DPI);


    /// <summary>
    /// Capture the values used by all tags before formatting the current status.
    /// </summary>
    public List<ImageInfoItem> GetItems()
    {
        var clipboard = Core.ClipboardImage;
        var photo = _viewer.Photo;
        var state = new ImageInfoState(Core.Lang)
        {
            FilePath = _filePath,
            HasChanges = Core.ImageTransform.HasChanges,
            Metadata = Core.Photos.CurrentMetadata,
            ClipboardSize = clipboard?.Size,
            BitmapSize = photo?.Error is null ? _viewer.BitmapSize : default,
            DecodeScale = photo?.DecodeScale ?? 1,
            FrameIndex = photo?.FrameIndex ?? 0,
            PhotoIndex = Core.Photos.CurrentIndex,
            PhotoCount = Core.Photos.Count,
            ZoomFactor = _viewer.ZoomFactor,
        };

        return state.GetItems(Core.Config.ImageInfoTags);
    }


    internal readonly record struct ImageInfoState(Lang Language)
    {
        public string? FilePath { get; init; }
        public bool HasChanges { get; init; }
        public PhotoMetadata? Metadata { get; init; }
        public Size? ClipboardSize { get; init; }
        public Size BitmapSize { get; init; }
        public double DecodeScale { get; init; } = 1;
        public int FrameIndex { get; init; }
        public int PhotoIndex { get; init; }
        public uint PhotoCount { get; init; }
        public double ZoomFactor { get; init; } = 1;


        /// <summary>
        /// Keep the configured order and omit tags without a value.
        /// </summary>
        public List<ImageInfoItem> GetItems(IReadOnlyList<string> tags)
        {
            var items = new List<ImageInfoItem>(tags.Count + 1);
            if (ClipboardSize.HasValue)
            {
                items.Add(new(CLIPBOARD_TAG, Language[LangId._ClipboardImage]));
            }

            foreach (var tag in tags)
            {
                var value = GetTagValue(tag);
                if (!string.IsNullOrWhiteSpace(value)) items.Add(new(tag, value));
            }

            return items;
        }


        /// <summary>
        /// Clipboard images share viewer tags but have no file or EXIF information.
        /// </summary>
        private string? GetTagValue(string tag)
        {
            if (tag == AppName) return BHelper.AppDisplayName;
            if (tag == Dimension) return FormatDimension();
            if (tag == Zoom && PhotoCount > 0) return $"{Math.Round(ZoomFactor * 100, 2):n2}%";
            if (ClipboardSize.HasValue) return null;

            var suffix = HasChanges ? "*" : string.Empty;
            if (tag == Name) return System.IO.Path.GetFileName(FilePath) + suffix;
            if (tag == Path) return FilePath + suffix;
            if (tag == ListCount && PhotoCount > 0)
                return Language[LangId._ImageInfo_ListCount, $"{PhotoIndex + 1}/{PhotoCount}"];

            if (Metadata is not { } meta) return null;

            return tag switch
            {
                FileSize => meta.FileSizeFormatted,
                FrameCount when meta.FrameCount > 1 => Language[LangId._ImageInfo_FrameCount, $"{FrameIndex + 1}/{meta.FrameCount}"],
                ExifRating => meta.ExifRatingFormatted,
                ExifDateTimeOriginal or DateTimeAuto when meta.ExifDateTimeOriginal.HasValue
                    => BHelper.FormatDateTime(meta.ExifDateTimeOriginal) + " (o)",
                ExifDateTime or DateTimeAuto when meta.ExifDateTime.HasValue
                    => BHelper.FormatDateTime(meta.ExifDateTime) + " (e)",
                ModifiedDateTime or DateTimeAuto => meta.FileLastWriteTimeFormatted + " (m)",
                HdrInfo when meta.IsHdr || meta.IsWideGamut => FormatHdr(meta),
                ColorSpace when meta.ColorSpace != ImageMagick.ColorSpace.Undefined => FormatColorSpace(meta),
                DPI when meta.DpiX > 0 && meta.DpiY > 0 => $"{meta.DpiX:n0}×{meta.DpiY:n0} DPI",
                _ => null,
            };
        }


        /// <summary>
        /// Include original dimensions when the decoder produced a smaller bitmap.
        /// </summary>
        private string? FormatDimension()
        {
            if (ClipboardSize is { IsEmpty: false } size) return $"{size.Width:n0}×{size.Height:n0}";
            if (BitmapSize.IsEmpty) return null;

            var dimension = $"{BitmapSize.Width:n0}×{BitmapSize.Height:n0}";
            if (DecodeScale < 1 && Metadata is { } meta)
            {
                dimension += $" ({meta.Width:n0}×{meta.Height:n0}) – {Math.Round(DecodeScale * 100):n0}%";
            }

            return dimension;
        }


        /// <summary>
        /// Show the transfer function and available display metadata.
        /// </summary>
        private static string FormatHdr(PhotoMetadata meta)
        {
            var label = meta.HdrTransferFn switch
            {
                HdrTransferFunction.None => "Wide Gamut",
                HdrTransferFunction.PQ => "HDR PQ",
                HdrTransferFunction.HLG => "HDR HLG",
                HdrTransferFunction.GainMap => "HDR Gain Map",
                HdrTransferFunction.ScRgb => "HDR scRGB",
                _ => "HDR",
            };
            if (meta.IsHdr && meta.ContentPeakNits > 0) label += $", {meta.ContentPeakNits:0} nits";
            if (meta.BitsPerChannel > 8) label += $", {meta.BitsPerChannel}-bit";
            return label;
        }


        /// <summary>
        /// Omit the profile suffix when it repeats the color space.
        /// </summary>
        private static string FormatColorSpace(PhotoMetadata meta)
        {
            var space = meta.ColorSpace.ToString();
            var profile = string.IsNullOrEmpty(meta.ColorProfileName) ? "-" : meta.ColorProfileName;
            return space.Equals(profile, StringComparison.OrdinalIgnoreCase) ? space : $"{space}/{profile}";
        }
    }


    /// <summary>
    /// Joins the items into the status text.
    /// </summary>
    public static string ToText(IReadOnlyList<ImageInfoItem> items)
    {
        var strBuilder = new StringBuilder();

        for (var i = 0; i < items.Count; i++)
        {
            if (i > 0)
            {
                strBuilder.Append(TEXT_SEPARATOR);
            }

            strBuilder.Append(items[i].Value);
        }

        return strBuilder.ToString();
    }


    public AppStatusInfo(ViewerControl viewer)
    {
        _viewer = viewer;

        Core.Photos.PropertyChanged += Photos_PropertyChanged;
        Core.ImageTransform.Changed += ImageTransform_Changed;
        Core.Config.PropertyChanged += Config_PropertyChanged;
        Core.LanguageChanged += Core_LanguageChanged;
        _viewer.ZoomChanged += Viewer_ZoomChanged;
        _viewer.PhotoLoading += Viewer_PhotoLoading;
        _viewer.PhotoFrameChanged += Viewer_PhotoFrameChanged;
    }


    protected override void OnDisposing()
    {
        base.OnDisposing();

        Core.Photos.PropertyChanged -= Photos_PropertyChanged;
        Core.ImageTransform.Changed -= ImageTransform_Changed;
        Core.Config.PropertyChanged -= Config_PropertyChanged;
        Core.LanguageChanged -= Core_LanguageChanged;
        _viewer.ZoomChanged -= Viewer_ZoomChanged;
        _viewer.PhotoLoading -= Viewer_PhotoLoading;
        _viewer.PhotoFrameChanged -= Viewer_PhotoFrameChanged;
    }


    private void Core_LanguageChanged(object? sender, EventArgs e)
    {
        // some values are localized, e.g. the file count
        Changed?.Invoke(this, EventArgs.Empty);
    }


    private void Config_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // the status text is built from these tags, so refresh it when they change
        if (e.PropertyName != nameof(Core.Config.ImageInfoTags)) return;

        Dispatcher.UIThread.Post(() =>
        {
            Changed?.Invoke(this, EventArgs.Empty);
        });
    }


    private void Photos_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Core.Photos.CurrentFilePath))
        {
            _filePath = string.IsNullOrEmpty(Core.Photos.CurrentFilePath)
                ? Core.Photos.GetFilePath(Core.Photos.CurrentIndex)
                : BHelper.ResolvePath(Core.Photos.CurrentFilePath);
        }


        Dispatcher.UIThread.Post(() =>
        {
            Changed?.Invoke(this, EventArgs.Empty);
        });
    }


    private void ImageTransform_Changed(PhotoTransform sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            Changed?.Invoke(this, EventArgs.Empty);
        });
    }


    private void Viewer_ZoomChanged(ViewerControl sender, ViewerZoomEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            Changed?.Invoke(this, EventArgs.Empty);
        });
    }


    /// <summary>
    /// Failed loads have no frame to trigger a status update.
    /// </summary>
    private void Viewer_PhotoLoading(ViewerControl sender, PhotoLoadingEventArgs e)
    {
        if (e.Photo.Error is null || e.Photo != sender.Photo) return;

        Dispatcher.UIThread.Post(() => Changed?.Invoke(this, EventArgs.Empty));
    }


    private void Viewer_PhotoFrameChanged(ViewerControl sender, PhotoFrameChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            Changed?.Invoke(this, EventArgs.Empty);
        });
    }


}


/// <summary>
/// The formatted value of one image info tag (see <see cref="Config.ImageInfoTags"/>), e.g. the file size.
/// </summary>
public readonly record struct ImageInfoItem(string Tag, string Value);

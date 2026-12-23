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
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using ImageGlass.Common;
using ImageGlass.Common.Extensions;
using ImageGlass.Common.Localization;
using ImageGlass.Common.Photoing;
using ImageGlass.Common.ServiceProviders;
using ImageGlass.Common.Types;
using ImageGlass.UI;
using ImageGlass.UI.Viewer;
using System;

namespace ImageGlass.Tools;

public partial class FrameNavToolControl : PhControl, IToolControl
{
    private bool _updatingTracker;
    private bool _trackerFramePending;
    private (IPointer Pointer, AnimatorImpl Animator)? _pausedForDrag;
    private Photo? _seekingPhoto;


    public static string TOOL_ID => "Tool_FrameNav";
    public string ToolId => TOOL_ID;
    public string ToolName => Core.Lang[LangId.Menu_MnuFrameNav];
    public ResxIconId? ToolIcon => ResxIconId.IconToolFrameNav;
    public bool HasSettingsUI => false;
    public object? Settings { get; } = null;
    public ViewerControl Viewer { get; set; } = null!;


    #region Public Properties 

    /// <summary>
    /// Gets value indicating if the current photo has embedding video.
    /// </summary>
    public bool IsLivePhoto
    {
        get => GetValue(IsLivePhotoProperty);
        private set => SetValue(IsLivePhotoProperty, value);
    }
    public static readonly StyledProperty<bool> IsLivePhotoProperty =
        AvaloniaProperty.Register<FrameNavToolControl, bool>(nameof(IsLivePhoto));


    /// <summary>
    /// Gets value indicating if the current photo has multiple frames.
    /// </summary>
    public bool HasMultiFrames
    {
        get => GetValue(HasMultiFramesProperty);
        private set => SetValue(HasMultiFramesProperty, value);
    }
    public static readonly StyledProperty<bool> HasMultiFramesProperty =
        AvaloniaProperty.Register<FrameNavToolControl, bool>(nameof(HasMultiFrames));


    /// <summary>
    /// Gets value indicating if the current photo can animate.
    /// </summary>
    public bool CanPlay
    {
        get => GetValue(CanPlayProperty);
        private set => SetValue(CanPlayProperty, value);
    }
    public static readonly StyledProperty<bool> CanPlayProperty =
        AvaloniaProperty.Register<FrameNavToolControl, bool>(nameof(CanPlay));


    /// <summary>
    /// Gets value indicating if the current photo is animating.
    /// </summary>
    public bool IsPlaying
    {
        get => GetValue(IsPlayingProperty);
        private set => SetValue(IsPlayingProperty, value);
    }
    public static readonly StyledProperty<bool> IsPlayingProperty =
        AvaloniaProperty.Register<FrameNavToolControl, bool>(nameof(IsPlaying));


    /// <summary>
    /// Gets frame text info.
    /// </summary>
    public string FrameTextInfo
    {
        get => GetValue(FrameTextInfoProperty);
        private set => SetValue(FrameTextInfoProperty, value);
    }
    public static readonly StyledProperty<string> FrameTextInfoProperty =
        AvaloniaProperty.Register<FrameNavToolControl, string>(nameof(FrameTextInfo));

    #endregion // Public Properties


    public FrameNavToolControl()
    {
        InitializeComponent();
    }



    #region Control Events

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        UpdateFrameInfo();
        UpdateTheme();

        Viewer.PhotoFrameChanged += Viewer_PhotoFrameChanged;

        PART_FrameTracker.AddHandler(PointerPressedEvent, FrameTracker_PointerPressed, RoutingStrategies.Tunnel);
        PART_FrameTracker.AddHandler(PointerReleasedEvent, FrameTracker_PointerReleased, RoutingStrategies.Tunnel);
        PART_FrameTracker.PointerCaptureLost += FrameTracker_PointerCaptureLost;
        PART_FrameTracker.ValueChanged += FrameTracker_ValueChanged;
        PART_BtnViewFirstFrame.Click += PART_BtnViewFirstFrame_Click;
        PART_BtnViewPreviousFrame.Click += PART_BtnViewPreviousFrame_Click;
        PART_BtnToggleAnimation.Click += PART_BtnToggleAnimation_Click;
        PART_BtnViewNextFrame.Click += PART_BtnViewNextFrame_Click;
        PART_BtnViewLastFrame.Click += PART_BtnViewLastFrame_Click;
        PART_BtnExportFrame.Click += PART_BtnExportFrame_Click;
    }


    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);

        Viewer.PhotoFrameChanged -= Viewer_PhotoFrameChanged;

        PART_FrameTracker.RemoveHandler(PointerPressedEvent, FrameTracker_PointerPressed);
        PART_FrameTracker.RemoveHandler(PointerReleasedEvent, FrameTracker_PointerReleased);
        PART_FrameTracker.PointerCaptureLost -= FrameTracker_PointerCaptureLost;
        PART_FrameTracker.ValueChanged -= FrameTracker_ValueChanged;
        ResumePlaybackAfterDrag();

        PART_BtnViewFirstFrame.Click -= PART_BtnViewFirstFrame_Click;
        PART_BtnViewPreviousFrame.Click -= PART_BtnViewPreviousFrame_Click;
        PART_BtnToggleAnimation.Click -= PART_BtnToggleAnimation_Click;
        PART_BtnViewNextFrame.Click -= PART_BtnViewNextFrame_Click;
        PART_BtnViewLastFrame.Click -= PART_BtnViewLastFrame_Click;
        PART_BtnExportFrame.Click -= PART_BtnExportFrame_Click;
    }


    protected override void OnIgLanguageChanged()
    {
        base.OnIgLanguageChanged();
        AutomationProperties.SetName(PART_FrameTracker, ToolName);
        UpdateHotkeyTooltip();
    }


    protected override void OnIgThemeChanged(ThemePackChangedEventArgs e)
    {
        base.OnIgThemeChanged(e);
        UpdateTheme();
    }


    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (e.Property == IsLivePhotoProperty)
        {
            UpdatePlayButtonTooltip();
        }
    }


    private void Viewer_PhotoFrameChanged(ViewerControl sender, PhotoFrameChangedEventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            UpdateFrameInfo(e);
            return;
        }

        var photo = sender.Photo;
        Dispatcher.UIThread.Post(() =>
        {
            if (IsLoaded && Viewer.Photo == photo) UpdateFrameInfo(e);
        });
    }


    /// <summary>
    /// Pauses playback as soon as the user grabs the thumb.
    /// </summary>
    private void FrameTracker_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Viewer.Photo?.Bitmap is not AnimatorImpl { IsPlaying: true } animator
            || !e.GetCurrentPoint(PART_FrameTracker).Properties.IsLeftButtonPressed) return;

        _pausedForDrag = (e.Pointer, animator);
        Viewer.StopAnimator();
    }


    /// <summary>
    /// Ends the seek when the user releases the tracker.
    /// </summary>
    private void FrameTracker_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Left) ResumePlaybackAfterDrag(e.Pointer);
    }


    /// <summary>
    /// Restores playback if the drag ends without a release event.
    /// </summary>
    private void FrameTracker_PointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        ResumePlaybackAfterDrag(e.Pointer);
    }


    /// <summary>
    /// Resumes only the animation paused by this drag.
    /// </summary>
    private void ResumePlaybackAfterDrag(IPointer? pointer = null)
    {
        if (_pausedForDrag is not { } drag || (pointer is not null && pointer != drag.Pointer)) return;

        _pausedForDrag = null;
        if (Viewer.Photo?.Bitmap == drag.Animator) Viewer.StartAnimator();
    }


    /// <summary>
    /// Seeks the animation or decodes the latest requested page.
    /// </summary>
    private async void FrameTracker_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_updatingTracker || !HasMultiFrames || Viewer.Photo is not { } photo) return;

        if (photo.Bitmap is AnimatorImpl animator)
        {
            animator.Pause();
            animator.SeekToPosition(e.NewValue, photo.FrameIndex);
            return;
        }

        // A page decode can outlast several pointer moves. Only the latest target matters.
        if (_seekingPhoto == photo) return;
        var target = GetPageIndex(e.NewValue);
        if (target == photo.FrameIndex) return;

        _seekingPhoto = photo;
        try
        {
            while (IsLoaded && Viewer.Photo == photo)
            {
                await Viewer.ViewFrameAsync(target);
                var latest = GetPageIndex(PART_FrameTracker.Value);
                if (target == latest) break;
                target = latest;
            }
        }
        finally
        {
            if (_seekingPhoto == photo) _seekingPhoto = null;
        }
    }


    private async void PART_BtnViewFirstFrame_Click(object? sender, RoutedEventArgs e)
    {
        await Core.API!.RunApiAsync(API.IG_ViewFirstFrame);
    }


    private async void PART_BtnViewPreviousFrame_Click(object? sender, RoutedEventArgs e)
    {
        await Core.API!.RunApiAsync(API.IG_ViewPreviousFrame);
    }


    private async void PART_BtnToggleAnimation_Click(object? sender, RoutedEventArgs e)
    {
        await Core.API!.RunApiAsync(API.IG_ToggleImageAnimation);
    }


    private async void PART_BtnViewNextFrame_Click(object? sender, RoutedEventArgs e)
    {
        await Core.API!.RunApiAsync(API.IG_ViewNextFrame);
    }


    private async void PART_BtnViewLastFrame_Click(object? sender, RoutedEventArgs e)
    {
        await Core.API!.RunApiAsync(API.IG_ViewLastFrame);
    }


    private async void PART_BtnExportFrame_Click(object? sender, RoutedEventArgs e)
    {
        await Core.API!.RunApiAsync(API.IG_ExportImageFrames);
    }


    #endregion // Control Events



    #region Control Methods

    /// <summary>
    /// Selects the nearest page while the thumb follows the pointer continuously.
    /// </summary>
    internal static uint GetPageIndex(double position)
        => (uint)Math.Round(position, MidpointRounding.AwayFromZero);


    /// <summary>
    /// Update tool control theme.
    /// </summary>
    private void UpdateTheme()
    {
        PART_PlaybackControlBorder.Background = Core.Theme.AccentColor
            .Blend(Core.Theme.InvertedBaseColor)
            .WithAlpha(20)
            .ToBrush();
    }


    /// <summary>
    /// Updates the frame-related information for the current photo.
    /// </summary>
    private void UpdateFrameInfo(PhotoFrameChangedEventArgs? e = null)
    {
        var photo = Viewer.Photo;
        var info = GetFrameInfo(e, photo?.Metadata, photo?.FrameIndex ?? 0, Viewer.IsImageAnimating);
        HasMultiFrames = info.FrameCount > 1;
        IsLivePhoto = info.IsLivePhoto;
        CanPlay = info.CanPlay;
        IsPlaying = info.IsPlaying;
        FrameTextInfo = info.FrameTextInfo;

        if (!HasMultiFrames || photo is null || _seekingPhoto == photo) return;

        if (photo.Bitmap is AnimatorImpl animator)
        {
            if (IsPlaying && _trackerFramePending) return;

            // Every frame owns an interval, including the last frame before the loop wraps.
            var position = animator.CurrentFrame == info.FrameNumber - 1
                ? animator.FramePosition
                : info.FrameNumber - 1;
            SetTrackerPosition(position, info.FrameCount);
            if (IsPlaying) RequestTrackerFrame();
        }
        else
        {
            SetTrackerPosition(info.FrameNumber - 1, info.FrameCount - 1);
        }
    }


    /// <summary>
    /// Samples playback at the display refresh rate between image frames.
    /// </summary>
    private void RequestTrackerFrame()
    {
        if (TopLevel.GetTopLevel(this) is not { } topLevel) return;

        _trackerFramePending = true;
        topLevel.RequestAnimationFrame(OnTrackerFrame);
    }


    /// <summary>
    /// Follows the animator clock until playback stops or the tool closes.
    /// </summary>
    private void OnTrackerFrame(TimeSpan time)
    {
        _trackerFramePending = false;
        if (!IsLoaded || !HasMultiFrames || !IsPlaying
            || Viewer.Photo?.Bitmap is not AnimatorImpl { IsPlaying: true } animator) return;

        SetTrackerPosition(animator.FramePosition, animator.Frames.Length);
        RequestTrackerFrame();
    }


    /// <summary>
    /// Updates both range and position without seeking back into the viewer.
    /// </summary>
    private void SetTrackerPosition(double position, double maximum)
    {
        _updatingTracker = true;
        try
        {
            PART_FrameTracker.Maximum = maximum;
            PART_FrameTracker.Value = position;
        }
        finally
        {
            _updatingTracker = false;
        }
    }


    /// <summary>
    /// Uses the latest frame event for playback state and the displayed photo for the frame number.
    /// </summary>
    internal static (uint FrameCount, uint FrameNumber, bool IsLivePhoto, bool CanPlay, bool IsPlaying, string FrameTextInfo)
        GetFrameInfo(PhotoFrameChangedEventArgs? e, PhotoMetadata? metadata, int frameIndex, bool isAnimating = false)
    {
        var count = e?.FrameCount ?? metadata?.FrameCount ?? 0;
        var animated = e?.CanAnimate ?? metadata?.CanAnimate ?? false;
        var live = e?.IsLivePhoto ?? metadata?.IsLivePhoto ?? false;
        var playing = !live && (e?.IsAnimating ?? isAnimating);
        var number = Math.Min(count, (uint)Math.Max(0, frameIndex) + 1);
        var text = count > 0 ? $"{number} / {count}" : string.Empty;

        return (count, number, live, live || animated, playing, text);
    }


    /// <summary>
    /// Updates the hotkey text for all buttons.
    /// </summary>
    private void UpdateHotkeyTooltip()
    {
        ToolTip.SetTip(PART_BtnViewFirstFrame,
            AppAPIProvider.GetMenuTooltipText(LangId.Menu_MnuViewFirstFrame));

        ToolTip.SetTip(PART_BtnViewPreviousFrame,
            AppAPIProvider.GetMenuTooltipText(LangId.Menu_MnuViewPreviousFrame));

        UpdatePlayButtonTooltip();

        ToolTip.SetTip(PART_BtnViewNextFrame,
            AppAPIProvider.GetMenuTooltipText(LangId.Menu_MnuViewNextFrame));

        ToolTip.SetTip(PART_BtnViewLastFrame,
            AppAPIProvider.GetMenuTooltipText(LangId.Menu_MnuViewLastFrame));

        ToolTip.SetTip(PART_BtnExportFrame,
            AppAPIProvider.GetMenuTooltipText(LangId.Menu_MnuExportFrames));
    }


    /// <summary>
    /// Updates the play button tooltip, which reads as motion playback for a live photo.
    /// </summary>
    private void UpdatePlayButtonTooltip()
    {
        var textKey = IsLivePhoto ? LangId._PlayMotionVideo : LangId.Menu_MnuToggleImageAnimation;

        ToolTip.SetTip(PART_BtnToggleAnimation,
            AppAPIProvider.GetMenuTooltipText(textKey, LangId.Menu_MnuToggleImageAnimation));
    }

    #endregion // Control Methods


}


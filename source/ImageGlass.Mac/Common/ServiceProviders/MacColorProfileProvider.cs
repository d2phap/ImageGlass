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
using Avalonia.Controls;
using ImageGlass.Common.ServiceProviders;
using ImageGlass.Common.Types;

namespace ImageGlass.Mac.Common.ServiceProviders;


/// <summary>
/// Provides the ICC profile of the display the window opened on.
/// macOS color-matches the window from that display to whichever one it is moved to, so it never changes.
/// </summary>
public sealed class MacColorProfileProvider : PhDisposable, IWindowColorProfileProvider
{
    /// <summary>
    /// <inheritdoc/>
    /// </summary>
    public event TEventHandler<IWindowColorProfileProvider, ColorProfileChangedEventArgs>? Changed
    {
        // following a move would convert twice: once here, once by macOS
        add { }
        remove { }
    }


    #region Public Properties

    /// <summary>
    /// <inheritdoc/>
    /// </summary>
    public string ProfilePath => string.Empty;


    /// <summary>
    /// <inheritdoc/>
    /// </summary>
    public byte[]? ProfileData { get; private set; }


    /// <summary>
    /// <inheritdoc/>
    /// </summary>
    public bool IsHdr => false;


    /// <summary>
    /// <inheritdoc/>
    /// </summary>
    public bool IsInitialized { get; private set; } = false;

    #endregion // Public Properties



    #region Public Methods

    /// <summary>
    /// <inheritdoc/>
    /// </summary>
    public void Initialize(Window window)
    {
        if (IsInitialized) return;
        IsInitialized = true;

        // get the display the window opened on, else the main display
        var screen = window.Screens.ScreenFromWindow(window);
        var displayId = MacScreenApi.GetDisplayId(screen) ?? MacScreenApi.GetMainDisplayId();

        // load profile of the display
        ProfileData = MacScreenApi.GetColorProfileData(displayId);
    }

    #endregion // Public Methods



    #region Private Methods

    /// <summary>
    /// <inheritdoc/>
    /// </summary>
    protected override void OnDisposing()
    {
        base.OnDisposing();

        ProfileData = null;
        IsInitialized = false;
    }

    #endregion // Private Methods

}

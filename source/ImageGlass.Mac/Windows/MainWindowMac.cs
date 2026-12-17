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
using ImageGlass.Common.Windows;
using ImageGlass.Mac.Common.ServiceProviders;
using System;

namespace ImageGlass.Mac.Windows;

public partial class MainWindowMac : MainWindow
{

    protected override void UpdateBackground(bool isActive)
    {
        // Transparent bars expose the window fill. Without a native backdrop, keep
        // the same light gray whether the theme loads before or after activation.
        if (!_canUseBackdrop && !Core.Theme.Settings.IsDarkMode)
        {
            Background = DefaultInactivateBg.ToBrush();
            return;
        }

        base.UpdateBackground(isActive);
    }


    protected override void OnOpened(EventArgs e)
    {
        // before base: its UpdateDestColorProfile also re-converts a photo that is already shown
        if (Core.ColorProfileProvider is null)
        {
            Core.ColorProfileProvider = new MacColorProfileProvider();
            Core.ColorProfileProvider.Initialize(this);
        }

        base.OnOpened(e);
    }

}

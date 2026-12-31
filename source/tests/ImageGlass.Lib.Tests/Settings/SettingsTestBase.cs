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
using ImageGlass.Common.AppThemes;
using ImageGlass.Common.Localization;
using ImageGlass.Common.Photoing;
using ImageGlass.Common.ServiceProviders.Licensing;
using System;
using System.IO;
using Xunit;

namespace ImageGlass.Lib.Tests.Settings;


[CollectionDefinition(DisableParallelization = true)]
public sealed class SettingsCollection;


[Collection<SettingsCollection>]
public abstract class SettingsTestBase : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ig-settings-");
    private readonly Config _config = Core.Config;
    private readonly LicenseInfo? _license = Core.AppLicense;
    private readonly HdrToneMappingOptions _hdr = Core.HdrToneMappingConfig;
    private readonly IgTheme _theme = Core.Theme;
    private readonly Lang _language = Core.Lang;

    private protected ConfigFolders Folders { get; }
    protected string UserFile => Path.Combine(Folders.User, Config.CONFIG_USER);
    protected string DefaultFile => Path.Combine(Folders.App, Config.CONFIG_DEFAULT);
    protected string AdminFile => Path.Combine(Folders.App, Config.CONFIG_ADMIN);


    /// <summary>
    /// Keep deployment templates and the writable profile separate.
    /// </summary>
    protected SettingsTestBase()
    {
        Folders = new(_root.CreateSubdirectory("app").FullName, _root.CreateSubdirectory("profile").FullName);
        Core.AppLicense = null;
        Core.Config = new Config();
    }


    /// <summary>
    /// Read only the temporary profile, including the normal startup policy checks.
    /// </summary>
    protected Config Load(params string[] args) => Config.Load(Folders, Config.CONFIG_USER, args);


    /// <summary>
    /// Clear process-wide load diagnostics and policies before returning the original app state.
    /// </summary>
    public void Dispose()
    {
        Core.AppLicense = null;
        _ = Config.Load(Folders, "empty.json");
        Core.AppLicense = _license;
        Core.Config = _config;
        Core.HdrToneMappingConfig = _hdr;
        Core.SetTheme(_theme);
        Core.Lang = _language;
        _root.Delete(recursive: true);
        GC.SuppressFinalize(this);
    }
}

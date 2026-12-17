# v10.1.0.1219 – Faster Photo Rendering, Print Preview and the Projector Tool

| Announcements | Download Options |
| --- | --- |
| [ImageGlass 10.1 performance benchmarks](https://imageglass.org/news/imageglass-10-1-beta-now-processes-photos-6x-faster-10x-for-hdr-112) ｜ [Mirror link](https://www.patreon.com/d2phap/posts/imageglass-10-1-172986707) | [![Download ImageGlass for Windows, macOS and Linux](https://img.shields.io/github/downloads/d2phap/imageglass/10.1.0.1219/total?style=for-the-badge&label=▼%20Windows%20¦%20macOS%20¦%20Linux)](https://imageglass.org/releases) |
|  | [![Get it from Microsoft Store](https://github.com/user-attachments/assets/b9bc7697-ad71-477d-81b6-b596aeb60bce)](https://apps.microsoft.com/detail/9N33VZK3C7TH?launch=true&cid=GitHubRelease&mode=full) |

> [!IMPORTANT]
> ## 📢 [Pro Business pricing update](https://github.com/d2phap/ImageGlass/issues/2489)

## 📝 Changelog (since [v10.0.6.906](https://github.com/d2phap/ImageGlass/releases/tag/10.0.6.906))

Includes changes from [Beta 1 (10.1.0.1021)](https://github.com/d2phap/ImageGlass/releases/tag/10.1.0.1021-beta) and [Beta 2 (10.1.0.1128)](https://github.com/d2phap/ImageGlass/releases/tag/10.1.0.1128-beta).

### New
- core: Added a built-in **Print** window with live preview on Windows, macOS and Linux #604
  + Print the whole image, the visible area or a selection from the Crop tool
  + Choose a full page, a grid, standard photo sizes, wallet prints, passport photos or a contact sheet
  + Select a page range, adjust margins and orientation, and choose Fit, Fill or Actual size
  + Save as PDF or use the system print dialog
- core: Added the **Projector** tool (`P`) to show a photo on another monitor while keeping the controls on your main screen #301 #2440
  + Drag a projector between monitors and set its window mode, zoom mode and background color
  + Classic supports one projector. Pro lets you open multiple projectors, tile up to four per monitor, sync zoom and pan, and highlight the cursor
- core: Added [transition effects](https://imageglass.org/effects) for browsing and slideshows #2327
  + Set the effect and duration separately in Settings > Image and Settings > Slideshow
  + Choose Fade, Circle, Dissolve, Push or Wipe, pick an effect at random, or add custom `*.igtransition.glsl` files
- core: Added in-app updates for ImageGlass Pro on Windows (sideloaded MSIX), macOS (DMG) and Linux (AppImage and standalone Flatpak bundles)
  + Install updates from **Check for update** or turn on background downloads in Settings > General > App update (`EnableAutoInstallUpdate`)
  + When the download is verified, a badge appears on the main menu. Choose **Install update** to review the release notes and restart ImageGlass
  + Added the `IG_InstallUpdate` API to install a pending update
- core: Added an image information overlay in Settings > Layout (`ImageInfoOverlayMode`). By default, it appears in full screen and frameless mode and hides automatically #2475 #1623 #1171 #1003
- core: Added viewer scrollbars in Settings > Viewer. Set `ViewerScrollbarMode` to `Always`, `AutoHide` or `Never` (default) #2474 #1804
- core: Added `CheckerboardSize` to adjust the checkerboard cell size in Settings > Viewer #2507
- core: Added `CacheMaxFiles` in Settings > Image > Caching. The default limit is 10 images, excluding the current image
- core: Added the [`IG_ViewSiblingDirPhotos` API](https://imageglass.org/docs/app-apis#navigation) to jump directly to the next or previous sibling folder with images #2473 #256
- core: Added a **Play motion video** button to Motion Photos when the Frame navigation tool is closed #2453
- core: Added **Plugins** to the main menu for quick access to plugin settings
- win: Added **Open with** to the viewer context menu #2452
- win: Extended **Use Explorer sort order** to Directory Opus and other compatible file managers #2464 #807
- win: Added support for custom sorting of Explorer search results when **Use Explorer sort order** is off #2136
- win: Added smooth touchpad pinch-to-zoom and restored touchpad zoom sensitivity
- linux: Added touchpad pinch-to-zoom on X11
- linux: Added AppImage update metadata and a matching `.zsync` file for incremental updates #2450
- [ImageGlass.SDK 1.3.0](https://github.com/ImageGlass/SDK/releases/tag/v1.3.0)
  + Updated the plugin ABI to 1.3.0 and the SDK to .NET 11
  + Removed the SkiaSharp dependency, replaced `PixelBuffer.ToSKBitmap()` with `PixelBuffer.Scan0` and fixed a memory leak in `PixelBuffer`

### Improvements
- core: Parallelized color conversion, optimized HDR tone mapping and prepared nearby photos for display in the background
  + In the [10.1 benchmarks](https://imageglass.org/news/imageglass-10-1-beta-now-processes-photos-6x-faster-10x-for-hdr-112), average processing and rendering time for already loaded photos fell from 84 ms to 13 ms (6.6× faster). The HDR median fell from 52 ms to 5 ms (10× faster)
- core: Reduced memory use and delays when browsing RAW photos with embedded previews #2460
- core: Eliminated duplicate GPU uploads and shared image tiles between the viewer and projectors
- core: Reduced the time it takes to save PNG files
- core: The built-in decoder now opens the largest frame in ICO and CUR files, preferring higher color depth for ties #2480
- core: ImageGlass can now identify a misnamed image by its contents, including a JPEG with a `.heic` extension #2403 #2446 #2485
- core: The **Professional user** profile in Quick Setup now enables color management for images without an embedded ICC profile #2527
- core: Checkerboard cells keep the same physical size across monitors, including Projector windows #2507
- core: Added a blur effect behind overlays and labeled built-in tools with their names and icons
- core: Changed the default shortcut for **Frame navigation** from `P` to `F` and **Go to** from `F` to `Ctrl+F` (`⌘F` on macOS)
- core: Double-clicking a small image now toggles between **Scale to fit** and 100% zoom
- core: Classic users can view mouse click actions in Settings > Mouse. Editing them requires Pro
- core: Improved mouse wheel accuracy when zooming and browsing. Touchpad momentum no longer skips photos
- core: You can now select and copy image loading error details #2486
- core: Enabling a plugin opens **File formats** so you can choose which formats it handles
- core: ImageGlass reports missing plugin libraries and rejects packages that omit the library
- core: Removed **Anisotropic** interpolation due to moiré patterns when zooming out. Use `LinearMipmapLinear` instead #2478
- core: Upgraded to .NET 11, Avalonia 12.2.2, SkiaSharp 4.152.0 and Magick.NET 15.1.2 (x64) / 15.1.1 (Arm64)
- win: Matched Windows Explorer’s natural sort order for file and folder names
- linux: Improved sorting of names with a common base name, underscores or accented characters #2467
- linux: Lowered the AppImage glibc requirement from 2.38 to 2.29 #2484

### Bugfixes
- core: GIF and animated WebP files played too slowly, especially at high resolutions #2462 #2127 #1998
- core: Non-looping animations would not replay, and animations sometimes disappeared after leaving a slideshow
- core: Some images failed to load after renaming #2497
- core: You couldn’t rename or delete an animated image while viewing it #2455
- core: The viewer sometimes went blank after the current file was moved or deleted #2456
- core: File Watcher added files in the wrong order when several arrived at once
- core: Sorting by file extension ignored descending order
- core: The viewer flickered when switching folders
- core: Gallery opened at the wrong scroll position and lagged while a thumbnail tooltip was visible #2502
- core: The context menu sometimes took three right-clicks to display correctly #2510
- core: Collapsed scrollbar thumbs were hard to drag
- core: Touchscreen pinch-to-zoom stopped working after panning
- core: ImageGlass sometimes ignored the current monitor or sRGB profile, or applied the display profile twice #2516
- core: The title bar omitted some ICC v4 profile names, including Display P3 #2050
- core: HDR JPEG XL images with a gain map looked washed out and the HDR Tone Mapper was disabled
- core: Combining rotations and flips gave the wrong orientation, and switching pages could discard edits
- core: **Save as** defaulted to PNG instead of the source format or the last format used #2476
- core: Saving a single frame from a multi-frame image could fail
- core: Semi-transparent edges darkened on export
- core: **Resize image** ignored **Keep ratio proportional** in percentage mode. The tool now reports dimensions that exceed the size limit #2523 #2481
- core: ImageGlass misread dots per inch as dots per centimeter, affecting print size
- core: Tool settings were lost on the first save
- core: ImageGlass skipped codec plugins’ file signature checks and failed to try the built-in decoder when a plugin returned `Unsupported` #2505
- core: ImageGlass was slow to close when another app owned the clipboard
- win: Deleting images in quick succession could freeze ImageGlass #2513
- win: With **Load images in subfolders** enabled, ImageGlass opened the first image instead of the one selected in Explorer #2463
- win: Navigation and Gallery stopped working if ImageGlass failed to read Explorer’s sort order #2472
- win: `Ctrl+P` failed to open the print dialog for some HEIC images #2477
- win: The Microsoft Store build passed incorrect paths to external apps, affecting Motion Photo playback, printing, wallpaper and lock screen changes #2453
- win: Portable mode wrote ImageMagick cache files to `%LocalAppData%` #2503
- win: Old file associations pointed to missing extension icons after an upgrade #2457
- win: The sideloaded MSIX installer displayed the wrong version number #2451
- win: The MSI installer failed with error 2727 when installing on another partition #2487
- mac: **Current monitor profile** picked the wrong ICC profile on wide-gamut displays #2517
- mac: ImageGlass could crash while the viewer was still drawing an image
- mac: The toolbar and Gallery sometimes appeared white at startup in light mode
- linux: The main window sometimes failed to appear with the default or light theme
- linux: ImageGlass crashed after disabling or updating a plugin
- linux: Window placement and Projector layouts used the wrong working area on multi-monitor X11 desktops
- linux: Mouse wheel steps and smooth zoom were inconsistent on X11 with XInput2

### Other updates
- Updated the [APNG plugin to v1.4.1](https://github.com/d2phap/apng-imageglass-plugin/releases/tag/v1.4.1) with a fix for installation on macOS
- Updated the [WIC plugin to v1.3.0](https://github.com/d2phap/wic-imageglass-plugin/releases/tag/v1.3.0) with animated GIF and WebP support, faster RAW thumbnails and fixes for DNG and HDR images

## New Contributors
* @CNDY1390 made their first contribution in https://github.com/d2phap/ImageGlass/pull/2446
* @mahmoodvcs made their first contribution in https://github.com/d2phap/ImageGlass/pull/2481
* @AICode69 made their first contribution in https://github.com/d2phap/ImageGlass/pull/2485

**Full Changelog**: https://github.com/d2phap/ImageGlass/compare/10.0.6.906...10.1.0.1219

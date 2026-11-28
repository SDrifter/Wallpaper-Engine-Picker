<img src="assets/icon.svg" width="64" height="64" alt="">

# Wallpaper Engine Picker

Build a quick-access wallpaper collection from projects you already use in Wallpaper Engine. Sakura runs on Windows and hands each selection back to Wallpaper Engine to play on your desktop.

## Get started

1. Install and open **Wallpaper Engine** on a Windows 10 or 11 x64 PC. Subscribe to the wallpapers you want in Steam Workshop and let Steam finish downloading them.
2. Download **Wallpaper-Engine-Picker-Windows-x64.zip** from [Releases](https://github.com/SDrifter/Wallpaper-Engine-Picker/releases), extract it and double-click **Install.cmd**. The release includes its import tools and installs offline in your Windows user account. Installing from the source ZIP downloads those tools the first time.
3. In **Sakura Wallpaper Library**, search your installed projects and choose **Add to picker**. You can also apply a wallpaper in Wallpaper Engine first and choose **Add current wallpaper** in Sakura. For a project outside the detected folders, select its `project.json` with **Browse for project**.
4. Choose **Save and open picker**. Use the arrow keys or scroll to browse, **Enter** to apply, and **Esc** to close. **Manage library** or **F2** takes you back to add or remove entries. You can also open either app from the Start menu.

Open **Settings** to change the transition, speed, animated hover previews and global keyboard shortcut. Click **Set shortcut** or the current combination, press Ctrl or Alt with a letter, digit or function key, then save. Enabling a shortcut starts a small local listener. Clearing the shortcut stops it and removes its startup entry. If a Steam library is missing, verify the download in Wallpaper Engine, then click **Refresh**. Use **Find Wallpaper Engine** to select `wallpaper64.exe` or `wallpaper32.exe` if detection fails.

## Previews and desktop behavior

- Saving a new scene, web or video project captures a 1080p frame in a temporary Wallpaper Engine preview window. Keep Wallpaper Engine running until the library finishes saving. The picker caches the frame and its reveal map locally. Scenes and web wallpapers also get a four-second 1080p, 30 fps hover recording. Video wallpapers use the local source file. Only one muted preview plays at a time.
- **Outline** traces the subject first, then reveals the rest of the wallpaper. On the first import, the picker matches transparent scene layers to the rendered image. For flattened artwork, it compares colors, edges and reflections. For animations, it checks whether the same subject appears across frames. If the scan finds no clear subject, it uses Pixel spread. The scan runs locally without AI and the picker reuses the saved result on future switches. Save the library to upgrade older imports.
- Select **Outline**, **Pixel spread**, **Crossfade** or **Wipe** in Settings for the whole collection or for an individual wallpaper.
- The picker applies the same wallpaper to every monitor. Use Wallpaper Engine's separate-wallpaper-per-monitor layout. Wallpaper Engine stays in charge of playback.
- Removing an entry only removes it from the picker. Your Steam subscription and project files stay in Wallpaper Engine. Sakura stores its catalog in `%LOCALAPPDATA%\SakuraWallpaperPicker`.
- Existing compatible Sakura top bar and dock installations can use the wallpaper colors. The picker works on its own with the standard Windows desktop.

Workshop art and generated previews stay on your PC. You supply wallpapers through your own Wallpaper Engine installation. [Wallpaper Engine documentation](https://help.wallpaperengine.io/en/functionality/cli.html)

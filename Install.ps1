param([switch]$Hotkey, [switch]$NoLaunch)
$ErrorActionPreference = 'Stop'
$destination = Join-Path $env:LOCALAPPDATA 'SakuraWallpaperPicker'
if (Get-Process SakuraWallpaperPicker -ErrorAction SilentlyContinue) {
    throw 'Close Sakura Wallpaper Picker before installing.'
}
New-Item -ItemType Directory -Force -Path $destination | Out-Null
& "$PSScriptRoot/wallpaper-picker/setup-import.ps1" -Destination $destination
& "$PSScriptRoot/wallpaper-picker/build.ps1" -dest $destination
$exe = Join-Path $destination 'SakuraWallpaperPicker.exe'
$programs = [Environment]::GetFolderPath([Environment+SpecialFolder]::Programs)
$shell = New-Object -ComObject WScript.Shell
$picker = $shell.CreateShortcut((Join-Path $programs 'Sakura Wallpaper Picker.lnk'))
$picker.TargetPath = $exe
$picker.WorkingDirectory = $destination
if ($Hotkey) { $picker.Hotkey = 'CTRL+ALT+W' }
$picker.Save()
$library = $shell.CreateShortcut((Join-Path $programs 'Sakura Wallpaper Library.lnk'))
$library.TargetPath = $exe
$library.Arguments = '--library'
$library.WorkingDirectory = $destination
$library.Save()
Write-Host 'Installed Sakura Wallpaper Picker and Sakura Wallpaper Library in the Start menu.'
if (!$NoLaunch) { Start-Process -FilePath $exe -ArgumentList '--library' }

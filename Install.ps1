param([switch]$Hotkey, [switch]$NoLaunch)
$ErrorActionPreference = 'Stop'
$destination = Join-Path $env:LOCALAPPDATA 'WallpaperEnginePicker'
$legacy = Join-Path $env:LOCALAPPDATA 'SakuraWallpaperPicker'
if (!(Test-Path "$destination/WallpaperEnginePicker.exe") -and (Test-Path "$legacy/SakuraWallpaperPicker.exe")) {
    $destination = $legacy
}
if (Get-Process WallpaperEnginePicker,SakuraWallpaperPicker -ErrorAction SilentlyContinue) {
    throw 'Close Wallpaper Engine Picker before installing.'
}
New-Item -ItemType Directory -Force -Path $destination | Out-Null
$bundle = Join-Path $PSScriptRoot 'runtime.zip'
if (Test-Path -LiteralPath $bundle) {
    $runtime = Join-Path $destination 'offline-runtime'
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $prefix = [IO.Path]::GetFullPath($runtime) + [IO.Path]::DirectorySeparatorChar
    $archive = [IO.Compression.ZipFile]::OpenRead($bundle)
    try {
        foreach ($file in $archive.Entries) {
            $target = [IO.Path]::GetFullPath([IO.Path]::Combine($runtime,$file.FullName))
            if (!$target.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid runtime archive path.' }
            if ($file.Name) {
                [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
                [IO.Compression.ZipFileExtensions]::ExtractToFile($file,$target,$true)
            }
        }
    } finally { $archive.Dispose() }
    & "$runtime/python.exe" -I -c 'import cv2, numpy, win32gui, win32ui, PIL, imageio_ffmpeg'
    if ($LASTEXITCODE) { throw 'Offline import runtime failed validation.' }
} elseif (!(Test-Path -LiteralPath "$destination/offline-runtime/python.exe")) {
    & "$PSScriptRoot/wallpaper-picker/setup-import.ps1" -Destination $destination
}
& "$PSScriptRoot/wallpaper-picker/build.ps1" -dest $destination
$exe = Join-Path $destination 'WallpaperEnginePicker.exe'
if (!(Test-Path -LiteralPath $exe)) { $exe = Join-Path $destination 'SakuraWallpaperPicker.exe' }
$programs = [Environment]::GetFolderPath([Environment+SpecialFolder]::Programs)
$shell = New-Object -ComObject WScript.Shell
foreach ($pair in @(@('Sakura Wallpaper Picker','Wallpaper Engine Picker'), @('Sakura Wallpaper Library','Wallpaper Engine Picker Library'))) {
    $old = Join-Path $programs ($pair[0] + '.lnk')
    $new = Join-Path $programs ($pair[1] + '.lnk')
    if ((Test-Path -LiteralPath $old) -and !(Test-Path -LiteralPath $new) -and $shell.CreateShortcut($old).TargetPath -eq $exe) {
        Rename-Item -LiteralPath $old -NewName ($pair[1] + '.lnk')
    }
}
$picker = $shell.CreateShortcut((Join-Path $programs 'Wallpaper Engine Picker.lnk'))
$picker.TargetPath = $exe
$picker.WorkingDirectory = $destination
$oldHotkey = $picker.Hotkey
if ($oldHotkey) { $picker.Hotkey = '' }
$picker.Save()
if ($Hotkey -or $oldHotkey) {
    $combo = if ($Hotkey) { 'CTRL+ALT+W' } else { $oldHotkey }
    $register = Start-Process $exe -ArgumentList @('--shortcut',$combo) -WindowStyle Hidden -PassThru
    $register.WaitForExit()
    if ($register.ExitCode) {
        if ($oldHotkey) { $picker.Hotkey = $oldHotkey; $picker.Save() }
        Write-Warning 'That shortcut is in use. You can select another in Settings.'
    }
}
$library = $shell.CreateShortcut((Join-Path $programs 'Wallpaper Engine Picker Library.lnk'))
$library.TargetPath = $exe
$library.Arguments = '--library'
$library.WorkingDirectory = $destination
$library.Save()
Write-Host 'Installed Wallpaper Engine Picker and Wallpaper Engine Picker Library in the Start menu.'
if (!$NoLaunch) { Start-Process -FilePath $exe -ArgumentList '--library' }

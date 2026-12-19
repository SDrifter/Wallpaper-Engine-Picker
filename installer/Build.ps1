param(
    [Parameter(Mandatory)][string]$RuntimeZip,
    [Parameter(Mandatory)][version]$Version,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$Compiler = 'ISCC.exe'
)
$ErrorActionPreference = 'Stop'
$runtime = (Get-Item -LiteralPath $RuntimeZip).FullName
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
# Inno Setup still needs room below MAX_PATH for nested runtime packages.
$payload = Join-Path $temp ('wep-' + [guid]::NewGuid().ToString('N'))
try {
    & "$PSScriptRoot/../wallpaper-picker/build.ps1" -dest $payload
    if ((Get-FileHash -LiteralPath "$payload/import_art.py").Hash -ne
        (Get-FileHash -LiteralPath "$PSScriptRoot/../wallpaper-picker/import_art.py").Hash) {
        throw 'The outline scanner in the setup payload differs from the source.'
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($runtime, "$payload/offline-runtime")
    & "$payload/offline-runtime/python.exe" -I -B -c 'import cv2, numpy, win32gui, win32ui, PIL, imageio_ffmpeg'
    if ($LASTEXITCODE) { throw 'The offline runtime failed validation.' }
    & $Compiler "/DAppVersion=$Version" "/DPayload=$payload" "/O$output" "$PSScriptRoot/WallpaperEnginePicker.iss"
    if ($LASTEXITCODE) { throw 'The installer compiler reported an error.' }
} finally {
    if ((Test-Path -LiteralPath $payload) -and
        ([IO.Path]::GetDirectoryName((Resolve-Path -LiteralPath $payload).Path) -eq $temp.TrimEnd('\'))) {
        Remove-Item -LiteralPath $payload -Recurse -Force
    }
}

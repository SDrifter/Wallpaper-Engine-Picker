param([string]$Picker = $(if (Test-Path "$env:LOCALAPPDATA/WallpaperEnginePicker/WallpaperEnginePicker.exe") { "$env:LOCALAPPDATA/WallpaperEnginePicker/WallpaperEnginePicker.exe" } else { "$env:LOCALAPPDATA/SakuraWallpaperPicker/SakuraWallpaperPicker.exe" }))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Picker))
$read = $assembly.GetType('Library').GetMethod('ReadProject', [Reflection.BindingFlags]'NonPublic,Static')
$folder = Join-Path ([IO.Path]::GetTempPath()) ('picker-project-' + [guid]::NewGuid())
$project = Join-Path $folder 'project.json'
New-Item -ItemType Directory -Path $folder | Out-Null
try {
    $preview = Join-Path $folder 'preview.jpg'
    $movie = Join-Path $folder 'wallpaper.mp4'
    [IO.File]::WriteAllBytes($preview, [byte[]]@())
    [IO.File]::WriteAllBytes($movie, [byte[]]@())
    $metadata = @{title='A custom video'; type='video'; file='wallpaper.mp4'; preview='preview.jpg'}
    $metadata | ConvertTo-Json | Set-Content -Encoding UTF8 $project
    $item = $read.Invoke($null, [string[]]@($project))
    if ($item.title -ne $metadata.title -or $item.poster -ne $preview -or $item.motion -ne $movie) {
        throw 'Video metadata did not round-trip.'
    }
    $metadata.type = 'scene'
    $metadata.preview = (Resolve-Path $Picker).Path
    $metadata.Remove('title')
    $metadata | ConvertTo-Json | Set-Content -Encoding UTF8 $project
    $item = $read.Invoke($null, [string[]]@($project))
    if ($item.title -ne (Split-Path $folder -Leaf) -or $item.motion -or $item.poster) {
        throw 'Title fallback, scene preview, or external path validation failed.'
    }
    Write-Output 'Wallpaper project import checks passed.'
} finally {
    foreach ($file in @($project,$preview,$movie)) {
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
    }
    [IO.Directory]::Delete($folder)
}

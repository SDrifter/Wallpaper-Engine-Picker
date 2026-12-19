param([string]$Picker = $(if (Test-Path "$env:LOCALAPPDATA/WallpaperEnginePicker/WallpaperEnginePicker.exe") { "$env:LOCALAPPDATA/WallpaperEnginePicker/WallpaperEnginePicker.exe" } else { "$env:LOCALAPPDATA/SakuraWallpaperPicker/SakuraWallpaperPicker.exe" }))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Picker))
$read = $assembly.GetType('Library').GetMethod('ReadProject', [Reflection.BindingFlags]'NonPublic,Static')
$needs = $assembly.GetType('Library').GetMethod('NeedsArtworkIn', [Reflection.BindingFlags]'NonPublic,Static')
$mapFor = $assembly.GetType('Program').GetMethod('TransitionMap', [Reflection.BindingFlags]'NonPublic,Static')
$viewFor = $assembly.GetType('Surface').GetMethod('TransitionView', [Reflection.BindingFlags]'NonPublic,Static')

function New-PickerTestFrame([int]$Width, [int]$Height) {
    $pixels = [byte[]]::new($Width * $Height * 3)
    [Windows.Media.Imaging.BitmapSource]::Create($Width, $Height, 96, 96,
        [Windows.Media.PixelFormats]::Rgb24, $null, $pixels, $Width * 3)
}

[string]$folder = Join-Path ([IO.Path]::GetTempPath()) ('picker-project-' + [guid]::NewGuid())
$cache = $oldPoster = $oldMap = $newPoster = $newMap = $null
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

    $cache = Join-Path $folder 'imports-v4\sample'
    [IO.Directory]::CreateDirectory($cache) | Out-Null
    $item.poster = $item.photo = Join-Path $cache 'outline-frame-v3.jpg'
    $item.atlas = Join-Path $cache 'outline-v3.png'
    $item.motion = $movie
    $oldPoster = $item.poster
    $oldMap = $item.atlas
    [IO.File]::WriteAllText($oldPoster, 'v3')
    [IO.File]::WriteAllText($oldMap, 'v3')
    if (!$needs.Invoke($null, @($folder, $item))) { throw 'v3 cache was not marked for upgrade.' }
    $item.atlas = $newMap = Join-Path $cache 'outline-v4.png'
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create((New-PickerTestFrame 32 18)))
    $stream = [IO.File]::Create($newMap)
    try { $encoder.Save($stream) } finally { $stream.Dispose() }
    if (!$needs.Invoke($null, @($folder, $item))) { throw 'Mixed map and poster versions accepted.' }
    $item.poster = $item.photo = $newPoster = Join-Path $cache 'outline-frame-v4.jpg'
    [IO.File]::WriteAllText($newPoster, 'v4')
    if ($needs.Invoke($null, @($folder, $item))) { throw 'Complete v4 cache would be rebuilt.' }

    $item.Frame = New-PickerTestFrame 64 36
    if ($mapFor.Invoke($null, @($item, 'Outline')).PixelWidth -ne 32) { throw 'Aligned map rejected.' }
    $item.Frame = New-PickerTestFrame 36 64
    if ($mapFor.Invoke($null, @($item, 'Outline')).PixelWidth -ne 192) { throw 'Misaligned map accepted.' }
    if ($mapFor.Invoke($null, @($item, 'Wipe')) -or $mapFor.Invoke($null, @($item, 'Crossfade'))) {
        throw 'Non-outline transition attempted to use a map.'
    }
    foreach ($size in @(@(3440,1440),@(1080,1920),@(1600,900))) {
        $grid = [Windows.Controls.Grid]::new()
        $grid.ClipToBounds = $true
        $art = [Windows.Controls.Image]::new()
        $art.Source = New-PickerTestFrame 32 18
        $art.Width = 1920
        $art.Height = 1080
        $art.Stretch = 'Fill'
        [void]$grid.Children.Add($viewFor.Invoke($null, @($art)))
        $grid.Measure([Windows.Size]::new($size[0], $size[1]))
        $grid.Arrange([Windows.Rect]::new(0, 0, $size[0], $size[1]))
        $center = $art.TranslatePoint([Windows.Point]::new(960, 540), $grid)
        if ([Math]::Abs($center.X - $size[0]/2) -gt .01 -or [Math]::Abs($center.Y - $size[1]/2) -gt .01) {
            throw "Transition crop shifted on $($size -join 'x')."
        }
    }
    $item.atlas = $preview
    if ($needs.Invoke($null, @($folder, $item))) { throw 'Custom artwork should not be migrated.' }
    $item.atlas = $oldMap
    $item.project = Join-Path $folder 'missing.json'
    if ($needs.Invoke($null, @($folder, $item))) { throw 'Uninstalled wallpaper triggered a rescan.' }
    Write-Output 'Outline migration, cache reuse and frame alignment checks passed.'
} finally {
    foreach ($file in @($project,$preview,$movie,$oldPoster,$oldMap,$newPoster,$newMap)) {
        if ($file -and (Test-Path -LiteralPath $file)) { Remove-Item -LiteralPath $file }
    }
    if ($cache -and (Test-Path -LiteralPath $cache)) {
        [IO.Directory]::Delete($cache)
        [IO.Directory]::Delete((Split-Path $cache))
    }
    [IO.Directory]::Delete($folder)
}

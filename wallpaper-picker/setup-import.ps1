param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = 'Stop'
$uvCommand = Get-Command uv.exe -ErrorAction SilentlyContinue
if ($uvCommand) {
    $uv = $uvCommand.Source
} else {
    $tools = Join-Path $Destination 'setup-tools'
    $uv = Join-Path $tools 'uv.exe'
    if (!(Test-Path -LiteralPath $uv)) {
        New-Item -ItemType Directory -Force -Path $tools | Out-Null
        $zip = Join-Path $tools 'uv.zip'
        Invoke-WebRequest -UseBasicParsing 'https://github.com/astral-sh/uv/releases/download/0.8.22/uv-x86_64-pc-windows-msvc.zip' -OutFile $zip
        if ((Get-FileHash $zip).Hash -ne '5049375aa2a5162f132b2c1cb992e25d42d47d934cab8c174dbe6f60973dcc12') { throw 'Unexpected uv download.' }
        Expand-Archive -LiteralPath $zip -DestinationPath $tools -Force
        Remove-Item -LiteralPath $zip
    }
}
$venv = Join-Path $Destination 'import-runtime'
$python = Join-Path $venv 'Scripts/python.exe'
if (!(Test-Path -LiteralPath $python)) {
    & $uv venv --python 3.11 $venv
    if ($LASTEXITCODE) { throw 'Could not prepare Python for wallpaper imports.' }
}
& $uv pip install --python $python --index-url https://pypi.org/simple 'numpy==2.2.6' 'opencv-python-headless==4.12.0.88' 'Pillow==12.2.0' 'pywin32==311' 'imageio-ffmpeg==0.6.0'
if ($LASTEXITCODE) { throw 'Could not install the wallpaper import libraries.' }

param([string]$dest = (Join-Path $env:LOCALAPPDATA 'WallpaperEnginePicker'))
$ErrorActionPreference='Stop'
New-Item -ItemType Directory -Path $dest -Force | Out-Null
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class ShaderCompiler {
    [DllImport("d3dcompiler_47.dll",CharSet=CharSet.Ansi)]
    public static extern int D3DCompile(byte[] src, UIntPtr size, string name, IntPtr defs, IntPtr inc,
        string entry, string target, uint flags, uint flags2, out IntPtr code, out IntPtr errors);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate IntPtr Pointer(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate UIntPtr Size(IntPtr self);
    public static byte[] Bytes(IntPtr blob) {
        var table=Marshal.ReadIntPtr(blob);
        var data=(Pointer)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table,3*IntPtr.Size),typeof(Pointer));
        var size=(Size)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(table,4*IntPtr.Size),typeof(Size));
        var result=new byte[size(blob).ToUInt32()]; Marshal.Copy(data(blob),result,0,result.Length); return result;
    }
}
"@
$source=[IO.File]::ReadAllBytes((Join-Path $PSScriptRoot 'reveal.hlsl'))
$code=[IntPtr]::Zero
$errorBlob=[IntPtr]::Zero
$result=[ShaderCompiler]::D3DCompile($source,[UIntPtr]::new([uint32]$source.Length),'reveal',[IntPtr]::Zero,[IntPtr]::Zero,'main','ps_2_0',0,0,[ref]$code,[ref]$errorBlob)
if($result -ne 0){throw [Text.Encoding]::UTF8.GetString([ShaderCompiler]::Bytes($errorBlob))}
[IO.File]::WriteAllBytes("$dest/reveal.ps",[ShaderCompiler]::Bytes($code))
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$refs=@('WindowsBase','PresentationCore','PresentationFramework') | ForEach-Object { "/r:$fx\WPF\$_.dll" }
$pickerName = if (Test-Path -LiteralPath "$dest/SakuraWallpaperPicker.exe") { 'SakuraWallpaperPicker.exe' } else { 'WallpaperEnginePicker.exe' }
& "$fx/csc.exe" /nologo /optimize+ /codepage:65001 /target:winexe /platform:x64 /r:Microsoft.CSharp.dll "/resource:$PSScriptRoot\Settings.xaml,Settings.xaml" "/resource:$PSScriptRoot\LibraryTheme.xaml,LibraryTheme.xaml" "/out:$dest\$pickerName" $refs /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Xaml.dll "$PSScriptRoot\Settings.cs" "$PSScriptRoot\Picker.cs" "$PSScriptRoot\Library.cs"
if($LASTEXITCODE){throw 'Picker build failed'}
Copy-Item -LiteralPath "$PSScriptRoot/import_art.py" -Destination $dest -Force

$helper = Join-Path $dest 'PickerShortcut.exe'
$nextHelper = Join-Path $dest 'PickerShortcut.new.exe'
& "$fx/csc.exe" /nologo /optimize+ /target:winexe /platform:x64 "/out:$nextHelper" /r:System.Windows.Forms.dll "$PSScriptRoot\PickerShortcut.cs"
if ($LASTEXITCODE) { throw 'Shortcut build failed' }
if (Test-Path -LiteralPath $helper) {
    $startupLink = Join-Path ([Environment]::GetFolderPath('Startup')) 'Wallpaper Engine Picker Shortcut.lnk'
    $active = Get-Process PickerShortcut -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $helper }
    if ($active) {
        $stop = Start-Process $helper -ArgumentList '0' -WindowStyle Hidden -PassThru -Wait
        if ($stop.ExitCode -or !$active.WaitForExit(3000)) { throw 'Could not update the active shortcut listener.' }
    }
    try { Copy-Item -LiteralPath $nextHelper -Destination $helper -Force }
    finally {
        if ($active -and (Test-Path -LiteralPath $startupLink)) {
            $link = (New-Object -ComObject WScript.Shell).CreateShortcut($startupLink)
            Start-Process $helper -ArgumentList $link.Arguments -WindowStyle Hidden
        }
    }
    Remove-Item -LiteralPath $nextHelper
} else { Move-Item -LiteralPath $nextHelper -Destination $helper }

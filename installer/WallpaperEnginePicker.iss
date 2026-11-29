[Setup]
AppId=WallpaperEnginePicker
AppName=Wallpaper Engine Picker
AppVersion={#AppVersion}
AppPublisher=SDrifter
AppPublisherURL=https://github.com/SDrifter/Wallpaper-Engine-Picker
DefaultDirName={code:InstallDirectory}
DefaultGroupName=Wallpaper Engine Picker
DisableProgramGroupPage=yes
AllowNoIcons=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
MinVersion=10.0
WizardStyle=modern
OutputBaseFilename=Wallpaper-Engine-Picker-Setup-x64
Compression=lzma2/fast
SolidCompression=yes
UninstallDisplayIcon={app}\{code:PickerName}

[Files]
Source: "{#Payload}\WallpaperEnginePicker.exe"; DestDir: "{app}"; DestName: "{code:PickerName}"; Flags: ignoreversion
Source: "{#Payload}\PickerShortcut.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\reveal.ps"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\import_art.py"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\offline-runtime\*"; DestDir: "{app}\offline-runtime"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{userprograms}\Wallpaper Engine Picker"; Filename: "{app}\{code:PickerName}"; Check: not WizardNoIcons
Name: "{userprograms}\Wallpaper Engine Picker Library"; Filename: "{app}\{code:PickerName}"; Parameters: "--library"; Check: not WizardNoIcons

[Run]
Filename: "{app}\{code:PickerName}"; Parameters: "--library"; Description: "Open the wallpaper library"; Flags: postinstall nowait skipifsilent

[Code]
function InstallDirectory(Param: String): String;
var Legacy: String;
begin
  Result := ExpandConstant('{localappdata}\WallpaperEnginePicker');
  Legacy := ExpandConstant('{localappdata}\SakuraWallpaperPicker');
  if not FileExists(Result + '\WallpaperEnginePicker.exe') and FileExists(Legacy + '\SakuraWallpaperPicker.exe') then
    Result := Legacy;
end;

function PickerName(Param: String): String;
begin
  Result := 'WallpaperEnginePicker.exe';
  if FileExists(ExpandConstant('{app}\SakuraWallpaperPicker.exe')) then
    Result := 'SakuraWallpaperPicker.exe';
end;

function StartupLink: String;
begin
  Result := ExpandConstant('{userstartup}\Wallpaper Engine Picker Shortcut.lnk');
end;

function ShortcutCode: Integer;
var Shell, Link: Variant;
begin
  Result := 0;
  if not FileExists(StartupLink) then exit;
  Shell := CreateOleObject('WScript.Shell');
  Link := Shell.CreateShortcut(StartupLink);
  if CompareText(Link.TargetPath, ExpandConstant('{app}\PickerShortcut.exe')) = 0 then
    Result := StrToIntDef(Link.Arguments, 0);
end;

function StopListener: Boolean;
var Code: Integer;
begin
  Result := True;
  if FileExists(ExpandConstant('{app}\PickerShortcut.exe')) then
    Result := Exec(ExpandConstant('{app}\PickerShortcut.exe'), '0', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if not StopListener then Result := 'Close the Wallpaper Engine Picker shortcut listener and retry.';
end;

procedure CurStepChanged(Step: TSetupStep);
var Code, ExitCode: Integer;
begin
  if Step = ssPostInstall then begin
    Code := ShortcutCode;
    if (Code > 0) and (Code <= 2047) then
      Exec(ExpandConstant('{app}\PickerShortcut.exe'), IntToStr(Code), '', SW_HIDE, ewNoWait, ExitCode);
  end;
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  if Step = usUninstall then begin
    StopListener;
    if ShortcutCode <> 0 then DeleteFile(StartupLink);
  end;
end;

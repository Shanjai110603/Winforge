; WinForge Windows 11 PowerTools - Official Inno Setup Script
; Generates standalone Setup executable (WinForge-Setup-v1.0.0-x64.exe)

#define MyAppName "WinForge PowerTools"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "WinForge Open Source Team"
#define MyAppURL "https://github.com/shanjai110603/winforge"
#define MyAppExeName "WinForge.App.exe"

[Setup]
; App Identity
AppId={{D37F26E1-4190-4DFB-822C-4BA7A56F9F24}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}

; Install Locations & Permissions
DefaultDirName={autopf}\WinForge
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=commandline

; Output Executable
OutputDir=..\dist
OutputBaseFilename=WinForge-Setup-v1.0.0-x64
SetupIconFile=..\src\WinForge.App\Assets\AppIcon.ico
UninstallDisplayIcon={app}\{#MyAppExeName}

; Compression & 64-bit Architecture
Compression=lzma2/ultra64
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

; Modern Visual Style
WizardStyle=modern
DisableProgramGroupPage=yes
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "startup"; Description: "Start WinForge in the background with Windows"; GroupDescription: "System Integration:"; Flags: unchecked

[Files]
; Distribute all files packaged in the portable directory
Source: "..\dist\WinForge-Portable-win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[InstallDelete]
; Earlier versions started from here, where the app's own setting could not turn it off
Type: files; Name: "{userstartup}\{#MyAppName}.lnk"

[Registry]
; The same entry as "Start with Windows" in the app's settings, so either can change it
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "WinForge"; ValueData: """{app}\{#MyAppExeName}"" --minimized"; Tasks: startup
; Written by the app's settings. Without the app they would only give errors.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "WinForge"; Flags: uninsdeletevalue dontcreatekey
Root: HKCU; Subkey: "Software\Classes\*\shell\WinForge"; ValueType: none; Flags: uninsdeletekey dontcreatekey
Root: HKCU; Subkey: "Software\Classes\*\shell\WinForgeHash"; ValueType: none; Flags: uninsdeletekey dontcreatekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\WinForge"; ValueType: none; Flags: uninsdeletekey dontcreatekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\WinForgeRename"; ValueType: none; Flags: uninsdeletekey dontcreatekey
Root: HKCU; Subkey: "Software\Classes\Directory\Background\shell\WinForge"; ValueType: none; Flags: uninsdeletekey dontcreatekey
; Register WinForge in Windows Run dialog (Win+R > winforge)
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\{#MyAppExeName}"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\winforge.exe"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Microsoft\Windows\CurrentVersion\App Paths\{#MyAppExeName}"; ValueType: string; ValueName: "Path"; ValueData: "{app}"; Flags: uninsdeletekey

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[Code]
function InitializeSetup(): Boolean;
var
  ResultCode: Integer;
begin
  Exec('taskkill.exe', '/f /im WinForge.App.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec('taskkill.exe', '/f /im WinForge.Broker.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Result := True;
end;

function InitializeUninstall(): Boolean;
var
  ResultCode: Integer;
begin
  Exec('taskkill.exe', '/f /im WinForge.App.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec('taskkill.exe', '/f /im WinForge.Broker.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Result := True;
end;


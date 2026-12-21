; VaultKeeper installer (Inno Setup 6). Built by release.bat from the files in publish\win-x64.
#define AppVersion "1.7.0"
#define AppLabel "b1.7"

[Setup]
AppId={{8F5B0E3A-6C2D-4E1F-9A7B-2D4C6E8F1A3B}
AppName=VaultKeeper
AppVersion={#AppVersion}
AppVerName=VaultKeeper {#AppLabel}
AppPublisher=WinCtrlAltDel
AppPublisherURL=https://github.com/winctrlaltdel/VaultKeeper
AppSupportURL=https://github.com/winctrlaltdel/VaultKeeper
VersionInfoVersion={#AppVersion}
; Per-user install: no admin rights needed (the Firefox connection is per-user too).
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
DefaultDirName={autopf}\VaultKeeper
DefaultGroupName=VaultKeeper
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=VaultKeeper-Setup-{#AppLabel}
SetupIconFile=..\Assets\VaultKeeper.ico
UninstallDisplayIcon={app}\VaultKeeper.exe
UninstallDisplayName=VaultKeeper
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\publish\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\VaultKeeper"; Filename: "{app}\VaultKeeper.exe"
Name: "{autodesktop}\VaultKeeper"; Filename: "{app}\VaultKeeper.exe"; Tasks: desktopicon

[Registry]
; Remove the Firefox connection on uninstall (VaultKeeper creates it from its Firefox auto-login dialog).
Root: HKCU; Subkey: "Software\Mozilla\NativeMessagingHosts\com.vaultkeeper.bridge"; Flags: uninsdeletekey dontcreatekey

[Run]
Filename: "{app}\VaultKeeper.exe"; Description: "{cm:LaunchProgram,VaultKeeper}"; Flags: nowait postinstall skipifsilent
; Help → Check for updates runs this installer with /SILENT /RELAUNCH=1: reopen VaultKeeper afterwards.
Filename: "{app}\VaultKeeper.exe"; Flags: nowait; Check: ShouldRelaunch

[UninstallDelete]
; The vault itself (%LOCALAPPDATA%\VaultKeeper) is kept on purpose; only the Firefox host manifest goes.
Type: files; Name: "{localappdata}\VaultKeeper\firefox-native-host.json"

[Code]
function ShouldRelaunch: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:relaunch|0}') = '1');
end;

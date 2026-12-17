; Installer FotoZoom (Inno Setup 6)
; Build:  installer\build.ps1   (publish app + compile installer)

#define AppName      "FotoZoom"
#define AppVersion   "1.6.3"
#define AppPublisher "Sandy Mind"
#define AppExe       "FotoZoom.exe"
#define ProgId       "SandyMind.FotoZoom.Image"
#define CapKey       "Software\Sandy Mind\FotoZoom\Capabilities"
#define BinDir       "..\bin\Release\net472"
#define Assets       "..\assets"

[Setup]
AppId={{D82A7144-3D0D-4A54-A3C7-27896419ABB8}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppCopyright=Ã‚Â© 2026 {#AppPublisher}
VersionInfoVersion={#AppVersion}.0
VersionInfoCompany={#AppPublisher}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Setup

; Per-user by default (no admin prompt); the user can choose "all users" in the first dialog.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
DefaultDirName={autopf}\{#AppPublisher}\{#AppName}
DisableProgramGroupPage=yes
DisableWelcomePage=no
DisableReadyPage=no
; Windows 10 1803+ ships .NET Framework 4.7.2, so no runtime download is needed.
MinVersion=10.0.17134

OutputDir=Output
OutputBaseFilename=FotoZoom-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes

WizardStyle=modern
SetupIconFile={#Assets}\FotoZoom.ico
WizardImageFile={#Assets}\wizard-large-100.bmp,{#Assets}\wizard-large-125.bmp,{#Assets}\wizard-large-150.bmp,{#Assets}\wizard-large-200.bmp
WizardSmallImageFile={#Assets}\wizard-small-100.bmp,{#Assets}\wizard-small-125.bmp,{#Assets}\wizard-small-150.bmp,{#Assets}\wizard-small-200.bmp
WizardImageStretch=no
WizardImageBackColor=$0A0A08
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}

ChangesAssociations=yes
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
en.TaskContextMenu=Add "Open with FotoZoom" to the right-click menu of pictures
en.TaskDesktop=Create a desktop shortcut
en.RunDefaultApps=Make FotoZoom my default photo viewer (opens Windows Default Apps)
en.RunApp=Open a photo with FotoZoom now
en.GroupShortcuts=Shortcuts:
en.GroupIntegration=Windows integration:

[Tasks]
Name: "contextmenu"; Description: "{cm:TaskContextMenu}"; GroupDescription: "{cm:GroupIntegration}"
Name: "desktopicon"; Description: "{cm:TaskDesktop}"; GroupDescription: "{cm:GroupShortcuts}"; Flags: unchecked

[Files]
Source: "{#BinDir}\{#AppExe}";        DestDir: "{app}"; Flags: ignoreversion
Source: "{#BinDir}\{#AppExe}.config"; DestDir: "{app}"; Flags: ignoreversion
; Screensaver Windows = salinan exe yang sama dengan ekstensi .scr
Source: "{#BinDir}\{#AppExe}";        DestDir: "{app}"; DestName: "FotoZoom.scr"; Flags: ignoreversion
Source: "{#BinDir}\{#AppExe}.config"; DestDir: "{app}"; DestName: "FotoZoom.scr.config"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; Comment: "Open photos with smooth zoom"
Name: "{autodesktop}\{#AppName}";  Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; ProgID used by every supported picture type.
Root: HKA; Subkey: "Software\Classes\{#ProgId}"; ValueType: string; ValueName: ""; ValueData: "Picture (FotoZoom)"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\{#ProgId}\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#AppExe},0"
Root: HKA; Subkey: "Software\Classes\{#ProgId}\shell\open"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "{#AppName}"
Root: HKA; Subkey: "Software\Classes\{#ProgId}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""

; "Open with" list entry for the exe itself.
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "{#AppName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#AppExe},0"
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""

; Registered application: makes FotoZoom selectable in Settings > Apps > Default apps.
Root: HKA; Subkey: "Software\Sandy Mind\FotoZoom"; Flags: uninsdeletekey
Root: HKA; Subkey: "{#CapKey}"; ValueType: string; ValueName: "ApplicationName"; ValueData: "{#AppName}"
Root: HKA; Subkey: "{#CapKey}"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Lightweight photo viewer with smooth zoom by {#AppPublisher}"
Root: HKA; Subkey: "{#CapKey}"; ValueType: string; ValueName: "ApplicationIcon"; ValueData: "{app}\{#AppExe},0"
Root: HKA; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "{#AppName}"; ValueData: "{#CapKey}"; Flags: uninsdeletevalue

; Right-click "Open with FotoZoom" on every picture type Windows knows.
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\image\shell\FotoZoom"; ValueType: string; ValueName: ""; ValueData: "Open with FotoZoom"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\image\shell\FotoZoom"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\{#AppExe},0"; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\image\shell\FotoZoom\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""; Tasks: contextmenu

; Per-extension entries (Open with list + Default apps capability).
#dim Ext[12] {".jpg", ".jpeg", ".jfif", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".heif", ".ico"}
#define i
#sub EmitExt
Root: HKA; Subkey: "Software\Classes\{#Ext[i]}\OpenWithProgids"; ValueType: string; ValueName: "{#ProgId}"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\Applications\{#AppExe}\SupportedTypes"; ValueType: string; ValueName: "{#Ext[i]}"; ValueData: ""
Root: HKA; Subkey: "{#CapKey}\FileAssociations"; ValueType: string; ValueName: "{#Ext[i]}"; ValueData: "{#ProgId}"
#endsub
#for {i = 0; i < DimOf(Ext); i++} EmitExt

[Run]
Filename: "ms-settings:defaultapps"; Description: "{cm:RunDefaultApps}"; Flags: postinstall shellexec skipifsilent unchecked
Filename: "{app}\{#AppExe}"; Description: "{cm:RunApp}"; Flags: postinstall nowait skipifsilent unchecked

[UninstallDelete]
; Salinan screensaver per-pengguna (dibuat aplikasi saat dipasang tanpa izin admin)
Type: filesandordirs; Name: "{localappdata}\Programs\FotoZoomSaver"

[Code]
// Saat uninstall: matikan screensaver Windows bila yang aktif adalah FotoZoom, agar tidak menunjuk file yang hilang.
// (Salinan di System32, bila ada, tidak bisa dihapus uninstaller per-pengguna; tanpa entri registri ia tidak dipakai.)
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Cur: String;
begin
  if CurUninstallStep = usUninstall then
    if RegQueryStringValue(HKCU, 'Control Panel\Desktop', 'SCRNSAVE.EXE', Cur) then
      if Pos('fotozoom.scr', Lowercase(Cur)) > 0 then
        RegDeleteValue(HKCU, 'Control Panel\Desktop', 'SCRNSAVE.EXE');
end;
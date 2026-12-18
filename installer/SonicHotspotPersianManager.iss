; Inno Setup 6 script – built by .github/workflows/release.yml
; Local build:  ISCC /DAppVersion=1.0.0 installer\SonicHotspotPersianManager.iss   (after: dotnet publish ... -o publish)
#define AppName "Sonic Hotspot Persian Manager"
#define AppExe  "SonicHotspotPersianManager.exe"
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

[Setup]
AppId={{6F1D2C8A-3B54-4E0E-9A57-5E0D1B7C4A21}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Sonic Hotspot
DefaultDirName={autopf}\Sonic Hotspot\Persian Manager
DefaultGroupName=Sonic Hotspot
DisableProgramGroupPage=yes
OutputDir=..\artifacts
OutputBaseFilename=SonicHotspotPersianManager-{#AppVersion}-setup
SetupIconFile=..\src\SonicHotspot.App\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
; the app keeps backups of original game files in %LocalAppData%\SonicHotspot – uninstalling the app never deletes them

[Languages]
Name: "farsi"; MessagesFile: "Farsi.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\publish\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

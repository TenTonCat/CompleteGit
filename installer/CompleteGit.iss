; Inno Setup 6 script for CompleteGit. Build with installer\build.ps1, which publishes the app into
; installer\out\app and passes AppVersion.

#define AppName "CompleteGit"
#define AppExe "CompleteGit.exe"
#define DotNetMajor "10"
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

[Setup]
AppId={{D5C07B5A-8533-4EC6-8E65-EF4CF74F9189}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Ten Ton Cat
AppPublisherURL=https://www.tentoncat.com/software/
AppSupportURL=https://github.com/TenTonCat/CompleteGit/issues
AppUpdatesURL=https://github.com/TenTonCat/CompleteGit/releases
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=out
OutputBaseFilename=CompleteGit-Setup-{#AppVersion}
SetupIconFile=..\Assets\CompleteGit.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; ignoreversion: the app is replaced as a whole on upgrade
Source: "out\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; AppUserModelID: "TenTonCat.CompleteGit"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon; AppUserModelID: "TenTonCat.CompleteGit"

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; the app runs from copies under %LOCALAPPDATA%\CompleteGit\run (see Updater.cs); settings elsewhere are kept
Type: filesandordirs; Name: "{localappdata}\CompleteGit\run"

#include "dotnet-desktop-runtime.iss"

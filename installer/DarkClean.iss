; Inno Setup script for DarkClean.
; Build it with: powershell -ExecutionPolicy Bypass -File .\scripts\build-installer.ps1
; The script publishes the exe first, keeps the version below in step with DarkClean.csproj,
; and then compiles this file.
;
; Everything here is literal on purpose: no preprocessor variables and no inline preprocessor
; directives, so the required [Setup] values are read the same way by Inno Setup 6 and 7.

[Setup]
AppId={{6F1C7A24-9E3B-4B57-8C1D-2A9F5D3E7B14}
AppName=DarkClean
AppVersion=1.0.2
AppVerName=DarkClean 1.0.2
AppPublisher=A7 Studio
AppPublisherURL=https://github.com/ahmedramadan0a7/DarkClean
AppSupportURL=https://github.com/ahmedramadan0a7/DarkClean
AppUpdatesURL=https://github.com/ahmedramadan0a7/DarkClean
AppCopyright=Copyright (C) 2026 A7 Studio
DefaultDirName={localappdata}\Programs\DarkClean
DefaultGroupName=DarkClean
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\artifacts
OutputBaseFilename=DarkClean-Setup-1.0.2
SetupIconFile=..\Assets\DarkClean.ico
UninstallDisplayIcon={app}\DarkClean.exe
UninstallDisplayName=DarkClean
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
MinVersion=10.0
CloseApplications=yes
RestartApplications=no
AllowNoIcons=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "arabic"; MessagesFile: "compiler:Languages\Arabic.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\artifacts\win-x64\DarkClean.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\DarkClean"; Filename: "{app}\DarkClean.exe"
Name: "{group}\{cm:UninstallProgram,DarkClean}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\DarkClean"; Filename: "{app}\DarkClean.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\DarkClean.exe"; Description: "{cm:LaunchProgram,DarkClean}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

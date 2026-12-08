; Setup für Streamer Mode: pro Benutzer, ohne Admin-Rechte (wie bei MorniLAN).
; Bauen: der Workflow „Release“ (oder lokal: ISCC /DAppVersion=1.2.3 /DSourceDir=..\out installer\StreamerMode.iss)

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\out"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

[Setup]
AppId={{8C2E4F71-5A3B-4D9E-B6C1-2F7A9E0D4B58}
AppName=Streamer Mode
AppVersion={#AppVersion}
AppVerName=Streamer Mode {#AppVersion}
AppPublisher=pmornhart
AppPublisherURL=https://github.com/pmornhart/Streamer-Mode
AppSupportURL=https://github.com/pmornhart/Streamer-Mode/issues
DefaultDirName={localappdata}\Programs\Streamer Mode
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir={#OutputDir}
OutputBaseFilename=StreamerMode-Setup-{#AppVersion}
SetupIconFile=..\assets\StreamerMode.ico
UninstallDisplayIcon={app}\StreamerMode.exe
UninstallDisplayName=Streamer Mode
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[Tasks]
Name: "desktopicon"; Description: "Verknüpfung auf dem Desktop"
Name: "autostart"; Description: "Mit Windows starten (läuft unsichtbar im Infobereich)"; Flags: unchecked

[Files]
Source: "{#SourceDir}\StreamerMode.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\Update.cmd"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Streamer Mode"; Filename: "{app}\StreamerMode.exe"
Name: "{autodesktop}\Streamer Mode"; Filename: "{app}\StreamerMode.exe"; Tasks: desktopicon

[Registry]
; Gleicher Eintrag wie der Schalter „Mit Windows starten“ in der App.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "StreamerMode"; ValueData: """{app}\StreamerMode.exe"" --minimized"; Tasks: autostart; Flags: uninsdeletevalue

[Run]
Filename: "{app}\StreamerMode.exe"; Description: "Streamer Mode starten"; Flags: postinstall nowait skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/IM StreamerMode.exe /F"; Flags: runhidden; RunOnceId: "StopApp"

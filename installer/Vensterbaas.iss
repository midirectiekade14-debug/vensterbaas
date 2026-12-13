; Installer per gebruiker, zonder beheerdersrechten. Bouwen: tools\publiceer.ps1.
; Stil installeren:  Vensterbaas-setup-x.exe /VERYSILENT /SUPPRESSMSGBOXES [/TASKS="autostart"]
; Stil verwijderen:  "%LOCALAPPDATA%\Programs\Vensterbaas\unins000.exe" /VERYSILENT /SUPPRESSMSGBOXES
#ifndef Versie
  #define Versie "0.1.0"
#endif

[Setup]
AppId={{8B0F5C1E-4D7A-4E0B-9C43-6B0E2A7D51F9}
AppName=Vensterbaas
AppVersion={#Versie}
DefaultDirName={localappdata}\Programs\Vensterbaas
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
UninstallDisplayIcon={app}\Vensterbaas.exe
OutputDir=..\artifacts\installer
OutputBaseFilename=Vensterbaas-setup-{#Versie}
Compression=lzma2
SolidCompression=yes

[Languages]
Name: "nl"; MessagesFile: "compiler:Languages\Dutch.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "autostart"; Description: "Vensterbaas starten met Windows"; Flags: unchecked

[Files]
Source: "..\artifacts\publish\Vensterbaas.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\Vensterbaas"; Filename: "{app}\Vensterbaas.exe"

[Registry]
; Zelfde waarde als "Starten met Windows" in het traymenu.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Vensterbaas"; ValueData: """{app}\Vensterbaas.exe"""; Tasks: autostart

[Run]
Filename: "{app}\Vensterbaas.exe"; Description: "Vensterbaas nu starten"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM Vensterbaas.exe"; Flags: runhidden; RunOnceId: "StopVensterbaas"

[Code]
// Autostart altijd weghalen, ook als die via het traymenu is aangezet. De gegevensmap (%APPDATA%\Vensterbaas) blijft staan.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Vensterbaas');
end;

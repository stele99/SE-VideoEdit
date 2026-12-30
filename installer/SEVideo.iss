; Aufruf: iscc /DVersion=1.0.0 /DQuelle=<Ordner mit SEVideo.exe> installer\SEVideo.iss
#ifndef Version
  #define Version "1.0.0"
#endif
#ifndef Quelle
  #define Quelle "..\dist\SEVideo"
#endif

[Setup]
AppId={{6E0B7B52-93B4-4C0E-9C55-2D1E8A7F4C31}
AppName=SEVideo
AppVersion={#Version}
AppPublisher=stele99
AppPublisherURL=https://github.com/stele99/SE-VideoEdit
AppSupportURL=https://github.com/stele99/SE-VideoEdit/issues
DefaultDirName={autopf}\SEVideo
DisableProgramGroupPage=yes
; Installation nur für den angemeldeten Benutzer, keine Administratorrechte nötig
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
LicenseFile=..\LICENSE
SetupIconFile=..\src\SEVideo\app.ico
UninstallDisplayIcon={app}\SEVideo.exe
OutputDir=..\dist\setup
OutputBaseFilename=SEVideo-Setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ChangesAssociations=yes
CloseApplications=yes

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#Quelle}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "..\THIRD-PARTY.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\SEVideo"; Filename: "{app}\SEVideo.exe"
Name: "{autodesktop}\SEVideo"; Filename: "{app}\SEVideo.exe"; Tasks: desktopicon

[Registry]
Root: HKA; Subkey: "Software\Classes\.sevideo"; ValueType: string; ValueData: "SEVideo.Projekt"; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\SEVideo.Projekt"; ValueType: string; ValueData: "SEVideo-Projekt"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SEVideo.Projekt\DefaultIcon"; ValueType: string; ValueData: "{app}\SEVideo.exe,0"
Root: HKA; Subkey: "Software\Classes\SEVideo.Projekt\shell\open\command"; ValueType: string; ValueData: """{app}\SEVideo.exe"" ""%1"""

[Run]
Filename: "{app}\SEVideo.exe"; Description: "{cm:LaunchProgram,SEVideo}"; Flags: nowait postinstall skipifsilent

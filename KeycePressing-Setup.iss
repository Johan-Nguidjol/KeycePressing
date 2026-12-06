#define AppName "Keyce Pressing"
#define AppVersion "1.0.0"
#define AppPublisher "Keyce Pressing"
#define AppExe "Pressing.Lan.Desktop\dist-admin-email-settings\Pressing.Lan.Desktop.exe"
#define AppIcon "assets\keyce-pressing.ico"
#define WizardSmallBmp "assets\keyce-wizard-small.bmp"

[Setup]
AppId={{20F10E66-5DD3-4036-9F49-82842F28112E}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={localappdata}\Programs\Keyce Pressing
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableWelcomePage=no
PrivilegesRequired=lowest
OutputDir=.
OutputBaseFilename=KeycePressing-Setup
SetupIconFile={#AppIcon}
UninstallDisplayIcon={app}\assets\keyce-pressing.ico
WizardSmallImageFile={#WizardSmallBmp}
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"

[Tasks]
Name: "desktopicon"; Description: "Créer un raccourci sur le Bureau"; GroupDescription: "Raccourcis supplémentaires :"

[Files]
Source: "{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#AppIcon}"; DestDir: "{app}\assets"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\Pressing.Lan.Desktop.exe"; IconFilename: "{app}\assets\keyce-pressing.ico"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\Pressing.Lan.Desktop.exe"; IconFilename: "{app}\assets\keyce-pressing.ico"; Tasks: desktopicon

[Run]
Filename: "{app}\Pressing.Lan.Desktop.exe"; Description: "{cm:LaunchProgram,{#StringChange(AppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

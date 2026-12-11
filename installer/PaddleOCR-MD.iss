#define MyAppName "PaddleOCR-VL Markdown Assistant"
#define MyAppVersion "1.0.0"
#define MyAppExeName "PaddleOCR-MD.exe"
#define PublishDir "..\publish\win-x64"

[Setup]
AppId={{8E92D674-5C41-4A12-9A55-7E47D9F31B01}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
DefaultDirName={localappdata}\Programs\PaddleOCR-MD
DefaultGroupName={#MyAppName}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
OutputBaseFilename=PaddleOCR-MD-Setup-{#MyAppVersion}
SetupIconFile=..\src\App\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\PaddleOCR-VL Settings & Updater"; Filename: "{app}\{#MyAppExeName}"; Parameters: "--settings"
Name: "{group}\Run Hardware Setup Wizard"; Filename: "{app}\{#MyAppExeName}"; Parameters: "--setup"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"

[Run]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--register-menu"; Flags: runhidden waituntilterminated
Filename: "{app}\{#MyAppExeName}"; Parameters: "--setup"; Description: "Launch Hardware Setup Wizard now"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--unregister-menu"; Flags: runhidden waituntilterminated; RunOnceId: "UnregisterHkcuMenu"

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\PaddleOCR-MD"

; Inno Setup 6 script for Folio Scan Studio - public edition (Windows x64)
;
; Build the self-contained publish folder first:
;   dotnet publish src\Folio.App\Folio.App.csproj -c Release -p:Platform=x64 -r win-x64 --self-contained true -o artifacts\publish\win-x64
; Then compile this script:
;   "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer\Folio.iss
; The setup program is written to artifacts\installer\Folio-Setup-<version>.exe.
; The version can be overridden from the command line, for example /DMyAppVersion=1.2.3.

#ifndef MyAppVersion
  #define MyAppVersion "1.0.1"
#endif
#define MyAppName "Folio Scan Studio"
#define MyAppPublisher "Folio"
#define MyAppExeName "Folio.exe"
#define PublishDir "..\artifacts\publish\win-x64"
#define OutputDir "..\artifacts\installer"

#if !FileExists(AddBackslash(SourcePath) + PublishDir + "\" + MyAppExeName)
  #error The publish folder is missing. Run "dotnet publish src\Folio.App\Folio.App.csproj -c Release -p:Platform=x64 -r win-x64 --self-contained true -o artifacts\publish\win-x64" first.
#endif

[Setup]
AppId={{1B0E5757-34B4-48ED-B061-DC7E1E26E1F6}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}.0
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription=Folio Scan Studio installer
DefaultDirName={autopf}\Folio
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
DisableDirPage=no
; Folio is a per-user app: installing needs no administrator rights and the
; default folder is %LocalAppData%\Programs\Folio.
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#OutputDir}
OutputBaseFilename=Folio-Setup-{#MyAppVersion}
SetupIconFile=..\src\Folio.App\Assets\folio.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
SetupLogging=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "arabic"; MessagesFile: "compiler:Languages\Arabic.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autoprograms}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

; The library and settings in %LocalAppData%\Folio Studio are intentionally left
; in place on uninstall so folios and cloud settings survive an upgrade or reinstall.

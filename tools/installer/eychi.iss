; Eychi Inno Setup installer template (Part 25)
; Build release files first:
;   dotnet publish app\Eychi\Eychi.csproj -c Release -r win-x64 --self-contained true -o dist\Eychi\bin\app
; Sign binaries with your OV/EV code-signing certificate BEFORE compiling installer (never commit certs/passwords):
;   signtool sign /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 /a dist\Eychi\bin\app\Eychi.exe
; Then compile with Inno Setup 6 (ISCC.exe tools\installer\eychi.iss)

#define AppName "Eychi"
#define AppVersion "0.9.0"
#define AppExe "Eychi.exe"

[Setup]
AppId={{E6A7C1D2-8B34-4F91-A1B2-EYCHI0000001}
AppName={#AppName}
AppVersion={#AppVersion}
DefaultDirName={localappdata}\Eychi\bin\app
DefaultGroupName={#AppName}
PrivilegesRequired=lowest
OutputDir=..\..\dist
OutputBaseFilename=Eychi-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\{#AppExe}
; Uncomment once a code-signing tool is configured in Inno Setup:
; SignTool=eychi_signtool

[Files]
Source: "..\..\dist\Eychi\bin\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"

[Run]
Filename: "{app}\{#AppExe}"; Description: "Launch {#AppName}"; Flags: nowait postinstall skipifsilent

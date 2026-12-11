; Cafe Cashier - Windows installer (Inno Setup 6)
; Built by GitHub Actions. The app files come straight from the msbuild output.

#ifndef AppVersion
  #define AppVersion "1.2.0"
#endif

#define AppName "Cafe Cashier"
#define AppPublisher "Ghonem"
#define AppExeName "CafeCashier.exe"

[Setup]
AppId={{8E4C1F42-7A3B-4C21-9C8D-1E5B7A9F2C31}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={autopf}\CafeCashier
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir=dist
OutputBaseFilename=CafeCashier-{#AppVersion}-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x86 x64
ArchitecturesInstallIn64BitMode=x64
UninstallDisplayName={#AppName}
VersionInfoVersion={#AppVersion}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"

[Files]
Source: "..\CafeCashier\bin\Release\net48\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{group}\Uninstall {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "Run {#AppName}"; Flags: nowait postinstall skipifsilent

[Code]
const
  DotNet48Release = 528040;
  DotNetDownloadUrl = 'https://go.microsoft.com/fwlink/?LinkId=2085155';

function NetFramework48Installed(): Boolean;
var
  release: Cardinal;
begin
  Result :=
    RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', release) and
    (release >= DotNet48Release);
end;

function InitializeSetup(): Boolean;
var
  errorCode: Integer;
begin
  Result := True;
  if NetFramework48Installed() then
    Exit;

  if MsgBox('Cafe Cashier needs Microsoft .NET Framework 4.8, which is not installed on this computer.' + #13#10 +
            'It supports Windows 7 SP1 and newer. Install it now?' + #13#10#13#10 +
            'The browser will open the official Microsoft download page. Run this setup again after it finishes.',
            mbConfirmation, MB_YESNO) = IDYES then
  begin
    ShellExec('open', DotNetDownloadUrl, '', '', SW_SHOWNORMAL, ewNoWait, errorCode);
  end;

  Result := False;
end;

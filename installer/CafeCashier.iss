; GhonemPos Cafe Cashier - Windows installer (Inno Setup 6)
; Built by GitHub Actions. The app files come straight from the msbuild output.
; The database never lives under {app}: it is kept in ProgramData and this
; installer only ever adds or replaces program files.

#ifndef AppVersion
  #define AppVersion "1.3.0"
#endif

#define AppName "GhonemPos Cafe Cashier"
#define AppShortName "GhonemPos"
#define AppPublisher "Ghonem"
#define AppExeName "CafeCashier.exe"

[Setup]
SetupIconFile=..\CafeCashier\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExeName}
AppId={{8E4C1F42-7A3B-4C21-9C8D-1E5B7A9F2C31}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL=https://github.com/mghonem2500-tech/hz4rq8vtn2
AppSupportURL=https://github.com/mghonem2500-tech/hz4rq8vtn2
DefaultDirName={autopf}\GhonemPos
DefaultGroupName={#AppShortName}
DisableProgramGroupPage=yes
UsePreviousAppDir=yes
UsePreviousGroup=yes
UsePreviousTasks=yes
OutputDir=dist
OutputBaseFilename=CafeCashier-{#AppVersion}-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
WizardImageFile=..\CafeCashier\Assets\wizard-large.bmp
WizardSmallImageFile=..\CafeCashier\Assets\wizard-small.bmp
WizardImageStretch=no
WizardImageAlphaFormat=defined
PrivilegesRequired=admin
ArchitecturesAllowed=x86 x64
ArchitecturesInstallIn64BitMode=x64
UninstallDisplayName={#AppName}
VersionInfoVersion={#AppVersion}
VersionInfoCompany={#AppPublisher}
VersionInfoDescription=GhonemPos Cafe Cashier setup
CloseApplications=yes
RestartApplications=no
ChangesAssociations=no
DisableWelcomePage=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
; Short and bilingual: Arabic first, one line of English under it.
SetupAppTitle=GhonemPos
SetupWindowTitle=تثبيت GhonemPos — كاشير الكافيه
WelcomeLabel1=مرحباً بك في تثبيت كاشير الكافيه%nGhonemPos Cafe Cashier
WelcomeLabel2=هذا البرنامج يثبّت كاشير الكافيه على هذا الجهاز: ترابيزات وطلبات، إيجار بلايستيشن وبلياردو، ورديات، مخزون، تقارير، وطباعة فواتير.%n%nThis will install the GhonemPos cafe cashier on this computer. Your data is kept in ProgramData and is never touched by an upgrade.
WizardSelectDirDesc=اختر مجلد تثبيت البرنامج (وليس مجلد البيانات).
SelectDirDesc=مجلد تثبيت البرنامج. بيانات الكافيه تُحفظ في ProgramData ولا تتأثر بالتحديث.
SelectDirLabel3=سيتم تثبيت [name] في المجلد التالي.
ReadyLabel1=كل شيء جاهز للتثبيت.
ReadyLabel2a=اضغط تثبيت لبدء التثبيت، أو رجوع لتغيير الإعدادات.
FinishedHeadingLabel=تم تثبيت كاشير الكافيه بنجاح
FinishedLabelNoIcons=تم تثبيت [name] على هذا الجهاز.
FinishedLabel=تم تثبيت [name] على هذا الجهاز.%n%nبيانات الكافيه محفوظة في ProgramData ولا يحذفها التحديث أو إزالة البرنامج.
ClickFinish=اضغط إنهاء لإغلاق المعالج.

[Tasks]
Name: "desktopicon"; Description: "إنشاء اختصار على سطح المكتب / Desktop shortcut"; GroupDescription: "الاختصارات / Shortcuts:"

[Dirs]
; The shop data lives here, outside the program folder, and every Windows user who
; runs the cashier must be able to write to it. No upgrade or uninstall removes it.
Name: "{commonappdata}\GhonemPos\data"; Permissions: users-modify
Name: "{commonappdata}\GhonemPos\data\backups"; Permissions: users-modify

[Files]
Source: "..\CafeCashier\bin\Release\net48\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppShortName}"; Filename: "{app}\{#AppExeName}"; IconFilename: "{app}\{#AppExeName}"
Name: "{group}\Uninstall {#AppShortName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppShortName}"; Filename: "{app}\{#AppExeName}"; IconFilename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "تشغيل كاشير الكافيه / Run GhonemPos"; Flags: nowait postinstall skipifsilent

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

  if MsgBox('كاشير الكافيه يحتاج Microsoft .NET Framework 4.8 وهو غير مثبت على هذا الجهاز.' + #13#10 +
            'Cafe Cashier needs Microsoft .NET Framework 4.8 (Windows 7 SP1 or newer).' + #13#10#13#10 +
            'هل تريد فتح صفحة التنزيل الرسمية الآن؟ / Open the official Microsoft download page now?',
            mbConfirmation, MB_YESNO) = IDYES then
  begin
    ShellExec('open', DotNetDownloadUrl, '', '', SW_SHOWNORMAL, ewNoWait, errorCode);
  end;

  Result := False;
end;

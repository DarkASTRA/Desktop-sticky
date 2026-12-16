#define AppVersion "1.0.0"
#ifdef AuditBuild
  #define AppIdValue "Sticky-Setup-Audit-5412B9E3"
  #define ProductName "Sticky Setup Audit"
  #define RunKey "Software\StickySetupAudit\Run"
  #define ApprovedKey "Software\StickySetupAudit\StartupApproved\Run"
  #define SettingsPath "{app}\test-data"
  #define ShortcutPath "{app}"
  #define SetupName "Setup-Audit"
  #define SetupOutput "..\obj\InstallerAudit"
#else
  #define AppIdValue "{{11D45361-51D5-4872-A286-8C55AFC17CC9}"
  #define ProductName "Sticky"
  #define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"
  #define ApprovedKey "Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"
  #define SettingsPath "{localappdata}\Sticky"
  #define ShortcutPath "{userprograms}"
  #define SetupName "Setup"
  #define SetupOutput "..\publish\installer"
#endif

[Setup]
AppId={#AppIdValue}
AppName={#ProductName}
AppVersion={#AppVersion}
AppPublisher=Sticky
DefaultDirName={localappdata}\Programs\Sticky
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0
UninstallDisplayIcon={app}\Sticky.exe
OutputDir={#SetupOutput}
OutputBaseFilename={#SetupName}
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Files]
Source: "..\obj\InstallerPayload\Sticky.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "start-with-windows"; DestDir: "{#SettingsPath}"; Flags: ignoreversion uninsneveruninstall

[Icons]
Name: "{#ShortcutPath}\Sticky"; Filename: "{app}\Sticky.exe"; WorkingDir: "{app}"

[Registry]
; Match the command that Sticky's own startup toggle expects.
Root: HKCU; Subkey: "{#RunKey}"; ValueType: string; ValueName: "Sticky"; ValueData: """{app}\Sticky.exe"" --startup"
; Clear only a stale Windows Startup Apps decision for this entry.
Root: HKCU; Subkey: "{#ApprovedKey}"; ValueName: "Sticky"; Flags: deletevalue

[Code]
function StartupCommand(): String;
begin
  Result := '"' + ExpandConstant('{app}\Sticky.exe') + '" --startup';
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if Length(StartupCommand()) > 260 then
    Result := 'Choose a shorter installation path so Windows can start Sticky at sign-in.';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  RegisteredCommand: String;
begin
  if CurUninstallStep <> usPostUninstall then
    Exit;

  if RegQueryStringValue(HKCU, '{#RunKey}', 'Sticky', RegisteredCommand) and
     (CompareText(RegisteredCommand, StartupCommand()) = 0) then
  begin
    RegDeleteValue(HKCU, '{#RunKey}', 'Sticky');
  end;
  if not RegValueExists(HKCU, '{#RunKey}', 'Sticky') then
    RegDeleteValue(HKCU, '{#ApprovedKey}', 'Sticky');
end;

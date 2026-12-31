; The installer. scripts\package.ps1 builds it.
[Setup]
AppId=MultiBar
AppName=MultiBar
AppVersion={#Version}
AppPublisher=AndresBlue
AppPublisherURL=https://github.com/AndresBlue/MultiBar
; For the current user, in the same folder scripts\install.ps1 uses
PrivilegesRequired=lowest
DefaultDirName={autopf}\MultiBar
DisableDirPage=yes
DisableProgramGroupPage=yes
; Windows 11. x64 only: MultiBar relies on Explorer internals not tried on ARM
MinVersion=10.0.22000
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
UninstallDisplayIcon={app}\MultiBar.exe
OutputDir=..\artifacts
OutputBaseFilename=MultiBar-{#Version}-setup
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: es; MessagesFile: compiler:Languages\Spanish.isl
Name: en; MessagesFile: compiler:Default.isl

[Files]
Source: "..\artifacts\MultiBar\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\MultiBar"; Filename: "{app}\MultiBar.exe"

[Registry]
; MultiBar writes this itself when it is set to start with Windows
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "MultiBar"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\MultiBar.exe"; Description: "{cm:LaunchProgram,MultiBar}"; Flags: nowait postinstall

[Code]
procedure RunMultiBar(const Args: String);
var
  Code: Integer;
begin
  Exec(ExpandConstant('{app}\MultiBar.exe'), Args, '', SW_SHOWNORMAL, ewWaitUntilTerminated, Code);
end;

procedure CloseMultiBar;
var
  I: Integer;
begin
  if not FileExists(ExpandConstant('{app}\MultiBar.exe')) then
    exit;
  RunMultiBar('--exit');
  for I := 1 to 30 do
  begin
    if not CheckForMutexes('Local\MultiBar.SingleInstance,Local\MultiBar.Supervisor') then
      break;
    Sleep(500);
  end;
  Sleep(500);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  CloseMultiBar;
  Result := '';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Settings: AnsiString;
begin
  if CurUninstallStep <> usUninstall then
    exit;
  CloseMultiBar;
  // MultiBar turned off Windows' own taskbars on the other monitors: offer them back while it can still do it
  if not UninstallSilent
    and LoadStringFromFile(ExpandConstant('{localappdata}\MultiBar\settings.json'), Settings)
    and (Pos('"OriginalMultiMonitorTaskbar": true', String(Settings)) > 0) then
    RunMultiBar('--restore');
end;

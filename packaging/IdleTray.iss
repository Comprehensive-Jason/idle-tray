; The installer: for the current user only, without administrator rights.
; Built by release.ps1, which passes the folder with IdleTray.exe as Bin.
#define Exe Bin + "\IdleTray.exe"
#define Version GetStringFileInfo(Exe, "ProductVersion")

[Setup]
; Never change AppId: updates and UniGetUI recognize the installed copy by it.
AppId=IdleTray
AppName=Idle Tray
AppVersion={#Version}
AppVerName=Idle Tray
AppPublisher=Comprehensive-Jason
AppPublisherURL=https://github.com/Comprehensive-Jason/idle-tray
VersionInfoVersion={#Version}
PrivilegesRequired=lowest
MinVersion=10.0.22000
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DefaultDirName={autopf}\Idle Tray
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
WizardStyle=modern
SetupIconFile=..\IdleTray.ico
UninstallDisplayIcon={app}\IdleTray.exe
; Idle Tray is asked to exit below, so that it wakes every app first. Windows would just end it.
CloseApplications=no
OutputDir={#Bin}
OutputBaseFilename=IdleTray-{#Version}-setup

[Tasks]
; Only asked the first time. Afterwards, the tray icon's menu decides.
Name: signin; Description: "Start at sign-in"; Check: FirstInstall

[Files]
Source: "{#Exe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Idle Tray"; Filename: "{app}\IdleTray.exe"

[Registry]
; The same value as "Start at sign-in" in the tray icon's menu.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "IdleTray"; ValueData: """{app}\IdleTray.exe"""; Tasks: signin

[Run]
Filename: "{app}\IdleTray.exe"; Description: "Start Idle Tray"; Flags: postinstall nowait skipifsilent
; A silent update leaves Idle Tray as it was: running or not.
Filename: "{app}\IdleTray.exe"; Flags: nowait; Check: StartAfterSilentInstall

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
var
  IsFirstInstall, WasRunning: Boolean;

function FirstInstall: Boolean;
begin
  Result := IsFirstInstall;
end;

function StartAfterSilentInstall: Boolean;
begin
  Result := WizardSilent and (WasRunning or IsFirstInstall);
end;

function IsRunning: Boolean;
begin
  Result := CheckForMutexes('Local\IdleTray');
end;

{ Asks the running copy, wherever it was started from, to wake every app and exit. }
function Quit(Exe: String): Boolean;
var
  Code, I: Integer;
begin
  Exec(Exe, '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code);
  I := 0;
  while IsRunning and (I < 300) do begin
    Sleep(100);
    I := I + 1;
  end;
  Result := not IsRunning;
end;

function InitializeSetup: Boolean;
begin
  IsFirstInstall := not RegKeyExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\IdleTray_is1');
  Result := True;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  WasRunning := IsRunning;
  if WasRunning then begin
    ExtractTemporaryFile('IdleTray.exe');
    if not Quit(ExpandConstant('{tmp}\IdleTray.exe')) then
      Result := 'Idle Tray is still running. Exit it from its tray icon, then try again.';
  end;
end;

function InitializeUninstall: Boolean;
begin
  Result := not IsRunning or Quit(ExpandConstant('{app}\IdleTray.exe'));
  if not Result then
    SuppressibleMsgBox('Idle Tray is still running. Exit it from its tray icon, then try again.', mbError, MB_OK, IDOK);
end;

{ The menu can turn "Start at sign-in" on after installing, so the installer's own record isn't enough. }
procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  Command: String;
begin
  if (Step = usUninstall) and RegQueryStringValue(HKCU, RunKey, 'IdleTray', Command)
      and (CompareText(Command, ExpandConstant('"{app}\IdleTray.exe"')) = 0) then
    RegDeleteValue(HKCU, RunKey, 'IdleTray');
end;

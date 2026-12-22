; Matinee's Windows installer (Inno Setup 7). Compiled by the build tool's "installer" command over the folder that
; "publish" leaves in artifacts/publish/Matinee/; it passes AppVersion, PublishDir, OutputDir and RepoRoot with /D.
;
; Command line the app relies on when it updates itself: /SILENT or /VERYSILENT, /SUPPRESSMSGBOXES, /NORESTART,
; /CLOSEAPPLICATIONS, /CURRENTUSER or /ALLUSERS, /LOG="<path>", and Matinee's own /RELAUNCH (start Matinee again
; after a silent install).

#ifndef AppVersion
  #error AppVersion is not defined: compile with the build tool's installer command
#endif

; Never change: it ties every version to the same install and names its uninstall registry key, which the app reads to
; tell an all-users install from an only-me one (InstallerIdentity.AppGuid in src/Matinee.Update; a test keeps them equal).
#define AppGuid "239CFE4D-EE8A-495A-8B4B-63D604DA2E5C"

[Setup]
AppId={{{#AppGuid}}
AppName=Matinee
AppVerName=Matinee {#AppVersion}
AppVersion={#AppVersion}
VersionInfoVersion={#AppVersion}
AppPublisher=Matinee
AppPublisherURL=https://github.com/matinee-app/matinee
AppSupportURL=https://github.com/matinee-app/matinee
AppUpdatesURL=https://github.com/matinee-app/matinee
; {autopf} is %LOCALAPPDATA%\Programs for an only-me install, Program Files for all users.
DefaultDirName={autopf}\Matinee
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
UsePreviousPrivileges=yes
UsePreviousAppDir=yes
DisableDirPage=auto
DisableProgramGroupPage=yes
DisableWelcomePage=yes
DisableReadyPage=yes
; GPL: shown for information, not as a licence to accept.
InfoBeforeFile={#RepoRoot}\LICENSE
SetupIconFile={#RepoRoot}\src\Matinee.App\Assets\matinee.ico
UninstallDisplayIcon={app}\Matinee.exe
UninstallDisplayName=Matinee
WizardStyle=modern
WizardSmallImageFile=wizard-small-55.bmp,wizard-small-83.bmp,wizard-small-110.bmp
CloseApplications=yes
RestartApplications=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir={#OutputDir}
OutputBaseFilename=Matinee-{#AppVersion}-win-x64-setup
Compression=lzma2/max
SolidCompression=yes
SetupLogging=yes
; Held while setup runs (Matinee never creates it, so it can't stop an update): the uninstaller waits for it.
SetupMutex=Matinee.Setup
#ifdef SignedUninstallerDir
SignedUninstaller=yes
SignedUninstallerDir={#SignedUninstallerDir}
#endif

[Messages]
; The tasks page doubles as the privacy notice: what Matinee contacts, and the box that turns the update check off.
SelectTasksLabel2=Matinee talks only to the Jellyfin server you sign in to and, if you leave the update box ticked, to GitHub to look for a new version (soon after it starts, then once a day). Nothing else is sent anywhere. You can change this later in Settings.

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked
Name: "updatecheck"; Description: "Check for updates automatically"

[Registry]
; The app reads this (InstallerIdentity.ChoicesKey / AutomaticUpdateChecksValue in src/Matinee.Update; a test keeps
; them equal) until the user picks in Settings. Updates run setup again with the remembered tasks, so it stays as chosen.
Root: HKA; Subkey: "Software\Matinee"; ValueType: dword; ValueName: "AutomaticUpdateChecks"; ValueData: 0; Tasks: not updatecheck; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Matinee"; ValueType: none; ValueName: "AutomaticUpdateChecks"; Tasks: updatecheck; Flags: deletevalue uninsdeletekeyifempty

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; The new file list, read before the copy to find what the previous version shipped and this one doesn't.
Source: "{#PublishDir}\matinee-files.txt"; DestName: "new-files.txt"; Flags: dontcopy

[Icons]
Name: "{autoprograms}\Matinee"; Filename: "{app}\Matinee.exe"
Name: "{autodesktop}\Matinee"; Filename: "{app}\Matinee.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Matinee.exe"; Description: "Launch Matinee"; Flags: nowait postinstall skipifsilent runasoriginaluser
Filename: "{app}\Matinee.exe"; Flags: nowait runasoriginaluser; Check: ShouldRelaunch

[Code]
const
  FileListName = 'matinee-files.txt';
  { The mutex names are InstallerIdentity's in src/Matinee.Update (a test keeps them equal). }
  { Held by a running Matinee: the uninstaller asks for it to be closed first. }
  RunningMutex = 'Matinee.Running';
  { Created by the uninstaller for its whole run: a Matinee closed meanwhile doesn't install on close, and a setup
    started meanwhile refuses to run. }
  UninstallingMutex = 'Matinee.Uninstalling';
  { [Setup] SetupMutex: a setup running (an update started on close, say) makes the uninstaller wait too. }
  SetupMutexName = 'Matinee.Setup';

var
  { Worked out before the copy (which overwrites the installed list), deleted once the install has succeeded. }
  StaleFiles: TStringList;

{ Where Inno keeps this app's uninstall entry: the AppId (the GUID in braces) plus _is1. }
function UninstallKey: String;
begin
  Result := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{' + '{#AppGuid}' + '}_is1';
end;

{ True for a silent install started with /RELAUNCH: the app updating itself wants to be started again. }
function ShouldRelaunch: Boolean;
var
  I: Integer;
begin
  Result := False;
  if not WizardSilent then Exit;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), '/RELAUNCH') = 0 then
    begin
      Result := True;
      Exit;
    end;
end;

{ The installed version's DisplayVersion, or '' when Matinee isn't installed. }
function InstalledVersion: String;
begin
  Result := '';
  if RegQueryStringValue(HKA, UninstallKey, 'DisplayVersion', Result) then Exit;
  if RegQueryStringValue(HKCU, UninstallKey, 'DisplayVersion', Result) then Exit;
  if RegQueryStringValue(HKLM, UninstallKey, 'DisplayVersion', Result) then Exit;
  Result := '';
end;

{ Refuses to run while Matinee is being uninstalled (the two would fight over the folder), and to install over the same
  or a newer version. Silent setup just fails; its exit code tells the app. The uninstalling mutex exists only while
  the uninstaller runs, so it never stops Restart to update or install on close. }
function InitializeSetup: Boolean;
var
  Installed: String;
  InstalledPacked, ThisPacked: Int64;
begin
  Result := True;
  if CheckForMutexes(UninstallingMutex) then
  begin
    Log('Matinee is being uninstalled: not installed.');
    if not WizardSilent then
      MsgBox('Matinee is being uninstalled. Run this setup again once that has finished.', mbError, MB_OK);
    Result := False;
    Exit;
  end;
  Installed := InstalledVersion;
  if Installed = '' then Exit;
  if not StrToVersion(Installed, InstalledPacked) then Exit;
  if not StrToVersion('{#AppVersion}', ThisPacked) then Exit;
  if ComparePackedVersion(InstalledPacked, ThisPacked) >= 0 then
  begin
    if not WizardSilent then
      MsgBox('Matinee ' + Installed + ' is already installed.', mbInformation, MB_OK);
    Result := False;
  end;
end;

function IsEmptyDir(const Dir: String): Boolean;
var
  Find: TFindRec;
begin
  Result := True;
  if FindFirst(AddBackslash(Dir) + '*', Find) then
  try
    repeat
      if (Find.Name <> '.') and (Find.Name <> '..') then
      begin
        Result := False;
        Exit;
      end;
    until not FindNext(Find);
  finally
    FindClose(Find);
  end;
end;

{ A folder that already has things in it must be a Matinee install: the stale-file step and uninstall delete in it. }
function NextButtonClick(CurPageID: Integer): Boolean;
var
  Dir: String;
begin
  Result := True;
  if CurPageID <> wpSelectDir then Exit;
  Dir := WizardDirValue;
  if DirExists(Dir) and not IsEmptyDir(Dir)
    and (not FileExists(AddBackslash(Dir) + 'Matinee.exe') or not FileExists(AddBackslash(Dir) + FileListName)) then
  begin
    MsgBox('Pick an empty folder.', mbError, MB_OK);
    Result := False;
  end;
end;

{ A file list entry that stays inside the install folder; the first (version=) line never is one. Entries are
  /-separated, so a \ anywhere is refused, as FileList.Read does. }
function IsSafeEntry(const Line: String): Boolean;
begin
  Result := (Line <> '') and (Pos('..', Line) = 0) and (Pos(':', Line) = 0)
    and (Pos('\', Line) = 0) and (Line[1] <> '/');
end;

{ Reads a file list into lines. FileList.Write writes UTF-8 without a BOM, so the bytes are decoded as UTF-8 here,
  whatever the system's code page: a non-ASCII file name then matches its entry in the other list. }
function LoadFileList(const FileName: String; var Lines: TArrayOfString): Boolean;
var
  Raw: AnsiString;
  Text: String;
begin
  Result := LoadStringFromFile(FileName, Raw);
  if not Result then Exit;
  Text := Utf8Decode(Raw);
  StringChangeEx(Text, #13#10, #10, True);
  Lines := StringSplit(Text, [#10], stAll);
end;

{ Before the copy: remembers each file the installed version listed that this version doesn't ship. Deletes nothing,
  so a copy that fails and rolls back doesn't leave the old version short of files. }
procedure FindStaleFiles;
var
  OldList, NewList: TArrayOfString;
  Keep: TStringList;
  App, Entry: String;
  I: Integer;
begin
  StaleFiles := TStringList.Create;
  App := ExpandConstant('{app}');
  if not FileExists(AddBackslash(App) + FileListName) then Exit;
  if not LoadFileList(AddBackslash(App) + FileListName, OldList) then Exit;
  ExtractTemporaryFile('new-files.txt');
  if not LoadFileList(ExpandConstant('{tmp}\new-files.txt'), NewList) then Exit;

  Keep := TStringList.Create;
  try
    for I := 1 to GetArrayLength(NewList) - 1 do
      Keep.Add(Lowercase(Trim(NewList[I])));
    for I := 1 to GetArrayLength(OldList) - 1 do
    begin
      Entry := Trim(OldList[I]);
      if not IsSafeEntry(Entry) then Continue;
      if Keep.IndexOf(Lowercase(Entry)) >= 0 then Continue;
      StringChangeEx(Entry, '/', '\', True);
      StaleFiles.Add(AddBackslash(App) + Entry);
    end;
  finally
    Keep.Free;
  end;
end;

{ Removes the folders above a deleted stale file that it left empty, up to (never including) the install folder.
  Stops at the first one that still holds anything: RemoveDir only ever removes an empty folder. }
procedure RemoveEmptyParents(const FileName, App: String);
var
  Dir: String;
begin
  Dir := ExtractFileDir(FileName);
  while (Length(Dir) > Length(App)) and (CompareText(Copy(Dir, 1, Length(App) + 1), AddBackslash(App)) = 0)
    and IsEmptyDir(Dir) do
  begin
    if not RemoveDir(Dir) then Exit;
    Dir := ExtractFileDir(Dir);
  end;
end;

{ After a successful install: deletes the files FindStaleFiles found, and the folders that leaves empty. Nothing
  else; a file that won't go is logged. }
procedure DeleteStaleFiles;
var
  I: Integer;
  App: String;
begin
  if StaleFiles = nil then Exit;
  App := RemoveBackslashUnlessRoot(ExpandConstant('{app}'));
  for I := 0 to StaleFiles.Count - 1 do
    if FileExists(StaleFiles[I]) and not DeleteFile(StaleFiles[I]) then
      Log('Could not delete the stale file ' + StaleFiles[I])
    else
      RemoveEmptyParents(StaleFiles[I], App);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then FindStaleFiles;
  if CurStep = ssPostInstall then DeleteStaleFiles;
end;

procedure DeinitializeSetup;
begin
  if StaleFiles <> nil then StaleFiles.Free;
end;

{ Uninstalling under a running Matinee (or a running setup) could leave it installed again: both must be gone first.
  The uninstalling mutex comes first and lasts the whole uninstall, so closing Matinee at the prompt below doesn't
  start its install on close. A silent uninstall just fails. }
function InitializeUninstall: Boolean;
begin
  Result := True;
  CreateMutex(UninstallingMutex);
  while CheckForMutexes(RunningMutex + ',' + SetupMutexName) do
  begin
    if UninstallSilent then
    begin
      Log('Matinee or its setup is running: not uninstalled.');
      Result := False;
      Exit;
    end;
    if MsgBox('Close Matinee (and wait for any Matinee setup to finish), then click OK to uninstall it.',
      mbInformation, MB_OKCANCEL) <> IDOK then
    begin
      Result := False;
      Exit;
    end;
  end;
end;

{ Settings and the sign-in live in the user's %LOCALAPPDATA%\Matinee; only ask about them for an only-me install. }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep <> usPostUninstall then Exit;
  if UninstallSilent or IsAdminInstallMode then Exit;
  if MsgBox('Also remove your settings and sign-in?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    DelTree(ExpandConstant('{localappdata}\Matinee'), True, True, True);
end;

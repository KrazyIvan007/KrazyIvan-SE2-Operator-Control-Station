#ifndef ReleaseVersion
  #define ReleaseVersion "1.6.13"
#endif
#ifndef PayloadDir
  #define PayloadDir "..\..\work\" + ReleaseVersion + "-payload"
#endif
#ifndef ReleaseDir
  #define ReleaseDir "..\..\work\" + ReleaseVersion + "-release"
#endif
  #define ProductName "KrazyIvan's SE2 Controls"
  #define SetupId "D4596136-E9E8-4AF1-95A8-0B4CB7EA2016"
  #define InstallFolder "SE2 Controls"
#ifndef StandalonePayloadDir
  #error "SE2OCS Setup requires the bundled direct-launch files for both game editions."
#endif
  #define EditionIcon "ControlStation.ico"

[Setup]
AppId={{{#SetupId}}
AppName={#ProductName}
AppVersion={#ReleaseVersion}
VersionInfoVersion={#ReleaseVersion}.0
VersionInfoProductVersion={#ReleaseVersion}.0
AppPublisher=KrazyIvan
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\KrazyIvan\{#InstallFolder}
DefaultGroupName={#ProductName}
DisableProgramGroupPage=yes
Uninstallable=yes
UninstallDisplayIcon={app}\KrazyIvan.SE2Controls.exe
CloseApplications=yes
RestartApplications=no
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\VkbHosasControl\Assets\{#EditionIcon}
OutputDir={#ReleaseDir}
OutputBaseFilename=KrazyIvan-SE2-Controls-{#ReleaseVersion}-Windows-x64-Setup

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb"
Source: "{#StandalonePayloadDir}\*"; DestDir: "{localappdata}\KrazyIvan\SE2OCS\Standalone"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "launch-standalone.ps1"
Source: "Standalone\launch-standalone.ps1"; DestDir: "{localappdata}\KrazyIvan\SE2OCS\Standalone"; Flags: ignoreversion

[InstallDelete]
Type: files; Name: "{app}\SE2VkbHosas\SE2VkbHosas.dll"
Type: files; Name: "{app}\SE2VkbHosas\SE2DamageMfd.dll"
Type: files; Name: "{app}\SE2VkbHosas\Playtest\SE2OCS.dll"
Type: files; Name: "{app}\SE2PL\SE2OCS.dll"

[Icons]
Name: "{autoprograms}\{#ProductName}"; Filename: "{app}\KrazyIvan.SE2Controls.exe"; WorkingDir: "{app}"

Name: "{autoprograms}\Uninstall {#ProductName}"; Filename: "{uninstallexe}"; Flags: excludefromshowinnewinstall
Name: "{userdesktop}\{#ProductName}"; Filename: "{app}\KrazyIvan.SE2Controls.exe"; WorkingDir: "{app}"; Tasks: desktopicon; Check: CanCreateDesktopShortcut; Flags: uninsneveruninstall

[Run]
Filename: "{app}\KrazyIvan.SE2Controls.exe"; Description: "Open {#ProductName}"; Flags: nowait postinstall skipifsilent

[Tasks]
Name: "desktopicon"; Description: "Create Desktop Icon"; Check: CanCreateDesktopShortcut
Name: "backupprofiles"; Description: "Back up my SE2 Controls profiles before installing"; Check: HasProfiles
Name: "cleaninstall"; Description: "Clean Install (replace the app and reset workspace settings, keeping saved profiles)"; Flags: unchecked

[Code]
var
  BackupPage: TInputDirWizardPage;
  NormalInstallDir, CleanInstallDir: String;

function CreateFileW(FileName: String; DesiredAccess, ShareMode, SecurityAttributes,
  CreationDisposition, Flags, TemplateFile: LongWord): Integer;
  external 'CreateFileW@kernel32.dll stdcall';
function CloseHandle(Handle: Integer): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

function DesktopLink: String;
begin
  Result := ExpandConstant('{userdesktop}\KrazyIvan''s SE2 Controls.lnk');
end;

function IsManagedDesktopShortcut: Boolean;
var
  Shell, Link: Variant;
begin
  Result := False;
  if not FileExists(DesktopLink) then Exit;
  try
    Shell := CreateOleObject('WScript.Shell');
    Link := Shell.CreateShortcut(DesktopLink);
    Result := CompareText(Link.TargetPath, ExpandConstant('{app}\KrazyIvan.SE2Controls.exe')) = 0;
  except
    Log('Unable to identify the existing desktop shortcut.');
  end;
end;

function CanCreateDesktopShortcut: Boolean;
begin
  Result := not FileExists(DesktopLink) or IsManagedDesktopShortcut;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usUninstall) and IsManagedDesktopShortcut then
    if not DeleteFile(DesktopLink) then
      Log('Could not remove the SE2 Controls desktop shortcut.');
end;

function ProfileRoot: String;
begin
  Result := ExpandConstant('{userappdata}\SpaceEngineers2\VkbHosas');
end;

function HasProfiles: Boolean;
begin
  Result := FileExists(ProfileRoot + '\bindings.json') or
    DirExists(ProfileRoot + '\profiles');
end;

function UniquePath(Prefix: String): String;
var
  Counter: Integer;
begin
  Result := Prefix;
  Counter := 1;
  while DirExists(Result) or FileExists(Result) do
  begin
    Counter := Counter + 1;
    Result := Prefix + ' (' + IntToStr(Counter) + ')';
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID <> wpSelectTasks then Exit;
  if WizardIsTaskSelected('cleaninstall') then
  begin
    if CompareText(WizardDirValue, CleanInstallDir) <> 0 then
    begin
      NormalInstallDir := WizardDirValue;
      CleanInstallDir := UniquePath(RemoveBackslashUnlessRoot(NormalInstallDir) + ' - Clean');
      WizardForm.DirEdit.Text := CleanInstallDir;
    end;
  end
  else if (CleanInstallDir <> '') and (CompareText(WizardDirValue, CleanInstallDir) = 0) then
  begin
    WizardForm.DirEdit.Text := NormalInstallDir;
    CleanInstallDir := '';
  end;
end;

procedure InitializeWizard;
begin
  BackupPage := CreateInputDirPage(wpSelectTasks, 'Profile backup folder',
    'Choose where Setup will save the backup.',
    'Setup will create a dated subfolder in the location you choose. The active profiles stay in their current location.',
    False, '');
  BackupPage.Add('Backup location');
  BackupPage.Values[0] := ExpandConstant('{param:BACKUPDIR|}');
  if BackupPage.Values[0] = '' then
    BackupPage.Values[0] := ExpandConstant('{userdocs}\SE2 Controls Profile Backups');
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = BackupPage.ID) and not WizardIsTaskSelected('backupprofiles');
end;

function CopySavedProfiles(Source, Destination: String): Boolean;
var
  Entry: TFindRec;
  Extension: String;
begin
  Result := True;
  if FindFirst(Source + '\*', Entry) then
  begin
    try
      repeat
        Extension := Lowercase(ExtractFileExt(Entry.Name));
        if ((Entry.Attributes and FILE_ATTRIBUTE_DIRECTORY) = 0) and
          ((Extension = '.se2controls') or (Extension = '.json')) then
        begin
          if not CopyFile(Source + '\' + Entry.Name, Destination + '\' + Entry.Name, True) then
          begin
            Result := False;
            Exit;
          end;
        end;
      until not FindNext(Entry);
    finally
      FindClose(Entry);
    end;
  end;
end;

function SaveProfileBackup: String;
var
  Root, Destination, Prefix, Backup: String;
  Success: Boolean;
begin
  Result := '';
  if not WizardIsTaskSelected('backupprofiles') then Exit;
  Root := ProfileRoot;
  Destination := RemoveBackslashUnlessRoot(Trim(BackupPage.Values[0]));
  if (Destination = '') or
    (CompareText(Copy(AddBackslash(Destination), 1, Length(AddBackslash(Root))), AddBackslash(Root)) = 0) then
  begin
    Result := 'Choose a backup folder outside the live SE2 Controls profile folder.';
    Exit;
  end;
  Prefix := AddBackslash(Destination) + 'SE2 Controls ' + GetDateTimeString('yyyy-mm-dd hh-nn-ss', '-', ':');
  Backup := UniquePath(Prefix);
  Success := ForceDirectories(Backup + '\profiles');
  if Success then Success := CopySavedProfiles(Root + '\profiles', Backup + '\profiles');
  if Success and FileExists(Root + '\bindings.json') then
    Success := CopyFile(Root + '\bindings.json', Backup + '\bindings.json', True);
  if Success then
    Log('Saved SE2 Controls profile backup to ' + Backup)
  else
    Result := 'Could not complete the profile backup at ' + Backup +
      '. Choose a writable folder or clear the backup option to continue.';
end;

function IsInUse(FileName: String): Boolean;
var
  Handle: Integer;
begin
  Result := False;
  if not FileExists(FileName) then Exit;
  Handle := CreateFileW(FileName, $40000000, 0, 0, 3, $80, 0);
  Result := Handle = -1;
  if not Result then CloseHandle(Handle);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Key, Uninstaller, PriorDir, RuntimeCache, WindowsTemp, Archive, ExeName: String;
  ResultCode: Integer;
begin
  Result := SaveProfileBackup;
  if (Result <> '') or not WizardIsTaskSelected('cleaninstall') then Exit;
  if CleanInstallDir = '' then
  begin
    CleanInstallDir := UniquePath(RemoveBackslashUnlessRoot(WizardDirValue) + ' - Clean');
    WizardForm.DirEdit.Text := CleanInstallDir;
  end;
  if DirExists(CleanInstallDir) or FileExists(CleanInstallDir) then
  begin
    Result := 'The clean installation folder is already in use. Go back and select a new destination.';
    Exit;
  end;

  Key := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{{#SetupId}}_is1';
  if RegKeyExists(HKCU, Key) then
  begin
    if not RegQueryStringValue(HKCU, Key, 'InstallLocation', PriorDir) or
      not RegQueryStringValue(HKCU, Key, 'UninstallString', Uninstaller) then
    begin
      Result := 'Setup could not locate the registered SE2OCS uninstaller.';
      Exit;
    end;
    PriorDir := RemoveBackslashUnlessRoot(Trim(PriorDir));
    Uninstaller := RemoveQuotes(Trim(Uninstaller));
    ExeName := ExtractFileName(Uninstaller);
    if (PriorDir = '') or (CompareText(PriorDir, ExtractFileDir(Uninstaller)) <> 0) or
      (CompareText(Copy(ExeName, 1, 5), 'unins') <> 0) or
      (CompareText(ExtractFileExt(ExeName), '.exe') <> 0) or not FileExists(Uninstaller) then
    begin
      Result := 'The registered SE2OCS uninstaller is missing or outside its installation folder.';
      Exit;
    end;
    if IsInUse(PriorDir + '\KrazyIvan.SE2Controls.exe') or
      IsInUse(PriorDir + '\SE2VkbHosas\SE2VkbHosas.dll') or
      IsInUse(PriorDir + '\SE2VkbHosas\SE2DamageMfd.dll') or
      IsInUse(PriorDir + '\SE2VkbHosas\Playtest\SE2OCS.dll') then
    begin
      Result := 'Close SE2OCS and Space Engineers 2 before running Clean Install.';
      Exit;
    end;
  end;

  WindowsTemp := GetEnv('TMP');
  if WindowsTemp = '' then WindowsTemp := GetEnv('TEMP');
  if WindowsTemp <> '' then
  begin
    RuntimeCache := AddBackslash(WindowsTemp) + 'SE2OperatorControlStation';
    if DirExists(RuntimeCache) then
    begin
      Archive := UniquePath(RuntimeCache + '.clean-' + GetDateTimeString('yyyy-mm-dd-hh-nn-ss', '-', '-'));
      if not RenameFile(RuntimeCache, Archive) then
      begin
        Result := 'Setup could not set aside the old telemetry cache. Close SE2OCS and Space Engineers 2 and retry.';
        Exit;
      end;
      Log('Set aside old telemetry cache at ' + Archive);
    end;
  end;

  if Uninstaller <> '' then
  begin
    if not Exec(Uninstaller, '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', PriorDir, SW_HIDE,
      ewWaitUntilTerminated, ResultCode) then
    begin
      Result := 'Setup could not start the registered SE2OCS uninstaller.';
      Exit;
    end;
    if (ResultCode <> 0) or RegKeyExists(HKCU, Key) then
    begin
      Result := 'The old SE2OCS installation could not be removed. Check Windows Installed Apps before retrying.';
      Exit;
    end;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and WizardIsTaskSelected('cleaninstall') then
    if not ForceDirectories(ProfileRoot) or
      not SaveStringToFile(ProfileRoot + '\clean-install.pending', '1', False) then
      RaiseException('Setup could not mark the workspace for a clean first launch.');
end;

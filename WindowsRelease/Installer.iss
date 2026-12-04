#ifndef ReleaseVersion
  #define ReleaseVersion "1.0.0"
#endif
#ifndef PayloadDir
  #define PayloadDir "..\..\work\1.0.0-payload"
#endif
#ifndef ReleaseDir
  #define ReleaseDir "..\..\work\1.0.0-release"
#endif
#define ProductName "KrazyIvan's SE2 Controls"

[Setup]
AppId={{D4596136-E9E8-4AF1-95A8-0B4CB7EA2016}
AppName={#ProductName}
AppVersion={#ReleaseVersion}
AppPublisher=KrazyIvan
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\KrazyIvan\SE2 Controls
DefaultGroupName={#ProductName}
DisableProgramGroupPage=yes
Uninstallable=yes
UninstallDisplayIcon={app}\KrazyIvan.SE2Controls.exe
CloseApplications=yes
RestartApplications=no
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\VkbHosasControl\Assets\ControlStation.ico
OutputDir={#ReleaseDir}
OutputBaseFilename=KrazyIvan-SE2-Controls-{#ReleaseVersion}-Windows-x64-Setup

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb"

[Icons]
Name: "{autoprograms}\KrazyIvan's SE2 Controls"; Filename: "{app}\KrazyIvan.SE2Controls.exe"; WorkingDir: "{app}"

Name: "{autoprograms}\Uninstall KrazyIvan's SE2 Controls"; Filename: "{uninstallexe}"; Flags: excludefromshowinnewinstall
Name: "{userdesktop}\KrazyIvan's SE2 Controls"; Filename: "{app}\KrazyIvan.SE2Controls.exe"; WorkingDir: "{app}"; Tasks: desktopicon; Check: CanCreateDesktopShortcut; Flags: uninsneveruninstall

[Run]
Filename: "{app}\KrazyIvan.SE2Controls.exe"; Description: "Open KrazyIvan's SE2 Controls"; Flags: nowait postinstall skipifsilent

[Tasks]
Name: "desktopicon"; Description: "Create Desktop Icon"; Check: CanCreateDesktopShortcut
Name: "backupprofiles"; Description: "Back up my SE2 Controls profiles before installing"; Check: HasProfiles

[Code]
var
  BackupPage: TInputDirWizardPage;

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
          if not FileCopy(Source + '\' + Entry.Name, Destination + '\' + Entry.Name, True) then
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

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Root, Destination, Prefix, Backup: String;
  Counter: Integer;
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
  Backup := Prefix;
  Counter := 1;
  while DirExists(Backup) or FileExists(Backup) do
  begin
    Counter := Counter + 1;
    Backup := Prefix + ' (' + IntToStr(Counter) + ')';
  end;
  Success := ForceDirectories(Backup + '\profiles');
  if Success then Success := CopySavedProfiles(Root + '\profiles', Backup + '\profiles');
  if Success and FileExists(Root + '\bindings.json') then
    Success := FileCopy(Root + '\bindings.json', Backup + '\bindings.json', True);
  if Success then
    Log('Saved SE2 Controls profile backup to ' + Backup)
  else
    Result := 'Could not complete the profile backup at ' + Backup +
      '. Choose a writable folder or clear the backup option to continue.';
end;

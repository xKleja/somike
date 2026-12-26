; The [Code] of somike.iss.

[Code]
const
  ApoClsidKey = 'SOFTWARE\Classes\CLSID\{B5F655D4-FC22-4DDB-9240-494757B5BF74}';
  BackupKey = 'SOFTWARE\Somike';
  ProfileListKey = 'SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList';
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunApprovedKey = 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run';
  WM_CLOSE = $0010;
  // Exit codes of somike-apoctl. 5: done, 6: not done; both times the PC has to be restarted.
  ExitRestartPc = 5;
  ExitFailedRestartPc = 6;

var
  ApoReplacedInUse: Boolean;
  UpdatesVersion1: Boolean;
  DeleteUserData: Boolean;
  RestartAfterUninstall: Boolean;

// ------------------------------------------------------------------ helpers

// Somike's audio effect is registered in Windows (by the app, by setup or by somike-apoctl).
function ApoRegistered: Boolean;
begin
  Result := RegKeyExists(HKLM64, ApoClsidKey);
end;

// A program that runs, or a DLL that is loaded, cannot be opened for writing.
function FileInUse(const FileName: String): Boolean;
var
  Stream: TFileStream;
begin
  Result := False;
  if not FileExists(FileName) then
    Exit;
  try
    Stream := TFileStream.Create(FileName, fmOpenReadWrite);
    Stream.Free;
  except
    Result := True;
  end;
end;

function ApoNeedsCopy: Boolean;
var
  Dll: String;
begin
  Dll := ExpandConstant('{app}\somike_apo.dll');
  Result := True;
  if FileExists(Dll) then
    try
      Result := CompareText(GetSHA256OfFile(Dll), '{#ApoHash}') <> 0;
    except
      Log('Could not read ' + Dll + ': ' + GetExceptionMessage);
    end;
end;

function MajorVersion(const FileName: String): Integer;
var
  Major, Minor, Revision, Build: Word;
begin
  Result := 0;
  if GetVersionComponents(FileName, Major, Minor, Revision, Build) then
    Result := Major;
end;

procedure CloseWindow(const ClassName: String);
var
  Wnd: HWND;
begin
  Wnd := FindWindowByClassName(ClassName);
  if Wnd <> 0 then
  begin
    Log('Asking the window ' + ClassName + ' to close');
    PostMessage(Wnd, WM_CLOSE, 0, 0);
  end;
end;

// Asks a running Somike to exit, which saves its settings, and waits until it is gone. False: it still runs.
function ExitSomike: Boolean;
var
  Exe: String;
  Tries, ResultCode: Integer;
begin
  Exe := ExpandConstant('{app}\Somike.exe');
  Result := not FileInUse(Exe);
  if Result then
    Exit;
  Log('Somike is running, asking it to exit');
  // The hidden window of 2.x has the same class as the main window of 1.x (src/ui/Services/SingleInstance.cs).
  CloseWindow('Somike.MainWindow');
  for Tries := 1 to 100 do
  begin
    Sleep(200);
    Result := not FileInUse(Exe);
    if Result then
      Exit;
    // Not at once: the window may have been enough. 1.x does not know --exit and would open again.
    if (Tries = 5) and (MajorVersion(Exe) >= 2) then
      if not Exec(Exe, '--exit', '', SW_HIDE, ewNoWait, ResultCode) then
        Log('Could not run Somike.exe --exit: ' + SysErrorMessage(ResultCode));
  end;
  Log('Somike is still running');
end;

// Exit code of somike-apoctl, or -1 if it did not run. Its output goes to the log.
function ApoCtl(const Params: String): Integer;
begin
  Log('somike-apoctl ' + Params);
  try
    if not ExecAndLogOutput(ExpandConstant('{app}\somike-apoctl.exe'), Params, '', SW_SHOWNORMAL,
                            ewWaitUntilTerminated, Result, nil) then
    begin
      Log('It could not be started: ' + SysErrorMessage(Result));
      Result := -1;
    end;
  except
    Log('It could not be started: ' + GetExceptionMessage);
    Result := -1;
  end;
  Log(Format('Exit code %d', [Result]));
end;

// ------------------------------------------------------------------ setup

procedure InitializeWizard;
begin
  // The last page without the empty space for a side image.
  WizardForm.WizardBitmapImage2.Visible := False;
  WizardForm.FinishedHeadingLabel.Width :=
    WizardForm.FinishedHeadingLabel.Left + WizardForm.FinishedHeadingLabel.Width - ScaleX(40);
  WizardForm.FinishedHeadingLabel.Left := ScaleX(40);
  WizardForm.FinishedLabel.Width := WizardForm.FinishedLabel.Left + WizardForm.FinishedLabel.Width - ScaleX(40);
  WizardForm.FinishedLabel.Left := ScaleX(40);
  WizardForm.RunList.Width := WizardForm.RunList.Left + WizardForm.RunList.Width - ScaleX(40);
  WizardForm.RunList.Left := ScaleX(40);
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo, MemoComponentsInfo,
  MemoGroupInfo, MemoTasksInfo: String): String;
begin
  Result := MemoTasksInfo;
  if ApoNeedsCopy and FileInUse(ExpandConstant('{app}\somike_apo.dll')) then
  begin
    if Result <> '' then
      Result := Result + NewLine + NewLine;
    Result := Result + CustomMessage('ReadyRestart') + NewLine + Space + CustomMessage('ReadyRestartText');
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  // The folder is emptied before the update, and the audio effect is always registered from there.
  if CompareText(ExpandConstant('{app}'), ExpandConstant('{autopf}\Somike')) <> 0 then
  begin
    Result := FmtMessage(CustomMessage('FixedFolder'), [ExpandConstant('{autopf}\Somike')]);
    Exit;
  end;
  UpdatesVersion1 := MajorVersion(ExpandConstant('{app}\Somike.exe')) = 1;
  if not ExitSomike then
    Result := CustomMessage('StillRunning');
end;

// Moves an audio effect that Windows has loaded out of the way: it can be renamed, but not overwritten.
procedure MakeWayForApo;
var
  Dll, Parked: String;
begin
  Dll := ExpandConstant('{app}\somike_apo.dll');
  if not FileExists(Dll) or not ApoNeedsCopy or DeleteFile(Dll) then
    Exit;
  Parked := Dll + '.old-' + GetDateTimeString('yyyymmddhhnnss', #0, #0);
  ApoReplacedInUse := RenameFile(Dll, Parked);
  if ApoReplacedInUse then
    Log('The audio effect is in use, moved it to ' + Parked)
  else
    Log('The audio effect is in use and could not be moved');
end;

// Removes the files of the installed version, so that nothing it had and the new one lacks stays behind.
procedure RemoveOldFiles;
var
  Dir: String;
  Item: TFindRec;
begin
  Dir := ExpandConstant('{app}\');
  if not FindFirst(Dir + '*', Item) then
    Exit;
  try
    repeat
      if Item.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0 then
      begin
        if (Item.Name <> '.') and (Item.Name <> '..') then
          DelTree(Dir + Item.Name, True, True, True);
      end
      else if (Pos('unins', Lowercase(Item.Name)) <> 1) and (Pos('somike_apo.dll', Lowercase(Item.Name)) <> 1) then
        DeleteFile(Dir + Item.Name);
    until not FindNext(Item);
  finally
    FindClose(Item);
  end;
end;

procedure RemoveParkedApo;
var
  Dir: String;
  Item: TFindRec;
begin
  Dir := ExpandConstant('{app}\');
  if not FindFirst(Dir + 'somike_apo.dll.old-*', Item) then
    Exit;
  try
    repeat
      if not DeleteFile(Dir + Item.Name) then
        try
          RestartReplace(Dir + Item.Name, '');
          Log(Item.Name + ' is still in use, Windows deletes it at the next start');
        except
          Log(GetExceptionMessage);
        end;
    until not FindNext(Item);
  finally
    FindClose(Item);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
begin
  if CurStep = ssInstall then
  begin
    MakeWayForApo;
    RemoveOldFiles;
  end
  else if CurStep = ssPostInstall then
  begin
    if ApoReplacedInUse then
    begin
      WizardForm.StatusLabel.Caption := CustomMessage('RestartingAudio');
      if ApoCtl('restart-audio') <> 0 then
        SuppressibleMsgBox(CustomMessage('RestartFailed'), mbInformation, MB_OK, IDOK);
    end;
    RemoveParkedApo;
    if WizardIsTaskSelected('connectmic') then
    begin
      WizardForm.StatusLabel.Caption := CustomMessage('ConnectingMic');
      // Whatever the answer, the microphone works: somike-apoctl tries it and goes back if it does not open.
      ResultCode := ApoCtl('install --restart-audio');
      if ResultCode = ExitRestartPc then
        SuppressibleMsgBox(CustomMessage('RestartToFinish'), mbInformation, MB_OK, IDOK)
      else if ResultCode = ExitFailedRestartPc then
        SuppressibleMsgBox(CustomMessage('ConnectFailedRestart'), mbInformation, MB_OK, IDOK)
      else if ResultCode <> 0 then
        SuppressibleMsgBox(CustomMessage('ConnectFailed'), mbInformation, MB_OK, IDOK);
    end;
    // The browser data of the 1.x interface. As the user who started setup: it is in their profile.
    if UpdatesVersion1 then
      try
        ExecAsOriginalUser(ExpandConstant('{cmd}'), '/d /c rd /s /q "%LOCALAPPDATA%\Somike\WebView2"', '', SW_HIDE,
                           ewWaitUntilTerminated, ResultCode);
      except
        Log(GetExceptionMessage);
      end;
  end;
end;

// ------------------------------------------------------------------ uninstall

// The Somike folders in the profiles of this PC. The uninstaller can run as another user than the one who uses
// Somike, so {localappdata} is not enough; only administrators can change the profile list.
function UserDataFolders: TArrayOfString;
var
  Sids: TArrayOfString;
  Profile: String;
  I: Integer;
begin
  SetArrayLength(Result, 0);
  if not RegGetSubkeyNames(HKLM64, ProfileListKey, Sids) then
    Exit;
  for I := 0 to GetArrayLength(Sids) - 1 do
    if (Pos('S-1-5-21-', Sids[I]) = 1) or (Pos('S-1-12-1-', Sids[I]) = 1) then
      if RegQueryStringValue(HKLM64, ProfileListKey + '\' + Sids[I], 'ProfileImagePath', Profile) then
      begin
        StringChangeEx(Profile, '%SystemDrive%', GetEnv('SystemDrive'), True);
        Profile := AddBackslash(Profile) + 'AppData\Local\Somike';
        if DirExists(Profile) then
        begin
          SetArrayLength(Result, GetArrayLength(Result) + 1);
          Result[GetArrayLength(Result) - 1] := Profile;
        end;
      end;
end;

// Users whose "start with Windows" entry belongs to this installation. Only users who are signed in have their
// registry loaded; for others the entry stays and does nothing.
function AutostartUsers(const Exe: String): TArrayOfString;
var
  Sids: TArrayOfString;
  Command: String;
  I: Integer;
begin
  SetArrayLength(Result, 0);
  if not RegGetSubkeyNames(HKU, '', Sids) then
    Exit;
  for I := 0 to GetArrayLength(Sids) - 1 do
    if RegQueryStringValue(HKU, Sids[I] + '\' + RunKey, 'Somike', Command) then
      if Pos(Lowercase(Exe), Lowercase(Command)) > 0 then
      begin
        SetArrayLength(Result, GetArrayLength(Result) + 1);
        Result[GetArrayLength(Result) - 1] := Sids[I];
      end;
end;

function AskToDeleteUserData: Boolean;
var
  Folders: TArrayOfString;
begin
  Result := False;
  Folders := UserDataFolders;
  if UninstallSilent or (GetArrayLength(Folders) = 0) then
    Exit;
  Result := SuppressibleTaskDialogMsgBox(CustomMessage('KeepData'),
    FmtMessage(CustomMessage('KeepDataText'), [StringJoin(#13#10, Folders)]), mbConfirmation,
    MB_YESNO, [CustomMessage('Keep'), CustomMessage('Delete')], 0, IDYES) = IDNO;
end;

// Gives every microphone its original settings back and unregisters the audio effect. Without an answer
// (silent uninstall) a failure stops the uninstall: the tool that can repair it must not be deleted.
procedure RestoreMicrophones;
var
  ResultCode: Integer;
begin
  ResultCode := ApoCtl('uninstall --all --restart-audio');
  if (ResultCode <> 0) and (ResultCode <> ExitRestartPc) then
  begin
    if UninstallSilent or (SuppressibleTaskDialogMsgBox(CustomMessage('RestoreFailed'),
         CustomMessage('RestoreFailedText'), mbError,
         MB_YESNO or MB_DEFBUTTON2, [CustomMessage('RemoveAnyway'), CustomMessage('StopUninstall')], 0, IDNO) <> IDYES) then
      Abort;
    // Only writes the settings; Windows uses them after the restart.
    ApoCtl('uninstall --all --force');
    ResultCode := ExitRestartPc;
  end;
  RestartAfterUninstall := ResultCode = ExitRestartPc;
end;

// Called by Inno Setup at the end: true asks the user to restart the PC.
function UninstallNeedRestart: Boolean;
begin
  Result := RestartAfterUninstall;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Items: TArrayOfString;
  I: Integer;
begin
  case CurUninstallStep of
    usAppMutexCheck:
      begin
        if not ExitSomike then
        begin
          if not UninstallSilent then
            SuppressibleMsgBox(CustomMessage('StillRunning'), mbError, MB_OK, IDOK);
          Abort;
        end;
        DeleteUserData := AskToDeleteUserData;
      end;
    usUninstall:
      begin
        RestoreMicrophones;
        Items := AutostartUsers(ExpandConstant('{app}\Somike.exe'));
        for I := 0 to GetArrayLength(Items) - 1 do
        begin
          RegDeleteValue(HKU, Items[I] + '\' + RunKey, 'Somike');
          RegDeleteValue(HKU, Items[I] + '\' + RunApprovedKey, 'Somike');
        end;
      end;
    usPostUninstall:
      begin
        RegDeleteKeyIfEmpty(HKLM64, BackupKey + '\Endpoints');
        RegDeleteKeyIfEmpty(HKLM64, BackupKey);
        if DeleteUserData then
        begin
          Items := UserDataFolders;
          for I := 0 to GetArrayLength(Items) - 1 do
            if not DelTree(Items[I], True, True, True) then
              Log('Could not delete all of ' + Items[I]);
        end;
      end;
  end;
end;

; Installer for ClawHub (Inno Setup 6). Built by ..\build.cmd (dotnet publish -> ..\publish, then ISCC).
; Per-user install (no admin required unless .NET 10 Desktop Runtime needs downloading).

#define AppName "ClawHub"
#define AppExe "ClawHub.exe"
#define AppVersion GetVersionNumbersString("..\publish\ClawHub.exe")
#define RuntimeUrl "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe"

[Setup]
AppId={{9E5B2D41-6F8C-4A77-B3A1-8E1C5D2F7A40}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=carbonumbrella
AppComments={cm:AppComments}
DefaultDirName={localappdata}\Programs\ClawHub
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
OutputDir=..\publish\installer
OutputBaseFilename=ClawHub-Setup-{#AppVersion}
SetupIconFile=..\src\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/ultra
SolidCompression=yes
WizardStyle=modern
WizardSizePercent=100
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=no

[Languages]
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
ru.HelperFailed=Не удалось выполнить команду ClawHub %1 (код %2). Проверьте установку .NET 10 Desktop Runtime и повторите попытку.
en.HelperFailed=ClawHub command %1 failed (code %2). Check the .NET 10 Desktop Runtime installation and try again.
ru.AppComments=Единый центр настроек экрана, сна, подсветки и ввода для MSI Claw
ru.TaskAutostart=Запускать ClawHub при входе в Windows (в трее)
ru.TaskGroupExtra=Дополнительно:
ru.TaskDesktop=Создать ярлык на рабочем столе
ru.UninstallShortcut=Удалить ClawHub
ru.RunOpen=Открыть ClawHub
ru.DlTitle=Загрузка .NET 10
ru.DlDesc=Для работы нужна среда .NET 10 Desktop Runtime от Microsoft.
ru.DlFail=Не удалось скачать .NET 10:
ru.DlManual=Установите .NET 10 Desktop Runtime вручную с dotnet.microsoft.com.
ru.InstallFail=.NET 10 не установился (код
ru.LegacyPrompt=Обнаружены отдельные утилиты, функционал которых уже объединён в ClawHub:%n%n%1%n%nУдалить эти утилиты и их автозапуск перед установкой ClawHub?%nНажмите «Нет», чтобы отменить установку.
ru.LegacyTagRunning=запущена
ru.LegacyTagTask=автозапуск
ru.LegacyTagInstalled=установлена

en.AppComments=Unified display, sleep, Ambilight, and input hub for MSI Claw
en.TaskAutostart=Start ClawHub at Windows logon (in tray)
en.TaskGroupExtra=Additional options:
en.TaskDesktop=Create desktop shortcut
en.UninstallShortcut=Uninstall ClawHub
en.RunOpen=Launch ClawHub
en.DlTitle=Downloading .NET 10
en.DlDesc=.NET 10 Desktop Runtime from Microsoft is required.
en.DlFail=Failed to download .NET 10:
en.DlManual=Install .NET 10 Desktop Runtime manually from dotnet.microsoft.com.
en.InstallFail=.NET 10 installation failed (code
en.LegacyPrompt=Standalone utilities already integrated into ClawHub were detected:%n%n%1%n%nUninstall those standalone utilities and their startup tasks before installing ClawHub?%nClick No to cancel setup.
en.LegacyTagRunning=running
en.LegacyTagTask=autostart
en.LegacyTagInstalled=installed

[Tasks]
Name: "autostart"; Description: "{cm:TaskAutostart}"; GroupDescription: "{cm:TaskGroupExtra}"
Name: "desktopicon"; Description: "{cm:TaskDesktop}"; GroupDescription: "{cm:TaskGroupExtra}"

[Files]
Source: "..\publish\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autoprograms}\{cm:UninstallShortcut}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:RunOpen}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\{#AppExe}"; Parameters: "--quit"; RunOnceId: "QuitApp"; Flags: runhidden waituntilterminated
Filename: "{app}\{#AppExe}"; Parameters: "--set-autostart off"; RunOnceId: "RemoveTask"; Flags: runhidden waituntilterminated
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -Command ""Get-CimInstance Win32_Process | Where-Object {{ $_.ExecutablePath -eq '{app}\{#AppExe}' } | ForEach-Object {{ Stop-Process -Id $_.ProcessId -Force }; Start-Sleep -Milliseconds 300"""; RunOnceId: "KillApp"; Flags: runhidden waituntilterminated

[UninstallDelete]
Type: dirifempty; Name: "{app}"

[Code]
type
  TLegacyApp = record
    Name: string;
    ProcName: string;
    TaskName: string;
    UninstKey: string;
    Path1: string;
    Path2: string;
    Running: Boolean;
    HasTask: Boolean;
    Installed: Boolean;
  end;

var
  DownloadPage: TDownloadWizardPage;
  LegacyApps: array[0..3] of TLegacyApp;
  RemoveLegacyOnInstall: Boolean;

function RuntimeInstalled: Boolean;
var
  R: TFindRec;
begin
  Result := FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), R);
  if Result then FindClose(R);
end;

function TaskExists(const TaskName: string): Boolean;
var
  Code: Integer;
begin
  Result := Exec('schtasks.exe', '/Query /TN "' + TaskName + '"', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

function ProcessRunning(const ExeName: string): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{sys}\cmd.exe'), '/c tasklist /FI "IMAGENAME eq ' + ExeName + '" | find /I "' + ExeName + '" >nul', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

function UninstKeyExists(const KeyName: string): Boolean;
begin
  Result := False;
  if KeyName = '' then Exit;
  Result := RegKeyExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\' + KeyName) or
            RegKeyExists(HKLM, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\' + KeyName);
end;

procedure InitLegacyList;
var
  LocalApp: string;
begin
  LocalApp := ExpandConstant('{localappdata}');

  LegacyApps[0].Name := 'ArcSyncSwitch';
  LegacyApps[0].ProcName := 'ArcSyncSwitch.exe';
  LegacyApps[0].TaskName := 'ArcSyncSwitch';
  LegacyApps[0].UninstKey := '{8F4C2A19-7B3E-4D12-9A5E-3C6F8E2D4B01}_is1';
  LegacyApps[0].Path1 := LocalApp + '\Programs\ArcSyncSwitch';
  LegacyApps[0].Path2 := '';

  LegacyApps[1].Name := 'ClawAmbilight';
  LegacyApps[1].ProcName := 'ClawAmbilight.exe';
  LegacyApps[1].TaskName := 'ClawAmbilight';
  LegacyApps[1].UninstKey := '{6C1B7E2A-4F3D-4C8E-9B5A-2E7D1C0A9F31}_is1';
  LegacyApps[1].Path1 := LocalApp + '\Programs\ClawAmbilight';
  LegacyApps[1].Path2 := '';

  LegacyApps[2].Name := 'ClawSleep';
  LegacyApps[2].ProcName := 'ClawSleep.exe';
  LegacyApps[2].TaskName := 'ClawSleep';
  LegacyApps[2].UninstKey := '{4C7A91E2-8B35-4D6F-A21C-9E5F7B1D3A08}_is1';
  LegacyApps[2].Path1 := LocalApp + '\Programs\ClawSleep';
  LegacyApps[2].Path2 := '';

  LegacyApps[3].Name := 'kbdhaptic';
  LegacyApps[3].ProcName := 'kbdhaptic.exe';
  LegacyApps[3].TaskName := 'kbdhaptic';
  LegacyApps[3].UninstKey := '';
  LegacyApps[3].Path1 := LocalApp + '\kbdhaptic';
  LegacyApps[3].Path2 := LocalApp + '\Programs\kbdhaptic';
end;

function BuildLegacySummary: string;
var
  I: Integer;
  Tags, Line: string;
begin
  InitLegacyList;
  Result := '';
  for I := 0 to 3 do
  begin
    LegacyApps[I].Running := ProcessRunning(LegacyApps[I].ProcName);
    LegacyApps[I].HasTask := TaskExists(LegacyApps[I].TaskName);
    LegacyApps[I].Installed := DirExists(LegacyApps[I].Path1) or
      ((LegacyApps[I].Path2 <> '') and DirExists(LegacyApps[I].Path2)) or
      UninstKeyExists(LegacyApps[I].UninstKey);

    if LegacyApps[I].Running or LegacyApps[I].HasTask or LegacyApps[I].Installed then
    begin
      Tags := '';
      if LegacyApps[I].Running then Tags := CustomMessage('LegacyTagRunning');
      if LegacyApps[I].HasTask then
      begin
        if Tags <> '' then Tags := Tags + ', ';
        Tags := Tags + CustomMessage('LegacyTagTask');
      end;
      if LegacyApps[I].Installed then
      begin
        if Tags <> '' then Tags := Tags + ', ';
        Tags := Tags + CustomMessage('LegacyTagInstalled');
      end;
      Line := '- ' + LegacyApps[I].Name + ' (' + Tags + ')';
      if Result <> '' then Result := Result + #13#10;
      Result := Result + Line;
    end;
  end;
end;

function GetQuietUninstallExe(const KeyName: string): string;
var
  SubKey, Raw: string;
  P: Integer;
begin
  Result := '';
  if KeyName = '' then Exit;
  SubKey := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\' + KeyName;
  if not RegQueryStringValue(HKCU, SubKey, 'UninstallString', Raw) then
    if not RegQueryStringValue(HKLM, SubKey, 'UninstallString', Raw) then
      Exit;
  Raw := Trim(Raw);
  if (Length(Raw) > 1) and (Raw[1] = '"') then
  begin
    Delete(Raw, 1, 1);
    if Pos('"', Raw) > 0 then
      Result := Copy(Raw, 1, Pos('"', Raw) - 1)
    else
      Result := Raw;
  end
  else
  begin
    P := Pos('.exe ', Lowercase(Raw));
    if P > 0 then
      Result := Copy(Raw, 1, P + 3)
    else
      Result := Raw;
  end;
end;

function BackupLegacyLocalConfigs(const AppDir, SubName: string): Boolean;
var
  BackupDir: string;
  R: TFindRec;
begin
  Result := True;
  if not DirExists(AppDir) then Exit;
  BackupDir := ExpandConstant('{userappdata}\ClawHub\legacy-backup\' + SubName);
  if FindFirst(AppDir + '\*', R) then
  begin
    try
      repeat
        if (R.Attributes and FILE_ATTRIBUTE_DIRECTORY) = 0 then
        begin
          if (CompareText(ExtractFileExt(R.Name), '.ini') = 0) or
             (CompareText(ExtractFileExt(R.Name), '.json') = 0) or
             (CompareText(ExtractFileExt(R.Name), '.cfg') = 0) then
          begin
            if not ForceDirectories(BackupDir) then
            begin
              Result := False;
              Exit;
            end;
            if not CopyFile(AppDir + '\' + R.Name, BackupDir + '\' + R.Name, False) then
            begin
              Result := False;
              Exit;
            end;
          end;
        end;
      until not FindNext(R);
    finally
      FindClose(R);
    end;
  end
  else
    Result := False;
end;

procedure RemoveLegacyApps;
var
  I, Code: Integer;
  ExePath, UninstExe, ElevatedCmd: string;
  BackedUp: array[0..3] of Boolean;
begin
  ElevatedCmd := '';

  // Pass 1: Back up local configs, stop processes, and remove tasks (collect elevated fallback if needed)
  for I := 0 to 3 do
  begin
    BackedUp[I] := False;
    if not (LegacyApps[I].Running or LegacyApps[I].HasTask or LegacyApps[I].Installed) then Continue;

    if LegacyApps[I].Name = 'kbdhaptic' then
      BackedUp[I] := BackupLegacyLocalConfigs(LegacyApps[I].Path1, 'kbdhaptic-local') and
                     ((LegacyApps[I].Path2 = '') or BackupLegacyLocalConfigs(LegacyApps[I].Path2, 'kbdhaptic-programs'))
    else
      BackedUp[I] := BackupLegacyLocalConfigs(LegacyApps[I].Path1, LegacyApps[I].Name);
    if BackedUp[I] and (LegacyApps[I].Name <> 'kbdhaptic') then
      BackedUp[I] := BackupLegacyLocalConfigs(
        ExpandConstant('{userappdata}\' + LegacyApps[I].Name), LegacyApps[I].Name + '-roaming');
    if not BackedUp[I] then Continue;

    if (LegacyApps[I].Name <> 'kbdhaptic') and DirExists(LegacyApps[I].Path1) then
    begin
      ExePath := LegacyApps[I].Path1 + '\' + LegacyApps[I].ProcName;
      if FileExists(ExePath) then
        Exec(ExePath, '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code);
    end;

    Exec('taskkill.exe', '/IM "' + LegacyApps[I].ProcName + '" /F', '', SW_HIDE, ewWaitUntilTerminated, Code);
    Sleep(250);
    if ProcessRunning(LegacyApps[I].ProcName) then
    begin
      if ElevatedCmd <> '' then ElevatedCmd := ElevatedCmd + ' & ';
      ElevatedCmd := ElevatedCmd + 'taskkill /IM "' + LegacyApps[I].ProcName + '" /F';
    end;
    if not Exec('schtasks.exe', '/Delete /TN "' + LegacyApps[I].TaskName + '" /F', '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
    begin
      if TaskExists(LegacyApps[I].TaskName) then
      begin
        if ElevatedCmd <> '' then ElevatedCmd := ElevatedCmd + ' & ';
        ElevatedCmd := ElevatedCmd + 'schtasks /Delete /TN "' + LegacyApps[I].TaskName + '" /F';
      end;
    end;
  end;

  if ElevatedCmd <> '' then
    ShellExec('runas', ExpandConstant('{sys}\cmd.exe'), '/c ' + ElevatedCmd, '', SW_HIDE, ewWaitUntilTerminated, Code);

  // Pass 2: Now that processes are terminated, run uninstallers and clean directories/shortcuts
  for I := 0 to 3 do
  begin
    if not BackedUp[I] then Continue;

    UninstExe := GetQuietUninstallExe(LegacyApps[I].UninstKey);
    if (UninstExe <> '') and FileExists(UninstExe) then
      Exec(UninstExe, '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_HIDE, ewWaitUntilTerminated, Code);

    if DirExists(LegacyApps[I].Path1) then DelTree(LegacyApps[I].Path1, True, True, True);
    if (LegacyApps[I].Path2 <> '') and DirExists(LegacyApps[I].Path2) then DelTree(LegacyApps[I].Path2, True, True, True);
    DeleteFile(ExpandConstant('{userdesktop}\' + LegacyApps[I].Name + '.lnk'));
    DeleteFile(ExpandConstant('{userprograms}\' + LegacyApps[I].Name + '.lnk'));
    if LegacyApps[I].Name = 'ClawAmbilight' then
      DeleteFile(ExpandConstant('{userprograms}\Подсветка Claw.lnk'));
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', LegacyApps[I].Name);
  end;
end;

function InitializeSetup: Boolean;
var
  Summary: string;
begin
  Result := True;
  RemoveLegacyOnInstall := False;
  Summary := BuildLegacySummary;
  if Summary <> '' then
  begin
    if Pos('/REMOVELEGACY', UpperCase(GetCmdTail)) > 0 then
      RemoveLegacyOnInstall := True
    else if SuppressibleMsgBox(FmtMessage(CustomMessage('LegacyPrompt'), [Summary]), mbConfirmation, MB_YESNO, IDNO) = IDYES then
      RemoveLegacyOnInstall := True
    else
      Result := False;
  end;
end;

procedure InitializeWizard;
begin
  DownloadPage := CreateDownloadPage(CustomMessage('DlTitle'), CustomMessage('DlDesc'), nil);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Code: Integer;
begin
  Result := True;
  if (CurPageID = wpReady) and not RuntimeInstalled then
  begin
    DownloadPage.Clear;
    DownloadPage.Add('{#RuntimeUrl}', 'windowsdesktop-runtime-win-x64.exe', '');
    DownloadPage.Show;
    try
      try
        DownloadPage.Download;
      except
        SuppressibleMsgBox(CustomMessage('DlFail') + ' ' + AddPeriod(GetExceptionMessage) + #13#10 +
          CustomMessage('DlManual'), mbError, MB_OK, IDOK);
        Result := False;
        Exit;
      end;
    finally
      DownloadPage.Hide;
    end;
    if not ShellExec('', ExpandConstant('{tmp}\windowsdesktop-runtime-win-x64.exe'), '/install /quiet /norestart', '',
                     SW_SHOW, ewWaitUntilTerminated, Code) or not RuntimeInstalled then
    begin
      SuppressibleMsgBox(CustomMessage('InstallFail') + ' ' + IntToStr(Code) + ').', mbError, MB_OK, IDOK);
      Result := False;
    end;
  end;
end;

function SetProcessEnv(Name, Value: String): Boolean;
  external 'SetEnvironmentVariableW@kernel32.dll stdcall';

function InitializeUninstall(): Boolean;
begin
  Result := SetProcessEnv('DOTNET_DISABLE_GUI_ERRORS', '1');
end;

function RunHubCommand(const ExePath, Args: String): String;
var
  Code, Attempt: Integer;
  Previous: String;
begin
  // A hidden apphost error dialog would block the installer indefinitely.
  Previous := GetEnv('DOTNET_DISABLE_GUI_ERRORS');
  if not SetProcessEnv('DOTNET_DISABLE_GUI_ERRORS', '1') then
    RaiseException(SysErrorMessage(DLLGetLastError));
  try
    for Attempt := 1 to 2 do
    begin
      Code := -1;
      if Exec(ExePath, Args, '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0) then
      begin
        Log('ClawHub ' + Args + ' completed successfully');
        Result := '';
        Exit;
      end;
      Result := FmtMessage(CustomMessage('HelperFailed'), [Args, IntToStr(Code)]);
      Log(Result);
      if Attempt = 1 then Sleep(1000);
    end;
  finally
    SetProcessEnv('DOTNET_DISABLE_GUI_ERRORS', Previous);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  ExtractTemporaryFile('{#AppExe}');
  if RuntimeInstalled then
    Result := RunHubCommand(ExpandConstant('{tmp}\{#AppExe}'), '--quit');
  Sleep(400);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Args, Failure: String;
begin
  if CurStep <> ssPostInstall then Exit;
  if RemoveLegacyOnInstall then RemoveLegacyApps;
  if WizardIsTaskSelected('autostart') then Args := '--set-autostart on'
  else Args := '--set-autostart off';
  Failure := RunHubCommand(ExpandConstant('{app}\{#AppExe}'), Args);
  if Failure <> '' then RaiseException(Failure);
end;

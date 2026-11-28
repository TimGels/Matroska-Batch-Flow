#ifndef AppName
  #define AppName "Matroska Batch Flow"
#endif
#define AppExe "MatroskaBatchFlow.exe"
#ifndef AppIdValue
  #define AppIdValue "MatroskaBatchFlow.Unpackaged"
#endif
#define ConfirmSwitch "/MBFCONFIRM"

[Setup]
AppId={#AppIdValue}
SetupMutex={#AppIdValue}.Setup
AppName={#AppName}
AppVersion={#AppVersion}
VersionInfoVersion={#GetVersionNumbersString(PublishDir + "\" + AppExe)}
AppPublisher=Tim Gels
AppPublisherURL=https://matroskabatchflow.com/
DefaultDirName={autopf}\{#AppName}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
DisableProgramGroupPage=yes
SetupIconFile=MatroskaBatchFlow.ico
WizardSmallImageFile=WizardSmall.bmp
WizardImageAlphaFormat=defined
UninstallDisplayIcon={app}\{#AppExe}
Compression=lzma2
SolidCompression=yes

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,Binaries\libmediainfo.so"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"
Name: "{app}\Uninstall {#AppName}"; Filename: "{uninstallexe}"; Parameters: "/SILENT {#ConfirmSwitch}"

[Run]
Filename: "{app}\{#AppExe}"; Description: "Launch {#AppName}"; WorkingDir: "{app}"; Flags: postinstall nowait skipifsilent

[Messages]
FinishedHeadingLabel=Installation complete
FinishedLabel=[name] is ready to use.
FinishedLabelNoIcons=[name] is ready to use.
ClickFinish=
ConfirmUninstall=Uninstall %1 and keep local app data?%n%nTo choose whether to delete local app data, uninstall from Windows Settings instead.

[Code]
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#AppIdValue}_is1';
  LocalDataFolder = '{localappdata}\MatroskaBatchFlow';
  SetupVersion = '{#AppVersion}';

var
  PreviousVersion: String;
  Reinstalling: Boolean;
  UninstallConfirmed: Boolean;
  DeleteLocalData: Boolean;

function TryReleaseVersion(const Text: String; var Packed: Int64): Boolean;
var
  Canonical: String;
begin
  Result := StrToVersion(Text, Packed);
  if Result then
  begin
    { StrToVersion alone accepts empty strings and ignores extra components. }
    Canonical := VersionToStr(Packed);
    Result := (Canonical = Text) or (Canonical = Text + '.0');
  end;
end;

function ReadInstallState(var Installed: String; var SameVersion: Boolean): String;
var
  Current, Incoming: Int64;
  Comparison: Integer;
begin
  Result := '';
  Installed := '';
  SameVersion := False;
  if not TryReleaseVersion(SetupVersion, Incoming) then
  begin
    Result := 'Setup cannot compare the installer version: ' + SetupVersion;
    Exit;
  end;
  if not RegKeyExists(HKCU64, UninstallKey) then
    Exit;
  if not RegQueryStringValue(HKCU64, UninstallKey, 'DisplayVersion', Installed) or
     not TryReleaseVersion(Installed, Current) then
  begin
    Result := 'Setup could not verify the installed version of {#AppName}. No changes were made.';
    Exit;
  end;
  Comparison := ComparePackedVersion(Current, Incoming);
  SameVersion := Comparison = 0;
  if Comparison > 0 then
    Result := '{#AppName} ' + Installed + ' is already installed. This installer contains ' +
              SetupVersion + '. Downgrades are not supported.';
end;

function InitializeSetup: Boolean;
var
  Reason: String;
begin
  Reason := ReadInstallState(PreviousVersion, Reinstalling);
  Result := Reason = '';
  if not Result then
  begin
    Log(Reason);
    if not WizardSilent then
      MsgBox(Reason, mbError, MB_OK);
  end;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if (CurPageID <> wpReady) or (PreviousVersion = '') then
    Exit;

  if Reinstalling then
  begin
    WizardForm.PageNameLabel.Caption := 'Ready to reinstall';
    WizardForm.PageDescriptionLabel.Caption := 'Reinstall {#AppName} ' + SetupVersion + '.';
    WizardForm.ReadyLabel.Caption := 'Setup will replace the program files with a fresh copy of this version.';
    WizardForm.NextButton.Caption := '&Reinstall';
  end
  else
  begin
    WizardForm.PageNameLabel.Caption := 'Ready to update';
    WizardForm.PageDescriptionLabel.Caption := 'Update {#AppName} from ' + PreviousVersion + ' to ' + SetupVersion + '.';
    WizardForm.ReadyLabel.Caption := 'Setup will update the program files to the new version.';
    WizardForm.NextButton.Caption := '&Update';
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  CurrentVersion, TargetDir, DataDir, InstalledDir: String;
  SameVersion: Boolean;
begin
  { Setup may have waited for another installer after its startup check. }
  Result := ReadInstallState(CurrentVersion, SameVersion);
  if Result <> '' then
    Exit;
  if CurrentVersion <> PreviousVersion then
  begin
    Result := 'The installed version changed while Setup was open. Restart Setup to continue.';
    Exit;
  end;

  TargetDir := AddBackslash(ExpandFileName(WizardDirValue));
  DataDir := AddBackslash(ExpandConstant(LocalDataFolder));
  if CompareText(Copy(TargetDir, 1, Length(DataDir)), DataDir) = 0 then
    Result := 'Choose a program folder outside the local app data folder.'
  else if CurrentVersion <> '' then
  begin
    if not RegQueryStringValue(HKCU64, UninstallKey, 'InstallLocation', InstalledDir) or (InstalledDir = '') then
      Result := 'Setup could not verify the existing installation folder.'
    else if CompareText(TargetDir, AddBackslash(ExpandFileName(InstalledDir))) <> 0 then
      Result := 'Use the existing installation folder: ' + InstalledDir;
  end
  else if FileExists(TargetDir + '{#AppExe}') then
    Result := 'This folder already contains a copy of {#AppName}. Choose a different installation folder.';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Command: String;
begin
  if CurStep <> ssPostInstall then
    Exit;

  { /SILENT skips Inno's fixed Yes/No prompt. Only the interactive entry adds our confirmation instead. }
  if not RegQueryStringValue(HKCU, UninstallKey, 'QuietUninstallString', Command) then
    RaiseException('Could not read the registered uninstall command.');
  if not RegWriteStringValue(HKCU, UninstallKey, 'UninstallString', Command + ' {#ConfirmSwitch}') then
    RaiseException('Could not register the interactive uninstaller.');
end;

function InteractiveUninstallRequested: Boolean;
var
  I, SilentCount: Integer;
  Arg: String;
  FromUI: Boolean;
begin
  Result := False;
  SilentCount := 0;
  FromUI := False;
  for I := 1 to ParamCount do
  begin
    Arg := Uppercase(ParamStr(I));
    if Arg = '{#ConfirmSwitch}' then
      FromUI := True
    else if Arg = '/SILENT' then
      SilentCount := SilentCount + 1
    else if (Arg = '/VERYSILENT') or (Arg = '/SUPPRESSMSGBOXES') then
      Exit;
  end;
  { A caller appending another silent switch to UninstallString still gets a quiet uninstall. }
  Result := FromUI and (SilentCount = 1);
end;

procedure InitializeUninstallProgressForm;
var
  Form: TUninstallProgressForm;
  Page: TNewNotebookPage;
  Hint: TNewStaticText;
  DeleteBox: TNewCheckBox;
  UninstallButton: TNewButton;
  ProgressTitle, ProgressDescription: String;
begin
  if not InteractiveUninstallRequested then
    Exit;

  Form := UninstallProgressForm;
  ProgressTitle := Form.PageNameLabel.Caption;
  ProgressDescription := Form.PageDescriptionLabel.Caption;
  Page := TNewNotebookPage.Create(Form);
  UninstallButton := TNewButton.Create(Form);
  try
    Page.Notebook := Form.InnerNotebook;
    Form.InnerNotebook.ActivePage := Page;
    Form.PageNameLabel.Caption := 'Uninstall options';
    Form.PageDescriptionLabel.Caption := 'Choose Uninstall to remove {#AppName} from this computer.';

    DeleteBox := TNewCheckBox.Create(Page);
    DeleteBox.Parent := Page;
    DeleteBox.SetBounds(Form.StatusLabel.Left, Form.StatusLabel.Top, Form.StatusLabel.Width, ScaleY(22));
    DeleteBox.Caption := 'Also delete local app data';
    DeleteBox.Checked := False;
    DeleteBox.Visible := DirExists(ExpandConstant(LocalDataFolder));

    Hint := TNewStaticText.Create(Page);
    Hint.Parent := Page;
    if DeleteBox.Visible then
    begin
      Hint.SetBounds(DeleteBox.Left + ScaleX(18), DeleteBox.Top + DeleteBox.Height + ScaleY(4),
                     DeleteBox.Width - ScaleX(18), ScaleY(22));
      Hint.Caption := 'Standalone copies use this data too.';
    end
    else
    begin
      Hint.SetBounds(DeleteBox.Left, DeleteBox.Top, DeleteBox.Width, ScaleY(22));
      Hint.Caption := 'No local app data was found for this Windows user.';
    end;

    UninstallButton.Parent := Form.CancelButton.Parent;
    UninstallButton.SetBounds(Form.CancelButton.Left - Form.CancelButton.Width - ScaleX(8),
                              Form.CancelButton.Top, Form.CancelButton.Width, Form.CancelButton.Height);
    UninstallButton.Anchors := [akRight, akBottom];
    UninstallButton.Caption := 'Uninstall';
    UninstallButton.ModalResult := mrOk;
    Form.CancelButton.Enabled := True;
    Form.CancelButton.Default := True;
    Form.CancelButton.ModalResult := mrCancel;
    Form.ActiveControl := Form.CancelButton;
    UninstallConfirmed := Form.ShowModal() = mrOk;
    DeleteLocalData := UninstallConfirmed and DeleteBox.Visible and DeleteBox.Checked;
  finally
    Form.CancelButton.Default := False;
    Form.CancelButton.Enabled := False;
    Form.CancelButton.ModalResult := mrNone;
    Form.InnerNotebook.ActivePage := Form.InstallingPage;
    Form.PageNameLabel.Caption := ProgressTitle;
    Form.PageDescriptionLabel.Caption := ProgressDescription;
    UninstallButton.Free();
    Page.Free();
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  { usUninstall is the last cancellable event before Inno removes any files or registry entries. }
  if (CurUninstallStep = usUninstall) and InteractiveUninstallRequested and not UninstallConfirmed then
    Abort;
  if (CurUninstallStep <> usPostUninstall) or not DeleteLocalData then
    Exit;

  DataDir := ExpandConstant(LocalDataFolder);
  if not DirExists(DataDir) then
    Exit;

  if not DelTree(DataDir, True, True, True) then
  begin
    Log('Could not delete all local app data from: ' + DataDir);
    MsgBox('Some app data could not be deleted. Close any running copies of {#AppName}, then remove the remaining files from:' + #13#10 +
           DataDir, mbError, MB_OK);
  end;
end;
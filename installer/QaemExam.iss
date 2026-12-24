#define MyAppName "Qaem Exam Maker"
#ifndef MyAppVersion
  #define MyAppVersion "0.3.0-beta.2"
#endif
#define MyAppPublisher "Qaem System"
#define MyAppExeName "QaemExam.exe"
#define ProductKeyHash "5EB015653A5FE316FD3307E30ADFC9ECF35A112755B63DB312595658E6FCC599"

[Setup]
AppId={{8E4C126A-8E0C-4CB1-AB0C-4B7E7C8B22D2}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf64}\QaemSystem\QaemExam
DefaultGroupName={#MyAppName}
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64
MinVersion=10.0
PrivilegesRequired=admin
WizardStyle=modern
SetupIconFile=..\assets\qaemexam.ico
UninstallDisplayIcon={app}\Assets\qaemexam.ico
OutputDir=..\artifacts
OutputBaseFilename=QaemExam-Setup
Compression=lzma2
SolidCompression=yes
DisableProgramGroupPage=yes
CloseApplications=yes
RestartApplications=no
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} installer

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional icons:"; Flags: checkedonce

[Dirs]
Name: "{commonappdata}\QaemSystem\QaemExam"; Permissions: users-modify

[Files]
Source: "..\assets\qaemexam.ico"; DestDir: "{app}\Assets"; Flags: ignoreversion
Source: "..\artifacts\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\qaemexam.ico"; IconIndex: 0
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\qaemexam.ico"; IconIndex: 0; Tasks: desktopicon

[Registry]
Root: HKLM64; Subkey: "SOFTWARE\QaemSystem\QaemExam"; Flags: uninsdeletekey
Root: HKLM64; Subkey: "SOFTWARE\QaemSystem\QaemExam"; ValueType: string; ValueName: "InstallLocation"; ValueData: "{app}"; Flags: uninsdeletevalue

[UninstallDelete]
Type: filesandordirs; Name: "{commonappdata}\QaemSystem\QaemExam"

[Code]
var
  SerialPage: TWizardPage;
  SerialBoxes: array[0..3] of TNewEdit;
  SerialPasteButton: TNewButton;
  ActivationAccepted: Boolean;
  UpdatingSerialBoxes: Boolean;

function NormalizeKey(Value: String): String;
var
  I: Integer;
  C: Char;
begin
  Result := '';
  for I := 1 to Length(Value) do
  begin
    C := Value[I];
    case C of
      '۰', '٠': Result := Result + '0';
      '۱', '١': Result := Result + '1';
      '۲', '٢': Result := Result + '2';
      '۳', '٣': Result := Result + '3';
      '۴', '٤': Result := Result + '4';
      '۵', '٥': Result := Result + '5';
      '۶', '٦': Result := Result + '6';
      '۷', '٧': Result := Result + '7';
      '۸', '٨': Result := Result + '8';
      '۹', '٩': Result := Result + '9';
    else
      if (C >= '0') and (C <= '9') then
        Result := Result + C;
    end;
  end;
end;

function IsValidProductKey(Value: String): Boolean;
var
  KeyText: String;
begin
  KeyText := NormalizeKey(Value);
  Result := (Length(KeyText) = 16) and
    (CompareText(GetSHA256OfString(KeyText), '{#ProductKeyHash}') = 0);
end;

function GetSerialIndex(Sender: TObject): Integer;
var
  I: Integer;
begin
  Result := -1;
  for I := 0 to 3 do
    if SerialBoxes[I] = Sender then
    begin
      Result := I;
      Exit;
    end;
end;

procedure DistributeSerial(Value: String; StartIndex: Integer);
var
  I: Integer;
  Chunk: String;
begin
  UpdatingSerialBoxes := True;
  try
    for I := 0 to 3 do
    begin
      Chunk := '';
      if I >= StartIndex then
      begin
        Chunk := Copy(Value, (I - StartIndex) * 4 + 1, 4);
        SerialBoxes[I].Text := Chunk;
      end;
    end;
  finally
    UpdatingSerialBoxes := False;
  end;

  if Length(Value) >= 16 then
    WizardForm.ActiveControl := SerialBoxes[3]
  else if StartIndex < 3 then
  begin
    I := StartIndex + (Length(Value) div 4);
    if I > 3 then
      I := 3;
    WizardForm.ActiveControl := SerialBoxes[I];
  end
  else
    WizardForm.ActiveControl := SerialBoxes[3];
end;

procedure SerialBoxChange(Sender: TObject);
var
  Index: Integer;
  KeyText: String;
begin
  if UpdatingSerialBoxes then
    Exit;

  Index := GetSerialIndex(Sender);
  if Index < 0 then
    Exit;

  KeyText := NormalizeKey(SerialBoxes[Index].Text);

  // A full key pasted into any field is spread over all four segments.
  if Length(KeyText) = 16 then
  begin
    DistributeSerial(KeyText, 0);
    Exit;
  end;

  if Length(KeyText) > 16 then
  begin
    DistributeSerial('', 0);
    Exit;
  end;

  // Multi-character pastes and pasted values containing separators are normalized
  // and carried forward, while ordinary typing advances after each four digits.
  if Length(KeyText) > 4 then
  begin
    if Length(KeyText) > (4 - Index) * 4 then
      Index := 0;
    DistributeSerial(KeyText, Index);
    Exit;
  end;

  UpdatingSerialBoxes := True;
  try
    if SerialBoxes[Index].Text <> KeyText then
      SerialBoxes[Index].Text := KeyText;
  finally
    UpdatingSerialBoxes := False;
  end;

  if Length(KeyText) = 4 then
  begin
    if Index < 3 then
      WizardForm.ActiveControl := SerialBoxes[Index + 1]
    else
      WizardForm.ActiveControl := WizardForm.NextButton;
  end;
end;

procedure SerialBoxKeyPress(Sender: TObject; var Key: Char);
begin
  // Leave Ctrl/Alt shortcuts (including Ctrl+V) to the native edit control.
  if (Ord(Key) < 32) or (Key = #8) then
    Exit;

  if Pos(Key, '0123456789۰۱۲۳۴۵۶۷۸۹٠١٢٣٤٥٦٧٨٩') = 0 then
    Key := #0;
end;

procedure PasteMasterKey;
var
  I: Integer;
begin
  UpdatingSerialBoxes := True;
  try
    for I := 0 to 3 do
      SerialBoxes[I].Text := '';
  finally
    UpdatingSerialBoxes := False;
  end;

  WizardForm.ActiveControl := SerialBoxes[0];
  SerialBoxes[0].SelStart := 0;
  SerialBoxes[0].SelLength := 0;
  SendMessage(SerialBoxes[0].Handle, $0302, 0, 0); // WM_PASTE
end;

procedure SerialBoxKeyDown(Sender: TObject; var Key: Word; Shift: TShiftState);
var
  Index: Integer;
begin
  if (Key = Ord('V')) and (ssCtrl in Shift) then
  begin
    Key := 0;
    PasteMasterKey;
    Exit;
  end;

  if (Key = 8) and (Sender is TNewEdit) then
  begin
    Index := GetSerialIndex(Sender);
    if (Index > 0) and (SerialBoxes[Index].Text = '') then
    begin
      Key := 0;
      WizardForm.ActiveControl := SerialBoxes[Index - 1];
      SerialBoxes[Index - 1].SelStart := Length(SerialBoxes[Index - 1].Text);
    end;
  end;
end;

procedure SerialPasteButtonClick(Sender: TObject);
begin
  PasteMasterKey;
end;

function GetSerialValue: String;
var
  I: Integer;
begin
  Result := '';
  for I := 0 to 3 do
    Result := Result + NormalizeKey(SerialBoxes[I].Text);
end;

function InitializeSetup: Boolean;
var
  SilentKey: String;
begin
  Result := True;
  ActivationAccepted := False;
  UpdatingSerialBoxes := False;

  if WizardSilent then
  begin
    SilentKey := ExpandConstant('{param:SERIAL|}');
    ActivationAccepted := IsValidProductKey(SilentKey);
    if not ActivationAccepted then
    begin
      Log('Silent setup was rejected because no valid /SERIAL parameter was supplied.');
      Result := False;
    end;
  end;
end;

procedure InitializeWizard;
var
  I: Integer;
  L: TNewStaticText;
begin
  SerialPage := CreateCustomPage(wpWelcome, 'Product Activation',
    'Enter the 16-digit master key. This installation will be bound to this computer.');

  L := TNewStaticText.Create(SerialPage);
  L.Parent := SerialPage.Surface;
  L.Caption := 'Product key (16 digits):';
  L.Left := 0;
  L.Top := ScaleY(18);
  L.Width := SerialPage.SurfaceWidth;

  for I := 0 to 3 do
  begin
    SerialBoxes[I] := TNewEdit.Create(SerialPage);
    SerialBoxes[I].Parent := SerialPage.Surface;
    SerialBoxes[I].Left := ScaleX(8) + I * (ScaleX(84) + ScaleX(10));
    SerialBoxes[I].Top := ScaleY(52);
    SerialBoxes[I].Width := ScaleX(84);
    SerialBoxes[I].Height := ScaleY(34);
    SerialBoxes[I].MaxLength := 64;
    SerialBoxes[I].Font.Name := 'Consolas';
    SerialBoxes[I].Font.Size := 14;
    SerialBoxes[I].OnKeyPress := @SerialBoxKeyPress;
    SerialBoxes[I].OnKeyDown := @SerialBoxKeyDown;
    SerialBoxes[I].OnChange := @SerialBoxChange;
  end;

  SerialPasteButton := TNewButton.Create(SerialPage);
  SerialPasteButton.Parent := SerialPage.Surface;
  SerialPasteButton.Caption := 'Paste from clipboard';
  SerialPasteButton.Left := ScaleX(8);
  SerialPasteButton.Top := ScaleY(102);
  SerialPasteButton.Width := ScaleX(150);
  SerialPasteButton.Height := ScaleY(30);
  SerialPasteButton.OnClick := @SerialPasteButtonClick;

  L := TNewStaticText.Create(SerialPage);
  L.Parent := SerialPage.Surface;
  L.Caption := 'Paste the complete key with Ctrl+V or use the Paste button. Typing advances automatically.';
  L.Left := ScaleX(170);
  L.Top := ScaleY(108);
  L.Width := SerialPage.SurfaceWidth - ScaleX(170);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  KeyText: String;
begin
  Result := True;

  // Silent CI/enterprise installs have no visible serial controls. InitializeSetup
  // has already validated the /SERIAL parameter, so do not block on hidden fields.
  if WizardSilent then
  begin
    Result := ActivationAccepted;
    Exit;
  end;

  if CurPageID <> SerialPage.ID then
    Exit;

  KeyText := GetSerialValue;

  if Length(KeyText) <> 16 then
  begin
    MsgBox('The product key must contain exactly 16 digits.', mbError, MB_OK);
    Result := False;
    Exit;
  end;

  if not IsValidProductKey(KeyText) then
  begin
    MsgBox('The product key is not valid.', mbError, MB_OK);
    Result := False;
    Exit;
  end;

  ActivationAccepted := True;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  MachineId: String;
begin
  if CurStep = ssPostInstall then
  begin
    if not ActivationAccepted then
      RaiseException('A valid product activation was not completed before installation.');

    if not RegQueryStringValue(HKLM64, 'SOFTWARE\Microsoft\Cryptography',
      'MachineGuid', MachineId) then
      RaiseException('The Windows machine identifier could not be read.');

    if not ForceDirectories(ExpandConstant('{commonappdata}\QaemSystem\QaemExam')) then
      RaiseException('The machine license directory could not be prepared.');

    if not RegWriteStringValue(HKLM64, 'SOFTWARE\QaemSystem\QaemExam',
      'InstallLocation', ExpandConstant('{app}')) then
      RaiseException('The installation path could not be registered.');

    if not RegWriteStringValue(HKLM64, 'SOFTWARE\QaemSystem\QaemExam',
      'MachineBinding', GetSHA256OfString(MachineId)) then
      RaiseException('The machine binding could not be written to the registry.');

    if not RegWriteStringValue(HKLM64, 'SOFTWARE\QaemSystem\QaemExam',
      'ActivationProof', GetSHA256OfString(MachineId + '|' + '{#ProductKeyHash}')) then
      RaiseException('The machine activation proof could not be written to the registry.');
  end;
end;

#define MyAppName "Qaem Exam Maker"
#ifndef MyAppVersion
  #define MyAppVersion "0.2.0"
#endif
#define MyAppPublisher "Qaem System"
#define MyAppExeName "QaemExam.exe"
#define ProductKeyHash "921E0EEAF35F9C088346622AC9D60C5AB777C2BF4A81E033F8136391CD9D1F55"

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
SetupIconFile=..\src\QaemExam.Desktop\Assets\qaemexam.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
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
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional icons:"; Flags: unchecked

[Files]
Source: "..\artifacts\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; IconIndex: 0
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; IconIndex: 0; Tasks: desktopicon

[Registry]
Root: HKLM64; Subkey: "SOFTWARE\QaemSystem\QaemExam"; Flags: uninsdeletekey
Root: HKLM64; Subkey: "SOFTWARE\QaemSystem\QaemExam"; ValueType: string; ValueName: "InstallLocation"; ValueData: "{app}"; Flags: uninsdeletevalue

[Code]
var
  SerialPage: TWizardPage;
  SerialBoxes: array[0..3] of TNewEdit;
  ActivationAccepted: Boolean;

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

function InitializeSetup: Boolean;
var
  SilentKey: String;
begin
  Result := True;
  ActivationAccepted := False;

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

procedure SerialBoxKeyPress(Sender: TObject; var Key: Char);
begin
  if (Key = #8) or ((Key >= '0') and (Key <= '9')) then
    Exit;
  Key := #0;
end;

procedure InitializeWizard;
var
  I: Integer;
  L: TNewStaticText;
begin
  SerialPage := CreateCustomPage(wpWelcome, 'Product Activation',
    'Enter your 16-digit product key. The license will be bound to this computer.');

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
    SerialBoxes[I].MaxLength := 4;
    SerialBoxes[I].Font.Name := 'Consolas';
    SerialBoxes[I].Font.Size := 14;
    SerialBoxes[I].OnKeyPress := @SerialBoxKeyPress;
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  KeyText: String;
  I: Integer;
begin
  Result := True;

  // Silent CI/enterprise installs have no visible serial controls. InitializeSetup
  // has already validated the /SERIAL argument, so do not block on hidden fields.
  if WizardSilent then
  begin
    Result := ActivationAccepted;
    Exit;
  end;

  if CurPageID <> SerialPage.ID then
    Exit;

  KeyText := '';
  for I := 0 to 3 do
    KeyText := KeyText + NormalizeKey(SerialBoxes[I].Text);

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

    if not RegWriteStringValue(HKLM64, 'SOFTWARE\QaemSystem\QaemExam',
      'MachineBinding', GetSHA256OfString(MachineId)) then
      RaiseException('The license could not be written to the Windows registry.');

    if not RegWriteStringValue(HKLM64, 'SOFTWARE\QaemSystem\QaemExam',
      'ActivationProof', GetSHA256OfString(MachineId + '|' + '{#ProductKeyHash}')) then
      RaiseException('ثبت مجوز در رجیستری ویندوز ناموفق بود.');
  end;
end;

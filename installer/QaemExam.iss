#define MyAppName "آزمون‌ساز قائم"
#define MyAppVersion "0.2.0"
#define MyAppPublisher "QaemSystem"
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
Name: "persian"; MessagesFile: "Farsi.isl"

[Tasks]
Name: "desktopicon"; Description: "ایجاد میانبر روی دسکتاپ"; GroupDescription: "میانبرها:"; Flags: unchecked

[Files]
Source: "..\artifacts\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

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

procedure InitializeWizard;
var
  I: Integer;
  L: TNewStaticText;
begin
  SerialPage := CreateCustomPage(wpWelcome, 'فعال‌سازی آزمون‌ساز قائم',
    'سریال محصول را در چهار کادر وارد کنید. این مجوز به همین رایانه متصل می‌شود.');

  L := TNewStaticText.Create(SerialPage);
  L.Parent := SerialPage.Surface;
  L.Caption := 'کد محصول ۱۶ رقمی:';
  L.Left := 0;
  L.Top := ScaleY(18);
  L.Width := SerialPage.SurfaceWidth;

  for I := 0 to 3 do
  begin
    SerialBoxes[I] := TNewEdit.Create(SerialPage);
    SerialBoxes[I].Parent := SerialPage.Surface;
    SerialBoxes[I].Left := ScaleX(8) + I * (ScaleX(72) + ScaleX(8));
    SerialBoxes[I].Top := ScaleY(52);
    SerialBoxes[I].Width := ScaleX(72);
    SerialBoxes[I].MaxLength := 4;
    SerialBoxes[I].CharCase := ecUpperCase;
    SerialBoxes[I].Font.Size := 14;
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
    MsgBox('سریال باید دقیقاً ۱۶ رقم باشد.', mbError, MB_OK);
    Result := False;
    Exit;
  end;

  if not IsValidProductKey(KeyText) then
  begin
    MsgBox('سریال محصول معتبر نیست.', mbError, MB_OK);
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
      RaiseException('فعال‌سازی معتبر پیش از نصب ثبت نشده است.');

    if not RegQueryStringValue(HKLM64, 'SOFTWARE\Microsoft\Cryptography',
      'MachineGuid', MachineId) then
      RaiseException('شناسه سخت‌افزاری ویندوز قابل خواندن نیست.');

    if not RegWriteStringValue(HKLM64, 'SOFTWARE\QaemSystem\QaemExam',
      'MachineBinding', GetSHA256OfString(MachineId)) then
      RaiseException('ثبت مجوز در رجیستری ویندوز ناموفق بود.');

    if not RegWriteStringValue(HKLM64, 'SOFTWARE\QaemSystem\QaemExam',
      'ActivationProof', GetSHA256OfString(MachineId + '|' + '{#ProductKeyHash}')) then
      RaiseException('ثبت مجوز در رجیستری ویندوز ناموفق بود.');
  end;
end;

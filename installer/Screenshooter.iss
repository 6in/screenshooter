; Inno Setup 6 用。GitHub Actions (.github/workflows/release.yml) から使う。
; 手元で作る場合: dotnet publish src/Screenshooter -c Release -r win-x64 --self-contained false -o publish
;                 ISCC installer\Screenshooter.iss

#ifndef AppVersion
  #define AppVersion "0.1.10"
#endif
#define RuntimeUrl "https://dotnet.microsoft.com/ja-jp/download/dotnet/10.0"

[Setup]
AppId={{6E0B6C0E-6B0F-4B52-9C0B-3B7B1C5E8D21}
AppName=Screenshooter
AppVersion={#AppVersion}
AppPublisher=ohya
AppPublisherURL=https://github.com/6in/screenshooter
AppMutex=Screenshooter-Running
DefaultDirName={autopf}\Screenshooter
DefaultGroupName=Screenshooter
DisableProgramGroupPage=yes
; 管理者権限なしで、現在のユーザーにだけインストールする
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0
LicenseFile=..\LICENSE
SetupIconFile=..\src\Screenshooter\Assets\app.ico
UninstallDisplayIcon={app}\Screenshooter.exe
OutputDir=..\dist
OutputBaseFilename=Screenshooter-{#AppVersion}-setup
VersionInfoVersion={#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"

[Tasks]
Name: "desktopicon"; Description: "デスクトップにアイコンを作成する"; Flags: unchecked
Name: "startup"; Description: "Windows の起動時にトレイに常駐する"; Flags: unchecked

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Screenshooter"; Filename: "{app}\Screenshooter.exe"
Name: "{autodesktop}\Screenshooter"; Filename: "{app}\Screenshooter.exe"; Tasks: desktopicon
Name: "{autostartup}\Screenshooter"; Filename: "{app}\Screenshooter.exe"; Parameters: "--tray"; Tasks: startup

; 「送る」と「プログラムから開く」への登録は、アプリの設定画面で利用者が行う
[UninstallDelete]
Type: files; Name: "{usersendto}\Screenshooter.lnk"

[Run]
Filename: "{app}\Screenshooter.exe"; Description: "Screenshooter を起動する"; Flags: nowait postinstall skipifsilent; Check: HasRuntime

[Code]
const
  EVENT_MODIFY_STATE = 2;

function OpenEvent(Access: DWORD; Inherit: BOOL; Name: String): THandle; external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(Handle: THandle): BOOL; external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): BOOL; external 'CloseHandle@kernel32.dll stdcall';

// AI のアプリが起動した中継役 (Screenshooter.exe --mcp) が残っていると、ファイルを置き換えられないので終わらせる
procedure StopMcp;
var
  Handle: THandle;
begin
  Handle := OpenEvent(EVENT_MODIFY_STATE, False, 'Screenshooter-Mcp-Exit');
  if Handle = 0 then Exit;
  SetEvent(Handle);
  CloseHandle(Handle);
  Sleep(1500);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopMcp;
  Result := '';
end;

// アプリの設定画面で登録した「プログラムから開く」を消す (src/Screenshooter/Services/OpenWithEntry.cs)
procedure RemoveOpenWithFor(const Extension: String);
begin
  RegDeleteValue(HKEY_CURRENT_USER, 'Software\Classes\' + Extension + '\OpenWithProgids', 'Screenshooter.Image');
end;

procedure RemoveOpenWith;
begin
  RemoveOpenWithFor('.png');
  RemoveOpenWithFor('.jpg');
  RemoveOpenWithFor('.jpeg');
  RemoveOpenWithFor('.bmp');
  RemoveOpenWithFor('.gif');
  RemoveOpenWithFor('.tif');
  RemoveOpenWithFor('.tiff');
  RemoveOpenWithFor('.webp');
  RegDeleteKeyIncludingSubkeys(HKEY_CURRENT_USER, 'Software\Classes\Screenshooter.Image');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    StopMcp;
    RemoveOpenWith;
  end;
end;

function HasRuntime: Boolean;
var
  Found: TFindRec;
begin
  Result := FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), Found);
  if Result then FindClose(Found);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
begin
  if (CurStep = ssPostInstall) and not WizardSilent and not HasRuntime then
    if MsgBox('Screenshooter の実行には「.NET 10 デスクトップ ランタイム (x64)」が必要ですが、見つかりませんでした。' + #13#10#13#10
      + '次のページから入手してください。' + #13#10 + '{#RuntimeUrl}' + #13#10#13#10 + '今すぐこのページを開きますか？',
      mbConfirmation, MB_YESNO) = IDYES then
      ShellExec('open', '{#RuntimeUrl}', '', '', SW_SHOWNORMAL, ewNoWait, Code);
end;
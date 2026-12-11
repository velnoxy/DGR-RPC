; PukeyRpc installer (Inno Setup 6). Build with: ISCC.exe installer\PukeyRpc.iss   (run installer\build-payload.ps1 first)
#define AppName "DGR RPC"
#define AppVersion "0.1.0"
#define GameDirName "PUKEY_GODDESS_SHOT_TRICK"

[Setup]
AppId={{6B1B2E64-5C0D-4F6E-9A55-7D2E0C5A9F11}
AppName={#AppName}
AppVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\{#AppName}
DefaultGroupName={#AppName}
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=..\dist
OutputBaseFilename=DGR RPC Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
DisableProgramGroupPage=yes
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\DGR RPC.exe
SetupIconFile=..\PukeyRpcSettings\app.ico
AppMutex=Local\PukeyRpcSettings
LicenseFile=stage\THIRD_PARTY_NOTICES.txt
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "DGR-RPC"; Flags: deletevalue uninsdeletevalue

[Files]
; settings app + repair payload
Source: "stage\DGR RPC.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "stage\payload\*"; DestDir: "{app}\payload"; Flags: ignoreversion recursesubdirs createallsubdirs
; UE4SS (only files that do not exist yet; never overwrite a user's UE4SS settings)
Source: "stage\payload\Win64\*"; DestDir: "{code:Win64Dir}"; Flags: onlyifdoesntexist recursesubdirs createallsubdirs uninsneveruninstall
; our mod: always refresh scripts, keep the user's config
Source: "stage\payload\Mods\PukeyRpc\*"; DestDir: "{code:ModDir}"; Excludes: "config.json"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "stage\payload\Mods\PukeyRpc\config.json"; DestDir: "{code:ModDir}"; Flags: onlyifdoesntexist

[Icons]
; directly in the Start menu list (no sub-folder), so it shows up in Start search too
Name: "{autoprograms}\DGR RPC"; Filename: "{app}\DGR RPC.exe"; IconFilename: "{app}\DGR RPC.exe"
; also next to the game's own Steam shortcuts: Start Menu\Programs\Steam
Name: "{userprograms}\Steam\DGR RPC"; Filename: "{app}\DGR RPC.exe"; IconFilename: "{app}\DGR RPC.exe"
Name: "{autodesktop}\DGR RPC"; Filename: "{app}\DGR RPC.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\DGR RPC.exe"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; close the tray app (also clears the Discord card) before files are removed
Filename: "taskkill.exe"; Parameters: "/F /IM ""DGR RPC.exe"""; Flags: runhidden; RunOnceId: "StopApp"

[UninstallDelete]
Type: filesandordirs; Name: "{code:ModDir}"
Type: files; Name: "{localappdata}\PukeyRpc\install.json"

[Code]
var
  GamePage: TInputDirWizardPage;
  Win64Path: String;

function FindSteamGame(): String;
var
  Steam, Vdf, Line, P: String;
  Lines: TArrayOfString;
  I, A, B: Integer;
  Cands: TStringList;
begin
  Result := '';
  Cands := TStringList.Create;
  try
    if not RegQueryStringValue(HKCU, 'Software\Valve\Steam', 'SteamPath', Steam) then
      Steam := ExpandConstant('{commonpf32}\Steam');
    StringChangeEx(Steam, '/', '\', True);
    Cands.Add(Steam);
    Vdf := Steam + '\steamapps\libraryfolders.vdf';
    if FileExists(Vdf) and LoadStringsFromFile(Vdf, Lines) then
      for I := 0 to GetArrayLength(Lines) - 1 do
      begin
        Line := Lines[I];
        A := Pos('"path"', Line);
        if A > 0 then
        begin
          Delete(Line, 1, A + 5);
          A := Pos('"', Line);
          if A > 0 then
          begin
            Delete(Line, 1, A);
            B := Pos('"', Line);
            if B > 0 then
            begin
              P := Copy(Line, 1, B - 1);
              StringChangeEx(P, '\\', '\', True);
              Cands.Add(P);
            end;
          end;
        end;
      end;
    for I := 0 to Cands.Count - 1 do
      if DirExists(Cands[I] + '\steamapps\common\{#GameDirName}\{#GameDirName}\Binaries\Win64') then
      begin
        Result := Cands[I] + '\steamapps\common\{#GameDirName}';
        Exit;
      end;
  finally
    Cands.Free;
  end;
end;

procedure InitializeWizard();
begin
  GamePage := CreateInputDirPage(wpWelcome,
    CustomMessage('GameTitle'), CustomMessage('GameSub'), '', False, '');
  GamePage.Add('');
  GamePage.Values[0] := FindSteamGame();
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID = GamePage.ID then
  begin
    Win64Path := GamePage.Values[0] + '\{#GameDirName}\Binaries\Win64';
    if not DirExists(Win64Path) then
    begin
      MsgBox(CustomMessage('GameMissing'), mbError, MB_OK);
      Result := False;
    end
    else if FileExists(Win64Path + '\dwmapi.dll') and not DirExists(Win64Path + '\ue4ss') then
      Result := MsgBox(CustomMessage('DwmapiExists'), mbConfirmation, MB_YESNO) = IDYES;
  end;
end;

function Win64Dir(Param: String): String; begin Result := Win64Path; end;
function ModDir(Param: String): String; begin Result := Win64Path + '\ue4ss\Mods\PukeyRpc'; end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Json: String;
begin
  if CurStep = ssPostInstall then
  begin
    SaveStringToFile(Win64Path + '\ue4ss\Mods\PukeyRpc\enabled.txt', '', False);
    // the Lua mod reads this to launch the tray app together with the game
    SaveStringToFile(Win64Path + '\ue4ss\Mods\PukeyRpc\launcher.txt', ExpandConstant('{app}\DGR RPC.exe'), False);
    ForceDirectories(ExpandConstant('{localappdata}\PukeyRpc'));
    Json := '{"win64Dir":"' + Win64Path + '"}';
    StringChangeEx(Json, '\', '\\', True);
    SaveStringToFile(ExpandConstant('{localappdata}\PukeyRpc\install.json'), Json, False);
  end;
end;

[CustomMessages]
turkish.GameTitle=Oyun klasörü
turkish.GameSub=Drunken Goddess Reflux (PUKEY GODDESS SHOT TRICK) klasörünü seç. Otomatik bulunduysa değiştirme.
turkish.GameMissing=Bu klasörde oyun bulunamadı. "steamapps\common\PUKEY_GODDESS_SHOT_TRICK" klasörünü seç.
turkish.DwmapiExists=Oyun klasöründe başka bir dwmapi.dll var. Kurulum UE4SS'i bunun yanına kurmaz. Yine de devam edilsin mi?
english.GameTitle=Game folder
english.GameSub=Choose the Drunken Goddess Reflux (PUKEY GODDESS SHOT TRICK) folder. Leave as is if it was found automatically.
english.GameMissing=The game was not found in this folder. Choose "steamapps\common\PUKEY_GODDESS_SHOT_TRICK".
english.DwmapiExists=Another dwmapi.dll already exists in the game folder. Setup will not install UE4SS next to it. Continue anyway?

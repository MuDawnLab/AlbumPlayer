; Album Player installer (Inno Setup 6). Build it with make-setup.ps1, which passes:
;   /DAppVersion=1.0.0  /DSourceDir=<unzipped release files>  /DIconFile=<src\AlbumPlayer.App\app.ico>  /DOutputDir=<folder>
;
; - Installs for the current user only (no administrator prompt) into %LOCALAPPDATA%\Programs\AlbumPlayer,
;   so the app's own one-click update can keep replacing its files.
; - Start menu entry, optional desktop shortcut, uninstall from Settings > Apps.
; - Uninstall removes the program files only. Thumbnails, tags and settings in %LOCALAPPDATA%\AlbumPlayer stay.

#ifndef AppVersion
  #error Pass /DAppVersion=x.y.z
#endif
#ifndef SourceDir
  #error Pass /DSourceDir=<folder>
#endif
#ifndef IconFile
  #error Pass /DIconFile=<path to app.ico>
#endif
#ifndef AppMutexName
  ; Matches SingleInstance.SetupAppMutex for the normal (default data folder) copy.
  #define AppMutexName "Local\AlbumPlayer.Running.v1"
#endif
#ifndef Compress
  #define Compress "lzma2/max"
#endif
#ifndef OutputDir
  #define OutputDir "."
#endif

[Setup]
; Never change AppId: Windows uses it to tell an update from a new program.
; The uninstall key is HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\{A7E4C912-3D58-4B6E-9A21-8F04D2E6B3C7}_is1
AppId={{A7E4C912-3D58-4B6E-9A21-8F04D2E6B3C7}
AppName=Album Player
AppVersion={#AppVersion}
AppVerName=Album Player {#AppVersion}
AppPublisher=MuDawnLab
AppPublisherURL=https://mudawnlab.com
AppSupportURL=https://github.com/MuDawnLab/AlbumPlayer/issues
AppUpdatesURL=https://github.com/MuDawnLab/AlbumPlayer/releases/latest
VersionInfoVersion={#AppVersion}.0
VersionInfoProductName=Album Player
VersionInfoDescription=Album Player Setup
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=
DefaultDirName={autopf}\AlbumPlayer
DisableDirPage=yes
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
AppMutex={#AppMutexName}
SetupMutex=Local\AlbumPlayer.Setup.v1
CloseApplications=yes
RestartApplications=no
ChangesAssociations=yes
SetupIconFile={#IconFile}
UninstallDisplayIcon={app}\AlbumPlayer.exe
UninstallDisplayName=Album Player
OutputDir={#OutputDir}
OutputBaseFilename=AlbumPlayer-Setup
Compression={#Compress}
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=no

[Languages]
; Windows in Korean gets Korean, Japanese gets Japanese; other languages get English.
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ko"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"

[CustomMessages]
en.DesktopIcon=Create a desktop shortcut
ko.DesktopIcon=바탕 화면에 바로 가기 만들기
ja.DesktopIcon=デスクトップにショートカットを作成する
en.LaunchNow=Open Album Player
ko.LaunchNow=앨범 플레이어 켜기
ja.LaunchNow=アルバムプレイヤーを起動する
en.NewerInstalled=A newer Album Player (%1) is already installed, so this older setup (%2) stops here. Your Album Player was not changed.
ko.NewerInstalled=이미 더 새로운 앨범 플레이어(%1)가 설치되어 있어서 이 설치 파일(%2)은 여기서 멈출게요. 쓰던 앨범 플레이어는 그대로예요.
ja.NewerInstalled=より新しいバージョンの Album Player (%1) がすでにインストールされているため、この古いインストーラー (%2) は中止します。現在の環境は変更されません。

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIcon}"; Flags: unchecked

[InstallDelete]
; Leftovers of an interrupted self-update only. Program files are overwritten in place, never deleted first.
Type: filesandordirs; Name: "{app}\.albumplayer-update-backup"
Type: files; Name: "{app}\*.albumplayer-new"
Type: files; Name: "{app}\.albumplayer-update-*.tmp"
Type: files; Name: "{app}\AlbumPlayer.exe~RF*.TMP"

[Files]
; The exact same files as the release ZIP (START-HERE.txt is about unzipping, so it is excluded).
; make-setup.ps1 stops if the ZIP has any other file or folder at its top level.
Source: "{#SourceDir}\AlbumPlayer.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\AlbumPlayerMenu.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\av_libglesv2.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\e_sqlite3.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\libHarfBuzzSharp.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\libjpeg-turbo-LICENSE.md.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\libjpeg-turbo-README.ijg.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\libmpv-2.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\libmpv-LICENSE.LGPL.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\libSkiaSharp.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\turbojpeg.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\tools\*"; DestDir: "{app}\tools"; Flags: ignoreversion recursesubdirs
Source: "{#SourceDir}\ai\*"; DestDir: "{app}\ai"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\Album Player"; Filename: "{app}\AlbumPlayer.exe"
Name: "{autodesktop}\Album Player"; Filename: "{app}\AlbumPlayer.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\AlbumPlayer.exe"; Description: "{cm:LaunchNow}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Whole subfolders go only when, at install time, the folder was new or already Album Player's (OwnFolder).
Type: filesandordirs; Name: "{app}\tools"; Check: OwnFolder
Type: filesandordirs; Name: "{app}\ai"; Check: OwnFolder
Type: filesandordirs; Name: "{app}\.albumplayer-update-backup"
Type: files; Name: "{app}\AlbumPlayer.exe"
Type: files; Name: "{app}\AlbumPlayer.exe~RF*.TMP"
Type: files; Name: "{app}\*.albumplayer-new"
Type: files; Name: "{app}\.albumplayer-update-*.tmp"
Type: files; Name: "{app}\AlbumPlayerMenu.dll"
Type: files; Name: "{app}\av_libglesv2.dll"
Type: files; Name: "{app}\e_sqlite3.dll"
Type: files; Name: "{app}\libHarfBuzzSharp.dll"
Type: files; Name: "{app}\libjpeg-turbo-LICENSE.md.txt"
Type: files; Name: "{app}\libjpeg-turbo-README.ijg.txt"
Type: files; Name: "{app}\libmpv-2.dll"
Type: files; Name: "{app}\libmpv-LICENSE.LGPL.txt"
Type: files; Name: "{app}\libSkiaSharp.dll"
Type: files; Name: "{app}\turbojpeg.dll"
Type: files; Name: "{app}\LICENSE"
Type: files; Name: "{app}\THIRD-PARTY-NOTICES.md"
Type: dirifempty; Name: "{app}"

[Code]
const
  Classes = 'Software\Classes\';

var
  Owned: Boolean;

function OwnFolder(): Boolean;
begin
  Result := Owned;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Folder, Exe, Installed: String;
  Have, Mine: Int64;
begin
  Result := '';
  Folder := AddBackslash(WizardDirValue);
  Exe := Folder + 'AlbumPlayer.exe';
  Owned := (not DirExists(Folder)) or FileExists(Exe) or
           not (DirExists(Folder + 'tools') or DirExists(Folder + 'ai'));
  if GetPackedVersion(Exe, Have) and StrToVersion('{#AppVersion}.0', Mine) and
     (ComparePackedVersion(Have, Mine) > 0) then
  begin
    if not GetVersionNumbersString(Exe, Installed) then Installed := '?';
    Result := FmtMessage(CustomMessage('NewerInstalled'), [Installed, '{#AppVersion}']);
  end;
end;

function PointsHere(const Key: String): Boolean;
var
  Command, Exe: String;
  P: Integer;
begin
  Result := False;
  if not RegQueryStringValue(HKCU, Key, '', Command) then Exit;
  if Copy(Command, 1, 1) <> '"' then Exit;
  Exe := Copy(Command, 2, Length(Command));
  P := Pos('"', Exe);
  if P = 0 then Exit;
  Exe := Copy(Exe, 1, P - 1);
  Result := CompareText(Exe, AddBackslash(ExpandConstant('{app}')) + 'AlbumPlayer.exe') = 0;
end;

procedure RemoveExplorerEntries();
var
  Types: TArrayOfString;
  I: Integer;
  Verb: String;
begin
  if RegGetSubkeyNames(HKCU, Classes + 'SystemFileAssociations', Types) then
    for I := 0 to GetArrayLength(Types) - 1 do
    begin
      Verb := Classes + 'SystemFileAssociations\' + Types[I] + '\shell\AlbumPlayer';
      if PointsHere(Verb + '\command') then
      begin
        RegDeleteKeyIncludingSubkeys(HKCU, Verb);
        RegDeleteKeyIfEmpty(HKCU, Classes + 'SystemFileAssociations\' + Types[I] + '\shell');
        RegDeleteKeyIfEmpty(HKCU, Classes + 'SystemFileAssociations\' + Types[I]);
      end;
    end;
  if PointsHere(Classes + 'Directory\shell\AlbumPlayer\command') then
    RegDeleteKeyIncludingSubkeys(HKCU, Classes + 'Directory\shell\AlbumPlayer');
  if PointsHere(Classes + 'Directory\Background\shell\AlbumPlayer\command') then
    RegDeleteKeyIncludingSubkeys(HKCU, Classes + 'Directory\Background\shell\AlbumPlayer');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Exe: String;
  ResultCode: Integer;
begin
  // Before files are deleted: if file associations point to THIS installed exe, run --unregister-video
  // (which cleans ProgIDs, Capabilities, RegisteredApplications, and Explorer context menu).
  if CurUninstallStep = usUninstall then
  begin
    Exe := AddBackslash(ExpandConstant('{app}')) + 'AlbumPlayer.exe';
    if FileExists(Exe) and
       (PointsHere(Classes + 'PyeongsaengAlbum.Video\shell\open\command') or
        PointsHere(Classes + 'PyeongsaengAlbum.Photo\shell\open\command')) then
    begin
      Exec(Exe, '--unregister-video', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    end;
  end;
  // After files are gone: clean any remaining Explorer menu entries pointing to this installed exe, and the record of
  // whether the menu was turned on or off in Settings (the app puts the menu in at its first start unless it was turned off).
  if CurUninstallStep = usPostUninstall then
  begin
    RemoveExplorerEntries();
    RegDeleteValue(HKCU, 'Software\PyeongsaengAlbum', 'ExplorerMenuChoice');
    RegDeleteKeyIfEmpty(HKCU, 'Software\PyeongsaengAlbum');
  end;
end;

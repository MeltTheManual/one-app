; Build through scripts/Build-Setup.ps1. Only freshly published app files enter Setup.
#ifndef PublishDir
  #error PublishDir is required
#endif
#ifndef OutputDir
  #error OutputDir is required
#endif
#ifndef WebViewBootstrapper
  #error WebViewBootstrapper is required
#endif
#ifndef AppVersion
  #error AppVersion is required
#endif

[Setup]
AppId={{A65CC1B7-3EF9-4D33-BA12-B57B1C52BE64}
AppName=One App
AppVersion={#AppVersion}
AppPublisher=One App
DefaultDirName={localappdata}\Programs\One App
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.19045
OutputDir={#OutputDir}
OutputBaseFilename=OneApp-Setup
SetupIconFile=..\src\OneApp\Assets\OneApp.ico
UninstallDisplayIcon={app}\Assets\OneApp.ico
UninstallDisplayName=One App
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
WizardSizePercent=110
DisableWelcomePage=no
AppMutex=Local\OneApp.Running
SetupMutex=Local\OneApp.Setup
CloseApplications=no
RestartApplications=no
UsePreviousTasks=yes
UsePreviousAppDir=no
VersionInfoDescription=One App Setup
VersionInfoProductName=One App
VersionInfoProductVersion={#AppVersion}
VersionInfoVersion={#AppVersion}

[Tasks]
Name: desktopicon; Description: "Create a &Desktop shortcut"; GroupDescription: "Shortcuts:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#WebViewBootstrapper}"; Flags: dontcopy

[InstallDelete]
; Versions before 0.3.29 installed .NET message translations that One App never shows.
Type: filesandordirs; Name: "{app}\cs"
Type: filesandordirs; Name: "{app}\de"
Type: filesandordirs; Name: "{app}\es"
Type: filesandordirs; Name: "{app}\fr"
Type: filesandordirs; Name: "{app}\it"
Type: filesandordirs; Name: "{app}\ja"
Type: filesandordirs; Name: "{app}\ko"
Type: filesandordirs; Name: "{app}\pl"
Type: filesandordirs; Name: "{app}\pt-BR"
Type: filesandordirs; Name: "{app}\ru"
Type: filesandordirs; Name: "{app}\tr"
Type: filesandordirs; Name: "{app}\zh-Hans"
Type: filesandordirs; Name: "{app}\zh-Hant"

; These names contain the .NET version, so an update would leave the old ones behind.
Type: files; Name: "{app}\mscordaccore_*.dll"
Type: filesandordirs; Name: "{app}\Licenses"

[Icons]
Name: "{userprograms}\One App"; Filename: "{app}\One App.exe"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\OneApp.ico"; Comment: "YouTube, Spotify, X, Reddit, WhatsApp, GitHub, Instagram, HackerTube and LinkedIn in one app"; AppUserModelID: "OneApp.Desktop"
Name: "{userdesktop}\One App"; Filename: "{app}\One App.exe"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\OneApp.ico"; Tasks: desktopicon

[Registry]
; Settings alone opts in. Setup never enables startup; uninstall removes our value.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "OneApp"; Flags: dontcreatekey uninsdeletevalue

[Run]
Filename: "{app}\One App.exe"; Description: "Open One App"; Flags: nowait postinstall skipifsilent

[Messages]
WelcomeLabel2=This will install One App on your computer.%n%nUse YouTube, Spotify, X, Reddit, WhatsApp, GitHub, Instagram, HackerTube and LinkedIn with your own accounts. Your sign-ins stay on this PC.%n%nIf Microsoft WebView2 is missing, Setup will download and install it. An internet connection is required for that step and for using the services.
FinishedLabel=One App is installed.%n%nFind One App in Windows Search or the Start menu. Hold Ctrl+Space while One App is focused to switch services.%n%nClosing the window keeps it in the tray. To exit fully, right-click the tray icon and choose Quit.
ConfirmUninstall=Do you want to uninstall One App?%n%nYour saved website sign-ins and local browser data will remain on this PC. The shared Microsoft WebView2 Runtime will also remain installed.

[Code]
const
  // One App ends itself after 7 seconds at most, also when its web engine is frozen.
  UpdateWaitMilliseconds = 30000;
  ProcessSynchronize = $00100000;
  WebViewClientKey = 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';

function OpenProcess(Access: DWORD; InheritHandle: BOOL; ProcessId: DWORD): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function WaitForSingleObject(Handle: THandle; Milliseconds: DWORD): DWORD;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): BOOL;
  external 'CloseHandle@kernel32.dll stdcall';

// One App starts Setup with its own process ID when the user updates from inside the app.
function UpdatedProcessId: DWORD;
begin
  Result := StrToIntDef(ExpandConstant('{param:WAITPID|0}'), 0);
end;

function InitializeSetup: Boolean;
var
  Process: THandle;
begin
  Result := True;
  if UpdatedProcessId = 0 then
    Exit;
  Process := OpenProcess(ProcessSynchronize, False, UpdatedProcessId);
  if Process = 0 then
    Exit;
  WaitForSingleObject(Process, UpdateWaitMilliseconds);
  CloseHandle(Process);
end;

// An update opens One App again, also when Setup could not install it.
procedure DeinitializeSetup;
var
  App: String;
  ResultCode: Integer;
begin
  App := ExpandConstant('{localappdata}\Programs\One App\One App.exe');
  if (UpdatedProcessId <> 0) and FileExists(App) then
    Exec(App, '', ExtractFileDir(App), SW_SHOWNORMAL, ewNoWait, ResultCode);
end;

function HasRuntimeAt(Root: Integer): Boolean;
var
  Version: String;
begin
  Result := RegQueryStringValue(Root, WebViewClientKey, 'pv', Version) and
    (Version <> '') and (Version <> '0.0.0.0');
end;

function HasWebViewRuntime: Boolean;
begin
  Result := HasRuntimeAt(HKLM32) or HasRuntimeAt(HKCU32) or
    HasRuntimeAt(HKLM64) or HasRuntimeAt(HKCU64);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Result := '';
  if CheckForMutexes('Local\OneApp.Running') then
  begin
    Result := 'Quit One App from its tray menu, then select Install again.';
    Exit;
  end;

  if HasWebViewRuntime then
  begin
    Log('Microsoft WebView2 Runtime is already installed.');
    Exit;
  end;

  // Setup shows its "Preparing to Install" page now; StatusLabel is on a later page.
  WizardForm.PreparingLabel.Caption := 'Installing Microsoft WebView2. This requires an internet connection and can take a few minutes...';
  WizardForm.PreparingLabel.Visible := True;
  WizardForm.PreparingLabel.Update;
  ExtractTemporaryFile('MicrosoftEdgeWebview2Setup.exe');
  if not Exec(ExpandConstant('{tmp}\MicrosoftEdgeWebview2Setup.exe'),
    '/silent /install', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
  begin
    Result := 'Microsoft WebView2 could not start installing. Check your internet connection and try Setup again.';
    Exit;
  end;

  Log(Format('WebView2 installer exit code: %d', [ResultCode]));
  if not HasWebViewRuntime then
    Result := 'Microsoft WebView2 is not installed yet. Check your internet connection and any Windows installation restrictions, then try Setup again.';
end;


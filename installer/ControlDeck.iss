; Control Deck setup. Build with scripts\build-setup.ps1, which publishes the
; programs to .cache\publish and passes the version.
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#define ServiceName "ControlDeck.Agent"

[Setup]
AppId={{6B1E3F0A-5C0B-4E57-9B7C-2F5C0D3A7E11}
AppName=Control Deck
AppVersion={#AppVersion}
AppPublisher=HexaPixora
DefaultDirName={autopf}\Control Deck
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern
SetupIconFile=..\src\ControlDeck.App\app.ico
UninstallDisplayIcon={app}\ControlDeck.App.exe
UninstallDisplayName=Control Deck
OutputDir=..\dist
OutputBaseFilename=ControlDeckSetup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
CloseApplications=no

[Files]
Source: "..\.cache\publish\*"; DestDir: "{app}"; Excludes: "lag-data*"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
; Up to 1.6.1 there was a second window, drawn by WebView2. Updates kept its
; old pages, its browser profile and its libraries.
Type: filesandordirs; Name: "{app}\webview-data"
Type: filesandordirs; Name: "{app}\wwwroot"
Type: files; Name: "{app}\Microsoft.Web.WebView2.*"
Type: filesandordirs; Name: "{app}\runtimes\win-x64"
Type: filesandordirs; Name: "{app}\runtimes\win-x86"
Type: filesandordirs; Name: "{app}\runtimes\win-arm64"

[Icons]
Name: "{autoprograms}\Control Deck"; Filename: "{app}\ControlDeck.App.exe"; WorkingDir: "{app}"

[Registry]
; Tray icon at sign-in.
Root: HKLM; Subkey: "SOFTWARE\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "ControlDeck"; ValueData: """{app}\ControlDeck.App.exe"" --background"; Flags: uninsdeletevalue

[Run]
; Only administrators may change the program files: the agent runs as SYSTEM
; and trusts the tray app by its location in this folder.
Filename: "{sys}\icacls.exe"; Parameters: """{app}"" /inheritance:r /grant:r *S-1-5-32-544:(OI)(CI)F *S-1-5-18:(OI)(CI)F *S-1-5-32-545:(OI)(CI)RX"; Flags: runhidden
Filename: "{sys}\sc.exe"; Parameters: "create {#ServiceName} binPath= ""\""{app}\ControlDeck.Agent.exe\"""" start= auto DisplayName= ""Control Deck Agent"""; Flags: runhidden
Filename: "{sys}\sc.exe"; Parameters: "description {#ServiceName} ""Reads temperatures and fan state and carries out Control Deck actions."""; Flags: runhidden
Filename: "{sys}\sc.exe"; Parameters: "failure {#ServiceName} reset= 86400 actions= restart/5000/restart/5000/none/0"; Flags: runhidden
Filename: "{sys}\sc.exe"; Parameters: "start {#ServiceName}"; Flags: runhidden
Filename: "{app}\ControlDeck.App.exe"; Description: "Open Control Deck"; Flags: postinstall nowait runasoriginaluser skipifsilent
; An update started from the app runs silently: open the app again afterwards, as the user who started it.
Filename: "{app}\ControlDeck.App.exe"; Flags: nowait runasoriginaluser; Check: WizardSilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/f /im ControlDeck.App.exe"; Flags: runhidden; RunOnceId: "KillApp"
Filename: "{sys}\sc.exe"; Parameters: "stop {#ServiceName}"; Flags: runhidden; RunOnceId: "StopAgent"
Filename: "{sys}\sc.exe"; Parameters: "delete {#ServiceName}"; Flags: runhidden; RunOnceId: "DeleteAgent"
Filename: "{sys}\taskkill.exe"; Parameters: "/f /im ControlDeck.Agent.exe"; Flags: runhidden; RunOnceId: "KillAgent"

[UninstallDelete]
Type: filesandordirs; Name: "{app}\lag-data"

[Code]
function HasDesktopRuntime(): Boolean;
var
  FindRec: TFindRec;
begin
  Result := FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), FindRec);
  if Result then
    FindClose(FindRec);
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
  if not HasDesktopRuntime() then
  begin
    MsgBox('Control Deck needs the .NET 10 Desktop Runtime (x64).' + #13#10 +
           'Install it from https://dotnet.microsoft.com/download/dotnet/10.0 and run this setup again.',
           mbError, MB_OK);
    Result := False;
  end;
end;

procedure RunHidden(const FileName, Params: String);
var
  Code: Integer;
begin
  Exec(ExpandConstant(FileName), Params, '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

// Stop a running copy (installed or started from the source folder) so its
// files can be replaced; the service is created again in [Run].
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  RunHidden('{sys}\taskkill.exe', '/f /im ControlDeck.App.exe');
  RunHidden('{sys}\sc.exe', 'stop {#ServiceName}');
  RunHidden('{sys}\sc.exe', 'delete {#ServiceName}');
  RunHidden('{sys}\taskkill.exe', '/f /im ControlDeck.Agent.exe');
  Sleep(1500);
  Result := '';
end;

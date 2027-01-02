; AlyCE Log Analyzer - Inno Setup Script
; Compile with: iscc setup.iss
; Or override version: iscc /DMyAppVersion=1.2.3 setup.iss

#ifndef MyAppVersion
  #define MyAppVersion "1.2.10"
#endif

#define MyAppName      "AlyCE Log Analyzer"
#define MyAppPublisher "Gianpaolo Iannetta (gianpaoloi)"
#define MyAppURL       "https://github.com/gianpaoloi/AlyCE_LogAnalyzer"
#define MyAppExeName   "LogAnalyzer.Maui.exe"
; Legacy technical identity kept deliberately so upgrades replace the existing
; installation and Apps & Features entry instead of installing side by side.
#define MyAppId        "com.teamsystem.alyce.loganalyzer"

; Source directory: output of `dotnet publish -c Release -f net10.0-windows10.0.19041.0 --runtime win-x64 --self-contained`
; This path is relative to the location of this .iss file (LogAnalyzer.Maui/installer/)
#define PublishDir "..\bin\Release\net10.0-windows10.0.19041.0\win-x64\publish"

[Setup]
AppId={{{#MyAppId}}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
; Legacy install/data folder names are kept for upgrade compatibility; they do not identify the publisher.
DefaultDirName={localappdata}\TeamSystem\AlyCE Log Analyzer
DefaultGroupName=TeamSystem\AlyCE Log Analyzer
AllowNoIcons=yes
SetupIconFile=alyce.ico
OutputDir=..\dist
OutputBaseFilename=AlyCE-LogAnalyzer-Setup-{#MyAppVersion}
Compression=lzma
SolidCompression=yes
WizardStyle=modern
; Per-user install — no UAC / admin rights required
PrivilegesRequired=lowest
; Windows-only, x64
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Minimum: Windows 10 1809 (matches MAUI project SupportedOSPlatformVersion)
MinVersion=10.0.17763

; One Setup at a time: a winget upgrade and an in-app update started together must not
; install over each other (same files, same Apps & Features entry). The second stops cleanly.
SetupMutex=com.teamsystem.alyce.loganalyzer.setup
; Tells running programs that the user's PATH changed (the "clipath" task).
ChangesEnvironment=yes
; AppMutex is deliberately NOT set: the app creates no named mutex, and the in-app updater
; launches Setup before closing the app, so an AppMutex check could block or fail the silent
; self-update while the app is still shutting down. Add it only with app-side coordination
; (app holds the mutex, updater releases it before launching Setup).

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
; The command-line tool (ala.exe, next to the app). Per-user PATH, so no admin rights; removed on uninstall.
Name: "clipath"; Description: "Add the ala command-line tool to the PATH of the current user"; GroupDescription: "Command line:"

[Files]
; All self-contained publish output (runtime, native libs, assets)
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}";                            Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}";      Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}";                      Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

; ---------------------------------------------------------------------------
; Explorer "Open with" context-menu entry for .log files
;
; SystemFileAssociations adds a verb to the right-click menu of any .log file
; without touching the extension's default handler — double-click still opens
; whatever the user already had associated. HKA resolves to HKCU here (the
; install is per-user, PrivilegesRequired=lowest), so no admin rights needed
; and the entry is removed with the app (uninsdeletekey).
; ---------------------------------------------------------------------------
[Registry]
; ala on the user's PATH (task "clipath"). Appended only when not there yet, so reinstalls and updates do not stack entries.
Root: HKA; Subkey: "Environment"; ValueType: expandsz; ValueName: "Path"; ValueData: "{olddata};{app}"; \
  Tasks: clipath; Check: CliNotOnPath
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.log\shell\AlyCELogAnalyzer"; \
  ValueType: string; ValueName: ""; ValueData: "Open with {#MyAppName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.log\shell\AlyCELogAnalyzer"; \
  ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#MyAppExeName}"""
Root: HKA; Subkey: "Software\Classes\SystemFileAssociations\.log\shell\AlyCELogAnalyzer\command"; \
  ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""

[Run]
Filename: "{app}\{#MyAppExeName}"; \
  Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; \
  Flags: nowait postinstall skipifsilent

; Restart the app after it updated itself.
;
; The entry above is "postinstall skipifsilent", so a silent install offers nothing and starts
; nothing - correct for winget, but it would mean the app downloads an update, closes to let Setup
; replace it, and never comes back. This entry runs during the install phase (no "postinstall"), so
; it fires in silent mode too, and only when the app asked for the install by passing /UPDATED=1.
Filename: "{app}\{#MyAppExeName}"; Flags: nowait; Check: RelaunchAfterSelfUpdate

; ---------------------------------------------------------------------------
; Microsoft Edge WebView2 Runtime
;
; The app's UI is Blazor in a WebView2, and that runtime is a separate OS
; component: bundled with Windows 11, but frequently absent on Windows 10. If
; it is missing the app cannot start, so Setup fetches the Evergreen
; bootstrapper and runs it silently. PrepareToInstall is used (rather than a
; [Run] entry) because it also executes during /SILENT and /VERYSILENT
; installs, which is how winget installs the package.
;
; A failure here is reported but does not abort the install - the app then
; explains the same thing on first launch.
; ---------------------------------------------------------------------------
[Code]
const
  WebView2ClientKey = 'Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  WebView2BootstrapperUrl = 'https://go.microsoft.com/fwlink/p/?LinkId=2124703';
  WebView2BootstrapperFile = 'MicrosoftEdgeWebview2Setup.exe';

{ True when Setup was started by the app's own updater (WindowsUpdateInstaller passes /UPDATED=1),
  which is the only case where Setup should start the app by itself. The default keeps a hand-run
  silent install - winget's, for instance - behaving exactly as it did before. }
function RelaunchAfterSelfUpdate: Boolean;
begin
  Result := ExpandConstant('{param:UPDATED|0}') = '1';
end;

{ ---------------------------------------------------------------------------
  Install channel marker

  Winget runs this very package - same files, folder and Apps & Features entry
  as a hand-run setup or the in-app update - so from inside the app the three
  were indistinguishable, which made feedback reports ambiguous. The winget
  manifest now passes /WINGET=1 (InstallerSwitches Custom), and Setup records
  the channel in install-channel.txt beside the executable, where the feedback
  page reads it.

  Rules: /WINGET=1 records "winget"; a plain setup run records "installer"
  (a manual reinstall over a winget install therefore becomes "installer":
  the last channel that installed is the honest answer); the in-app update
  (/UPDATED=1) preserves an existing marker and writes none when there is
  none yet, so a pre-marker install stays "channel unknown" until winget or
  a manual setup next installs it.
  --------------------------------------------------------------------------- }
procedure WriteInstallChannel;
var
  MarkerPath: String;
begin
  MarkerPath := ExpandConstant('{app}\install-channel.txt');
  if ExpandConstant('{param:WINGET|0}') = '1' then
    SaveStringToFile(MarkerPath, 'winget' + #13#10, False)
  else if RelaunchAfterSelfUpdate then
    { Self-update: keep whatever channel installed the app; write nothing. }
  else
    SaveStringToFile(MarkerPath, 'installer' + #13#10, False);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    WriteInstallChannel;
end;

{ ---------------------------------------------------------------------------
  ala on the user's PATH

  The [Registry] entry above appends the install folder to HKCU\Environment\Path. These
  helpers keep it idempotent (an update or reinstall does not add it twice) and
  take it out again on uninstall, leaving the rest of the PATH untouched.
  --------------------------------------------------------------------------- }
function CliDir: String;
begin
  Result := ExpandConstant('{app}');
end;

function CliNotOnPath: Boolean;
var
  Paths: String;
begin
  if not RegQueryStringValue(HKCU, 'Environment', 'Path', Paths) then
    Result := True
  else
    Result := Pos(';' + Uppercase(CliDir) + ';', ';' + Uppercase(Paths) + ';') = 0;
end;

procedure RemoveCliFromPath;
var
  Paths: String;
  Dir: String;
  P: Integer;
begin
  if not RegQueryStringValue(HKCU, 'Environment', 'Path', Paths) then
    Exit;
  Dir := CliDir;
  Paths := ';' + Paths + ';';
  P := Pos(';' + Uppercase(Dir) + ';', Uppercase(Paths));
  while P > 0 do
  begin
    Delete(Paths, P, Length(Dir) + 1);
    P := Pos(';' + Uppercase(Dir) + ';', Uppercase(Paths));
  end;
  { Strip exactly the two sentinels added above, so the user's own separators are left as they were. }
  Delete(Paths, 1, 1);
  Delete(Paths, Length(Paths), 1);
  RegWriteExpandStringValue(HKCU, 'Environment', 'Path', Paths);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
    RemoveCliFromPath;
end;

{ True when the key holds a real version; an empty or all-zero "pv" is left behind by an uninstall. }
function HasWebView2Version(RootKey: Integer; const SubKeyName: String): Boolean;
var
  Version: String;
begin
  Result := RegQueryStringValue(RootKey, SubKeyName, 'pv', Version) and
            (Version <> '') and (Version <> '0.0.0.0');
end;

function WebView2Installed: Boolean;
begin
  Result := HasWebView2Version(HKLM, 'SOFTWARE\WOW6432Node\' + WebView2ClientKey) or
            HasWebView2Version(HKLM, 'SOFTWARE\' + WebView2ClientKey) or
            HasWebView2Version(HKCU, 'SOFTWARE\' + WebView2ClientKey);
end;

function OnDownloadProgress(const Url, FileName: String; const Progress, ProgressMax: Int64): Boolean;
begin
  if ProgressMax <> 0 then
    Log(Format('WebView2 bootstrapper: %d of %d bytes downloaded.', [Progress, ProgressMax]))
  else
    Log(Format('WebView2 bootstrapper: %d bytes downloaded.', [Progress]));
  Result := True;
end;

{ The bootstrapper is an evergreen download, so a pinned hash would break whenever Microsoft
  republishes it. Instead verify its Authenticode signature before executing it: status must be
  Valid and the signer must be Microsoft Corporation. Fail closed - on any doubt the file is not
  run and the install continues without the runtime, as with a failed download. }
function VerifyWebView2Bootstrapper(const FilePath: String): Boolean;
var
  ResultCode: Integer;
  Command: String;
begin
  Command :=
    '-NoProfile -NonInteractive -Command ' +
    '"$s = Get-AuthenticodeSignature -LiteralPath ''' + FilePath + '''; ' +
    'if ($s.Status -eq ''Valid'' -and $s.SignerCertificate -and ' +
    '$s.SignerCertificate.Subject -match ''Microsoft Corporation'') { exit 0 } else { exit 1 }"';
  Result := Exec('powershell.exe', Command, '', SW_HIDE, ewWaitUntilTerminated, ResultCode)
            and (ResultCode = 0);
  if Result then
    Log('WebView2 bootstrapper Authenticode signature verified (Microsoft Corporation).')
  else
    Log('WebView2 bootstrapper Authenticode verification FAILED; the file will not be executed.');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Result := '';
  if WebView2Installed then
    Exit;

  try
    DownloadTemporaryFile(WebView2BootstrapperUrl, WebView2BootstrapperFile, '', @OnDownloadProgress);
  except
    SuppressibleMsgBox(
      'Setup could not download the Microsoft Edge WebView2 Runtime:' + #13#10#13#10 +
      GetExceptionMessage + #13#10#13#10 +
      'Installation will continue, but AlyCE Log Analyzer will not start until the runtime ' +
      'is installed from https://developer.microsoft.com/microsoft-edge/webview2/',
      mbError, MB_OK, IDOK);
    Exit;
  end;

  if not VerifyWebView2Bootstrapper(ExpandConstant('{tmp}\' + WebView2BootstrapperFile)) then
  begin
    SuppressibleMsgBox(
      'The downloaded Microsoft Edge WebView2 Runtime installer could not be verified as ' +
      'signed by Microsoft, so Setup will not run it.' + #13#10#13#10 +
      'Installation will continue. If the app does not start, install the runtime from ' +
      'https://developer.microsoft.com/microsoft-edge/webview2/',
      mbError, MB_OK, IDOK);
    Exit;
  end;

  { The bootstrapper installs per-user when not elevated, which suits this per-user setup. }
  if not Exec(ExpandConstant('{tmp}\' + WebView2BootstrapperFile), '/silent /install', '',
              SW_HIDE, ewWaitUntilTerminated, ResultCode) or (ResultCode <> 0) then
    SuppressibleMsgBox(
      'The Microsoft Edge WebView2 Runtime could not be installed automatically (code ' +
      IntToStr(ResultCode) + ').' + #13#10#13#10 +
      'Installation will continue. If the app does not start, install the runtime from ' +
      'https://developer.microsoft.com/microsoft-edge/webview2/',
      mbError, MB_OK, IDOK);
end;

; Inno Setup 6 script for Virtual COM Manager.
; Build with installer\build-installer.ps1, which publishes the app and passes:
;   /DAppVersion=x.y.z  /DPublishDir=<self-contained publish folder>

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish"
#endif

#define AppName "Virtual COM Manager"
#define AppExe "VComDriver.exe"
#define Com0comUrl "https://sourceforge.net/projects/com0com/files/com0com/2.2.2.0/"

[Setup]
AppId={{6C1B4F7E-2D0A-4E59-9B53-8F3C1E7A5D21}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppName}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
WizardStyle=modern
SetupIconFile=..\src\VComDriver.App\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
InfoBeforeFile=before-install.txt
OutputDir=..\run
OutputBaseFilename=VirtualComManager-Setup-{#AppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Setup
CloseApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked
Name: "startup"; Description: "Start with &Windows (runs in the notification area so routes are always active)"; GroupDescription: "Startup:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\Uninstall {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
Root: HKLM; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "VirtualComManager"; \
  ValueData: """{app}\{#AppExe}"" --minimized"; Tasks: startup; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#AppExe}"; Description: "Launch {#AppName}"; Flags: postinstall nowait skipifsilent runasoriginaluser
Filename: "{#Com0comUrl}"; Description: "Open the com0com driver download page (needed to create virtual ports)"; \
  Flags: postinstall shellexec skipifsilent runasoriginaluser; Check: not Com0comInstalled

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#AppExe}"; Flags: runhidden; RunOnceId: "StopApp"

[Code]
const
  AppMutex = 'VComDriver.AppMutex';

function Com0comInstalled: Boolean;
begin
  Result := RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\com0com');
end;

procedure StopRunningApp;
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExe}', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(500);
end;

{ The app hides in the notification area, so ask before closing it rather than telling the user to find it. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if CheckForMutexes(AppMutex) then
  begin
    if WizardSilent or
       (MsgBox('{#AppName} is running. Setup will close it; its routes stop until it starts again.' + #13#10#13#10 +
               'Continue?', mbConfirmation, MB_YESNO) = IDYES) then
      StopRunningApp
    else
      Result := 'Close {#AppName} and run Setup again.';
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{commonappdata}\VComDriver');
    if DirExists(DataDir) and not UninstallSilent then
      if MsgBox('Also remove your saved routes, settings and traffic logs?' + #13#10#13#10 + DataDir + #13#10#13#10 +
                'Virtual ports already created stay installed in the com0com driver. To remove them, delete the routes in the app before uninstalling.',
                mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(DataDir, True, True, True);
  end;
end;

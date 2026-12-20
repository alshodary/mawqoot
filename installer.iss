; Makes Mawqoot-Setup.exe from the folder "publish". See "Make a release" in README.md.
[Setup]
AppId={{7C1D2A54-3E0B-4B57-9E0B-5B0C6B1F4E21}
AppName=Mawqoot
AppVersion=1.0.0
AppPublisher=The Ithqan Foundry
AppPublisherURL=https://github.com/alshodary/mawqoot
AppSupportURL=mailto:contact@ithqanonline.com
DefaultDirName={autopf}\Mawqoot
; Only for this user, so Windows does not ask for an administrator.
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
DisableDirPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
; Done below, because Windows cannot close a window inside the taskbar.
CloseApplications=no
SetupIconFile=Assets\AppIcon.ico
UninstallDisplayIcon={app}\mawqoot.exe
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
OutputDir=release
OutputBaseFilename=Mawqoot-Setup

[Files]
Source: "publish\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\Mawqoot"; Filename: "{app}\mawqoot.exe"

[Tasks]
Name: startup; Description: "Start Mawqoot with Windows"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Mawqoot"; ValueData: """{app}\mawqoot.exe"""; Tasks: startup
; Also when it was turned on later, in the settings of Mawqoot.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "Mawqoot"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\mawqoot.exe"; Description: "Start Mawqoot"; Flags: nowait postinstall

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM mawqoot.exe"; Flags: runhidden; RunOnceId: "Close"

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\mawqoot"

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  { Settings are saved as soon as they change, so nothing is lost. }
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM mawqoot.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Result := '';
end;

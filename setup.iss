[Setup]
AppId=SshTunnel
AppName=SSH Tunnel
AppVersion=1.0
AppPublisher=AliShahmoradi
DefaultDirName={autopf}\SshTunnel
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=dist
OutputBaseFilename=SshTunnel-Setup
SetupIconFile=src\app.ico
UninstallDisplayIcon={app}\SshTunnel.exe
Compression=lzma2
SolidCompression=yes

[Files]
Source: "dist\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
Source: "register-task.ps1"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\SSH Tunnel"; Filename: "{app}\SshTunnel.exe"

[Run]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\register-task.ps1"" -User ""{%USERDOMAIN}\{username}"""; Flags: runhidden waituntilterminated
Filename: "{app}\SshTunnel.exe"; Description: "Run SSH Tunnel"; Flags: nowait postinstall skipifsilent runascurrentuser shellexec

[UninstallRun]
Filename: "taskkill.exe"; Parameters: "/f /im SshTunnel.exe"; Flags: runhidden; RunOnceId: "Kill"
Filename: "schtasks.exe"; Parameters: "/delete /tn SshTunnel /f"; Flags: runhidden; RunOnceId: "Task"

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Exec('taskkill.exe', '/f /im SshTunnel.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(1500);
  Result := '';
end;

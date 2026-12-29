; SPDX-License-Identifier: GPL-2.0-only
[Setup]
AppId={{6B0B3C1E-7C5F-4E0B-9C0E-0A3F6C3B7E51}
AppName=OpenGoBack
AppVersion={#AppVersion}
AppPublisher=OpenGoBack
AppPublisherURL=https://github.com/agustinm411/OpenGoBack
DefaultDirName={autopf}\OpenGoBack
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
LicenseFile=..\..\LICENSE
SetupIconFile=..\opengoback.ico
UninstallDisplayIcon={app}\OpenGoBackUI.exe
OutputDir=..\..\dist
OutputBaseFilename=OpenGoBack-{#AppVersion}-setup
Compression=lzma2
SolidCompression=yes
CloseApplications=yes

[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "pt"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Files]
Source: "..\..\dist\windows\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\OpenGoBack"; Filename: "{app}\OpenGoBackUI.exe"

[Run]
Filename: "{sys}\sc.exe"; Parameters: "create OpenGoBack binPath= ""\""{app}\opengoback.exe\"" daemon --service"" start= delayed-auto DisplayName= ""OpenGoBack"""; Flags: runhidden
Filename: "{sys}\sc.exe"; Parameters: "failure OpenGoBack reset= 86400 actions= restart/60000/restart/60000//"; Flags: runhidden
Filename: "{sys}\sc.exe"; Parameters: "start OpenGoBack"; Flags: runhidden
Filename: "{app}\OpenGoBackUI.exe"; Description: "{cm:LaunchProgram,OpenGoBack}"; Flags: postinstall nowait skipifsilent shellexec

[UninstallRun]
Filename: "{sys}\sc.exe"; Parameters: "stop OpenGoBack"; Flags: runhidden; RunOnceId: "stop"
Filename: "{sys}\sc.exe"; Parameters: "delete OpenGoBack"; Flags: runhidden; RunOnceId: "delete"
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\recovery\install-recovery.ps1"" -Remove"; Flags: runhidden; RunOnceId: "recovery"

[Code]
// Al actualizar, el servicio debe soltar los archivos antes de copiarlos.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var R: Integer;
begin
  Exec(ExpandConstant('{sys}\sc.exe'), 'stop OpenGoBack', '', SW_HIDE, ewWaitUntilTerminated, R);
  if R = 0 then Sleep(4000);
  Result := '';
end;

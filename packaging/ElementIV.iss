; The installer, made with Inno Setup 6. CI builds it after publishing the app:
;   iscc /DAppVersion=0.4.2 /DPublishDir=<the published folder> /O<output folder> packaging\ElementIV.iss
; and packaging\Test-Installer.ps1 then installs it, looks at what Windows got, and uninstalls it.

#ifndef AppVersion
  #error Pass the app's version: /DAppVersion=x.y.z
#endif
#ifndef PublishDir
  #error Pass the folder dotnet publish made: /DPublishDir=...
#endif

[Setup]
; Windows knows the installed app by this id, and a newer installer replaces the installed copy
; through it. It never changes.
AppId={{10EF95B5-5115-4748-B3A4-00BAE20D666E}
AppName=Element IV
AppVersion={#AppVersion}
AppVerName=Element IV {#AppVersion}
UninstallDisplayName=Element IV
UninstallDisplayIcon={app}\ElementIV.exe
; No publisher and no web address: the Apps list shows the name and the version only.
VersionInfoVersion={#AppVersion}
VersionInfoProductName=Element IV
VersionInfoDescription=Element IV setup

; For the user who runs it, without administrator rights: {autopf} is then
; %LocalAppData%\Programs, and the app goes to the same place every time.
PrivilegesRequired=lowest
DefaultDirName={autopf}\Element IV
DisableDirPage=yes
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0

; The app holds this lock while it runs (SingleInstance.cs, where it is Local\ElementIV.App).
; While it is held, installing and uninstalling ask for the app to be quit first.
AppMutex=ElementIV.App

SetupIconFile=..\src\ElementIV.App\Assets\app.ico
WizardStyle=modern
OutputBaseFilename=ElementIV-{#AppVersion}-setup
Compression=lzma2/max
SolidCompression=yes

[Tasks]
Name: desktopicon; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\Element IV"; Filename: "{app}\ElementIV.exe"
Name: "{autodesktop}\Element IV"; Filename: "{app}\ElementIV.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\ElementIV.exe"; Description: "{cm:LaunchProgram,Element IV}"; Flags: nowait postinstall skipifsilent

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunName = 'ElementIV';

{ "Start with Windows" is the app's own setting: an entry under Run with the quoted path of its exe
  (Startup.cs). Uninstalling removes it when it points at this copy, and leaves one that points at
  another copy, such as one from the zip. The settings in %LocalAppData%\ElementIV stay: the
  installer never put them there. }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
begin
  if CurUninstallStep = usUninstall then
    if RegQueryStringValue(HKCU, RunKey, RunName, Command) then
      if CompareText(Command, '"' + ExpandConstant('{app}\ElementIV.exe') + '"') = 0 then
        RegDeleteValue(HKCU, RunKey, RunName);
end;

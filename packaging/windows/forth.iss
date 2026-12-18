; Windows installer for Forth for .NET (Inno Setup).
; Built by .github/workflows/release.yml:
;   iscc /DAppVersion=1.0.0 /DSourceDir=<publish folder> /DOutputDir=<folder> packaging\windows\forth.iss

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\artifacts\win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\artifacts"
#endif

[Setup]
AppId={{6F1C2E4B-8A7D-4C1E-9E52-FD0A6B3C2D71}
AppName=Forth for .NET
AppVersion={#AppVersion}
AppPublisher=Forth for .NET contributors
AppPublisherURL=https://github.com/mrichgml/forth-dotnet
DefaultDirName={autopf}\Forth for .NET
DefaultGroupName=Forth for .NET
DisableProgramGroupPage=yes
LicenseFile=..\..\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename=forth-dotnet-{#AppVersion}-windows-x64-setup
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequiredOverridesAllowed=dialog
ChangesEnvironment=yes
UninstallDisplayIcon={app}\forth-ide.exe
WizardStyle=modern

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut for the IDE"; Flags: unchecked
Name: "addtopath"; Description: "Add the forth command to PATH (for use in a terminal)"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
Source: "..\..\examples\*"; DestDir: "{app}\examples"; Flags: recursesubdirs ignoreversion
Source: "..\..\docs\*"; DestDir: "{app}\docs"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{group}\Forth for .NET IDE"; Filename: "{app}\forth-ide.exe"
Name: "{group}\Forth REPL"; Filename: "{app}\forth.exe"
Name: "{group}\Tutorial"; Filename: "https://github.com/mrichgml/forth-dotnet/blob/main/docs/tutorial/README.md"
Name: "{autodesktop}\Forth for .NET IDE"; Filename: "{app}\forth-ide.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\forth-ide.exe"; Description: "Start the Forth IDE"; Flags: nowait postinstall skipifsilent

[Registry]
; Adds the install folder to the user's or machine's PATH, depending on the install mode.
Root: HKA; Subkey: "{code:EnvKey}"; ValueType: expandsz; ValueName: "Path"; ValueData: "{olddata};{app}"; Tasks: addtopath; Check: NeedsAddPath(ExpandConstant('{app}'))

[Code]
function EnvKey(Param: String): String;
begin
  if IsAdminInstallMode then
    Result := 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment'
  else
    Result := 'Environment';
end;

function NeedsAddPath(Dir: String): Boolean;
var
  Paths: String;
  RootKey: Integer;
begin
  if IsAdminInstallMode then RootKey := HKEY_LOCAL_MACHINE else RootKey := HKEY_CURRENT_USER;
  if not RegQueryStringValue(RootKey, EnvKey(''), 'Path', Paths) then
  begin
    Result := True;
    exit;
  end;
  Result := Pos(';' + Uppercase(Dir) + ';', ';' + Uppercase(Paths) + ';') = 0;
end;

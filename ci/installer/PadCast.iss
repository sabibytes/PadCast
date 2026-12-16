; PadCast installer (Inno Setup 6). Built by .github/workflows/build.yml:
;   iscc /DAppVersion=1.0.0 /DSourceDir=<folder with PadCast.exe and uxplay\> /DOutputDir=<out> ci\installer\PadCast.iss
;
; Installs for the current user only (no administrator rights), into %LocalAppData%\Programs\PadCast.
; That folder is the user's own, so PadCast's in-app updater can replace the files later.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\out\PadCast"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\out"
#endif
; "1.2.3-dev.4" -> "1.2.3" for the numeric file version.
#define NumericVersion Copy(AppVersion, 1, Pos("-", AppVersion + "-") - 1)

[Setup]
; Never change the AppId: Windows and winget find the installed copy by it.
AppId={{6F3B2A1E-8C4D-4E5F-9A7B-2D1C0E9F8A61}
AppName=PadCast
AppVersion={#AppVersion}
AppVerName=PadCast {#AppVersion}
AppPublisher=sabibytes
AppPublisherURL=https://github.com/sabibytes/PadCast
AppSupportURL=https://github.com/sabibytes/PadCast/issues
AppUpdatesURL=https://github.com/sabibytes/PadCast/releases
VersionInfoVersion={#NumericVersion}
VersionInfoProductName=PadCast
VersionInfoDescription=PadCast setup
AppCopyright=MIT License

PrivilegesRequired=lowest
DefaultDirName={autopf}\PadCast
; The folder holds only PadCast, so uninstalling may delete all of it (see [UninstallDelete]).
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0

OutputDir={#OutputDir}
OutputBaseFilename=PadCast-{#AppVersion}-setup-x64
SetupIconFile=..\..\src\PadCast\Assets\PadCast.ico
UninstallDisplayIcon={app}\PadCast.exe
UninstallDisplayName=PadCast
WizardStyle=modern
WizardSizePercent=100
WizardImageFile=large-164.bmp,large-328.bmp
WizardSmallImageFile=small-58.bmp,small-87.bmp,small-116.bmp
Compression=lzma2/ultra64
SolidCompression=yes
; Close a running PadCast (and its receiver) before replacing files.
CloseApplications=force
RestartApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\PadCast"; Filename: "{app}\PadCast.exe"; Comment: "Mirror your iPad or iPhone to this PC"
Name: "{autodesktop}\PadCast"; Filename: "{app}\PadCast.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\PadCast.exe"; Description: "Open PadCast"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Remove "Start with Windows" if it was turned on.
Filename: "{sys}\reg.exe"; Parameters: "delete HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v PadCast /f"; \
  Flags: runhidden; RunOnceId: "RemoveAutostart"

[UninstallDelete]
; Updates add and replace files the installer doesn't know about. The folder is PadCast's own.
Type: filesandordirs; Name: "{app}"

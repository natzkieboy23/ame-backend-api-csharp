; ============================================================
;  AME Inventory Management — Inno Setup Installer Script
;  Requires: Inno Setup 6+ — https://jrsoftware.org/isdl.php
;
;  HOW TO BUILD:
;    1. Run publish.ps1 first  (creates the publish\ folder)
;    2. Open this file in Inno Setup IDE
;    3. Click Build > Compile  (or press F9)
;    Output: installer-output\AME-Inventory-Setup-<version>.exe
; ============================================================

#define AppName         "AME Inventory Management"
; The version comes from Directory.Build.props, through the published app. Raise it there.
#define AppVersion GetStringFileInfo(SourcePath + "\publish\AmeSync\AmeSync.exe", "ProductVersion")
#if AppVersion == ""
  #error Run publish.ps1 first
#endif
#define AppPublisher    "AME"
#define AppURL          "http://localhost:5141"
#define AppExe          "InventoryApi.exe"
#define ServiceName     "AME-InventoryAPI"
#define ServiceDisplay  "AME Inventory API"

; ── Setup metadata ──────────────────────────────────────────
[Setup]
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}
DefaultDirName={autopf}\AME Inventory
DefaultGroupName=AME Inventory
OutputDir=installer-output
OutputBaseFilename=AME-Inventory-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
; Require admin — needed to install Windows Service and write to Program Files
PrivilegesRequired=admin
; Show a "restart required" page if needed
RestartIfNeededByRun=no
; Installer icon (optional — comment out if you don't have one)
SetupIconFile=assets\icon.ico
WizardStyle=modern
; The sync app stays in the tray when its window is closed: asks the user to exit it first
AppMutex=Global\AmeSync.SingleInstance

; ── Files ──────────────────────────────────────────────────
[Files]
; Main executable — built by publish.ps1
Source: "publish\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion

; Desktop sync app - built by publish.ps1. It imports the API's appsettings.json on first run.
Source: "publish\AmeSync\*"; DestDir: "{app}\AmeSync"; Flags: ignoreversion recursesubdirs

; Config file — only install if not already present (preserves user settings on upgrade)
Source: "publish\appsettings.json"; DestDir: "{app}"; Flags: onlyifdoesntexist

; Settings, bill journal and logs of the sync app; every Windows user of this PC must be able to write them
[Dirs]
Name: "{commonappdata}\AME Inventory"; Permissions: users-modify

; The console does not know the bill journal, so it must not be used next to the new app
[InstallDelete]
Type: files; Name: "{commondesktop}\AME Sync Console.lnk"
Type: files; Name: "{group}\AME Sync Console.lnk"

; ── Start Menu / Desktop shortcuts ─────────────────────────
[Icons]
Name: "{commondesktop}\AME Inventory Sync";  Filename: "{app}\AmeSync\AmeSync.exe"; WorkingDir: "{app}\AmeSync"; Comment: "Sync with QuickBooks"

; Start Menu shortcuts
Name: "{group}\AME Inventory Sync";          Filename: "{app}\AmeSync\AmeSync.exe"; WorkingDir: "{app}\AmeSync"; Comment: "Sync with QuickBooks"
Name: "{group}\AME Inventory API (Swagger)"; Filename: "{#AppURL}";       Comment: "Open API in browser"
Name: "{group}\Uninstall AME Inventory";     Filename: "{uninstallexe}"

; ── Pascal code: install / uninstall Windows Service ───────
[Code]

{ ── Helper: run sc.exe silently ─────────────────────────── }
procedure RunSc(Params: string);
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\sc.exe'), Params, '', SW_HIDE,
       ewWaitUntilTerminated, ResultCode);
end;

{ ── Before files are copied: stop the service, whose exe is in use. net stop waits until it has stopped. ─ }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\net.exe'), 'stop "{#ServiceName}"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Result := '';
end;

{ ── After files are copied: register and start the service ─ }
procedure CurStepChanged(CurStep: TSetupStep);
var
  BinPath: string;
begin
  if CurStep = ssPostInstall then
  begin
    BinPath := '"' + ExpandConstant('{app}') + '\{#AppExe}"';

    { Remove any existing service first (safe on clean install too) }
    RunSc('stop "' + '{#ServiceName}' + '"');
    RunSc('delete "' + '{#ServiceName}' + '"');

    { Register as auto-start service }
    RunSc('create "' + '{#ServiceName}' + '"'
        + ' binPath= ' + BinPath
        + ' start= auto'
        + ' DisplayName= "' + '{#ServiceDisplay}' + '"');

    { Set description visible in Services panel }
    RunSc('description "' + '{#ServiceName}' + '" "AME Inventory REST API (Swagger on http://localhost:5141)"');

    { Start immediately }
    RunSc('start "' + '{#ServiceName}' + '"');
  end;
end;

{ ── On uninstall: stop and remove the service ──────────── }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    RunSc('stop "' + '{#ServiceName}' + '"');
    RunSc('delete "' + '{#ServiceName}' + '"');
  end;
end;

[Messages]
FinishedLabel=Setup has finished installing {#AppName}.%n%n  API is running at:  http://localhost:5141%n  Swagger UI opens at the same address.%n%n  To sync with QuickBooks, use the [AME Inventory Sync] shortcut on your desktop.

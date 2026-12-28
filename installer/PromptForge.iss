; PromptForge Studio — Modern Inno Setup Script (Unpackaged Self-Contained win-x64)
; PrivilegesRequired=lowest (per-user install -> 100% silent Auto-Update without UAC)

#ifndef MyAppVersion
  #define MyAppVersion "1.0.1"
#endif

#ifndef SourceDir
  #define SourceDir "..\artifacts\publish\win-x64"
#endif

#ifndef OutputDir
  #define OutputDir "..\artifacts\release"
#endif

#define MyAppName "PromptForge Studio"
#define MyAppPublisher "PromptForge Studio"
#define MyAppURL "https://github.com/Nguyen-Trung-Tien/PromptForge-Studio"
#define MyAppExeName "PromptForge.App.exe"

[Setup]
; Immutable AppId GUID — ensures upgrades always replace cleanly with 1 Apps & Features entry
AppId={{7B6F1A4D-4E2C-4C9A-9D1E-8A5F2C3B10E7}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} v{#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={localappdata}\Programs\PromptForgeStudio
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=commandline
OutputDir={#OutputDir}
OutputBaseFilename=PromptForgeStudio-Setup-v{#MyAppVersion}
SetupIconFile=..\assets\branding\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
WizardStyle=modern dynamic
WizardResizable=yes
DisableWelcomePage=no
WizardImageFile=assets\wizard-banner-100.bmp,assets\wizard-banner-150.bmp,assets\wizard-banner-200.bmp
WizardSmallImageFile=assets\wizard-small-100.bmp,assets\wizard-small-150.bmp,assets\wizard-small-200.bmp
Compression=lzma2/ultra64
SolidCompression=yes
CloseApplications=force
CloseApplicationsFilter=*.exe,*.dll
RestartApplications=no
MinVersion=10.0.19041

[Languages]
Name: "vietnamese"; MessagesFile: "compiler:Default.isl,languages\Vietnamese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
english.LaunchAfterInstall=Launch PromptForge Studio
english.CreateDesktopIcon=Create a desktop shortcut
english.KeepUserDataPrompt=Do you want to DELETE all personal user data (SQLite database, API Vault, Config) in %1?%n%nChoose NO (recommended) to keep your data for future installations.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\app.ico"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\app.ico"; Tasks: desktopicon

[Run]
; Interactive install: optional launch checkbox
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchAfterInstall}"; Flags: nowait postinstall skipifsilent
; Silent Auto-Update install (/AUTOUPDATE): auto-relaunch with post-update cleanup flag
Filename: "{app}\{#MyAppExeName}"; Parameters: "--post-update-cleanup"; Check: IsAutoUpdate; Flags: nowait skipifnotsilent

[Code]
function IsAutoUpdate(): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
  begin
    if CompareText(ParamStr(I), '/AUTOUPDATE') = 0 then
    begin
      Result := True;
      Exit;
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  UserDataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    UserDataDir := ExpandConstant('{localappdata}\PromptForgeStudio');
    if DirExists(UserDataDir) then
    begin
      // Default to NO (Keep user data) to protect SQLite DB & DPAPI Vault
      if MsgBox(FmtMessage(CustomMessage('KeepUserDataPrompt'), [UserDataDir]),
                mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      begin
        DelTree(UserDataDir, True, True, True);
      end;
    end;
  end;
end;

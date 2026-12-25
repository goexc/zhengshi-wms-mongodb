#ifndef MyAppVersion
  #define MyAppVersion "3.6.2"
#endif
#ifndef MyAppArch
  #define MyAppArch "amd64"
#endif

#define MyAppName "正时 WMS"
#define MyAppPublisher "Zhengshi"
#define MyAppExeName "ZhengshiWMS.exe"

[Setup]
AppId={{D67042A1-E59C-4EE2-95C4-42A5074B1D67}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
VersionInfoVersion={#MyAppVersion}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\ZhengshiWMS
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=ZhengshiWMS-Setup-{#MyAppArch}-{#MyAppVersion}
SetupIconFile=windowsapp.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UsePreviousAppDir=yes
CloseApplications=yes
RestartApplications=no
Uninstallable=yes
SetupLogging=yes
#if MyAppArch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif

[InstallDelete]
; 清理旧版 lxn/walk 可执行文件残留
Type: files; Name: "{app}\ZhengshiWMS-amd64.exe"
Type: files; Name: "{app}\ZhengshiWMS-arm64.exe"

[Files]
Source: "..\dist\publish-{#MyAppArch}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加选项："; Flags: unchecked

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "启动 {#MyAppName}"; Flags: nowait postinstall skipifsilent

; OTP Lite 安装程序脚本 (Inno Setup 6)
; 版本 0.1.2-11（与飞牛端版本号格式统一为 x.y.z-N）

#define MyAppName "OTP Lite"
#define MyAppVersion "0.1.2-11"
#define MyAppPublisher "OTP Lite"
#define MyAppURL "https://github.com/Hxv1999/OTP-Lite"
#define MyAppExeName "OTP Lite.exe"
#define MyAppAssocName "OTP Lite"

[Setup]
AppId={{8F2E1C4A-6D5B-4A3E-9C7E-1B2D3F4A5E6D}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
; PE 文件版本资源只接受四段数字，单独指定；显示名仍用上面的 x.y.z-N
VersionInfoVersion=0.1.2.11
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={localappdata}\{#MyAppName}
; 已安装时默认使用上次的安装目录，而不是回到 DefaultDirName
UsePreviousAppDir=yes
PrivilegesRequired=lowest
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
LicenseFile=安装包\LICENSE
OutputDir=.
OutputBaseFilename=OTP-Lite-{#MyAppVersion}-setup
SetupIconFile=app.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName} {#MyAppVersion}

[Languages]
Name: "cn"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "安装包\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "安装包\{#MyAppExeName}.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "安装包\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "安装包\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "安装包\app.ico"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\app.ico"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\app.ico"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

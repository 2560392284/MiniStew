; MiniStew Windows 安装包脚本（Inno Setup 6）
; 默认安装目录：D:\MiniStew
; 数据目录：D:\MiniStew\Data（写入 HKCU\Software\MiniStew\DataRoot，供程序读取）

#define AppName "MiniStew"
#define AppVersion "1.0.0"
#define AppPublisher "MiniStew"
#define DefaultInstallDir "D:\MiniStew"
#define SourceUI "..\src\MiniStew.UI\bin\Release\net8.0-windows\win-x64\publish\MiniStew.UI.exe"
#define SourceService "..\src\MiniStew.Service\bin\Release\net8.0-windows\win-x64\publish\MiniStew.Service.exe"

[Setup]
AppId={{8C1D9F2E-4B73-4A61-9E28-6F2C1A0D5B94}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL=https://github.com/2560392284/MiniStew
AppSupportURL=https://github.com/2560392284/MiniStew/issues
DefaultDirName={#DefaultInstallDir}
DefaultGroupName={#AppName}
DisableProgramGroupPage=no
OutputDir=..\artifacts
OutputBaseFilename=MiniStew-{#AppVersion}-Setup
Compression=lzma2/ultra64
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
UninstallDisplayIcon={app}\MiniStew.UI.exe
UninstallDisplayName={#AppName} — 轻量 PC 管家
WizardStyle=modern
UninstallFilesDir={app}\unins
CreateUninstallRegKey=yes
CloseApplications=yes
RestartApplications=no
AllowNoIcons=yes
DirExistsWarning=no

[Languages]
; 简体中文语言包非 Inno Setup 官方安装包自带，随仓库内置，保证本地与 CI 一致
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加快捷方式："; Languages: chinesesimplified
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"; Languages: english

[Files]
Source: "{#SourceUI}"; DestDir: "{app}"; DestName: "MiniStew.UI.exe"; Flags: ignoreversion
Source: "{#SourceService}"; DestDir: "{app}"; DestName: "MiniStew.Service.exe"; Flags: ignoreversion

[Registry]
; 告知程序数据根目录（安装目录\Data），卸载时仅删除我们写入的 DataRoot 值
Root: HKCU; Subkey: "Software\MiniStew"; ValueType: string; ValueName: "DataRoot"; ValueData: "{app}\Data"; Flags: uninsdeletevalue

[Dirs]
; 安装时预建数据目录；卸载时保留用户数据（日志、备份、设置），不做删除
Name: "{app}\Data"; Flags: uninsneveruninstall

[Icons]
Name: "{group}\MiniStew"; Filename: "{app}\MiniStew.UI.exe"; Comment: "MiniStew — 轻量 PC 管家"
Name: "{group}\卸载 MiniStew"; Filename: "{uninstallexe}"; Comment: "卸载 MiniStew"
Name: "{autodesktop}\MiniStew"; Filename: "{app}\MiniStew.UI.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\MiniStew.UI.exe"; Description: "立即启动 MiniStew"; Flags: nowait postinstall skipifsilent; Languages: chinesesimplified
Filename: "{app}\MiniStew.UI.exe"; Description: "Launch MiniStew now"; Flags: nowait postinstall skipifsilent; Languages: english


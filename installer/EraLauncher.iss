; 浮星启动器 StarEra Launcher — Windows 安装程序脚本 (Inno Setup 6)
; 用法：powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1

#ifndef AppVersion
  #define AppVersion "0.8.11"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish\EraLauncher-M7.11-Portable-win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\publish"
#endif

#define AppName "浮星启动器"
#define AppEnglishName "StarEra Launcher"
#define AppPublisher "ARE-AAC"
#define AppURL "https://github.com/ARE-AAC/EraLauncher"
#define AppExeName "EraLauncher.exe"

[Setup]
AppId={{8E9A74B1-6D13-4F2C-9E55-2F7D9E3A0520}
AppName={#AppName} ({#AppEnglishName})
AppVersion={#AppVersion}
AppVerName={#AppName} v{#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}/issues
AppUpdatesURL={#AppURL}/releases
DefaultDirName={autopf}\EraLauncher
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=no
DisableWelcomePage=no
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=EraLauncher-v{#AppVersion}-Setup-win-x64
SetupIconFile=..\src\EraLauncher.Host\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName} ({#AppEnglishName})
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
AllowNoIcons=yes

[Languages]
Name: "zhcn"; MessagesFile: "compiler:Default.isl"

[Messages]
SetupAppTitle=安装 - {#AppName}
SetupWindowTitle=安装 - {#AppName} v{#AppVersion}
UninstallAppTitle=卸载 - {#AppName}
UninstallAppFullTitle=卸载 {#AppName}
ButtonBack=< 上一步(&B)
ButtonNext=下一步(&N) >
ButtonInstall=立即安装(&I)
ButtonOK=确定
ButtonCancel=取消
ButtonYes=是(&Y)
ButtonNo=否(&N)
ButtonBrowse=浏览(&R)...
ButtonFinish=完成(&F)
WelcomeLabel1=欢迎使用 [name] 安装向导
WelcomeLabel2=即将把 [name/ver] 安装到你的电脑。%n%n本安装程序已内置完整 .NET 8 运行环境，开箱即用，无需额外安装任何运行库；升级覆盖安装不会清除你的游戏实例与存档。%n%n点击「下一步」继续安装。
WizardSelectDir=选择安装位置
SelectDirDesc=你想将 [name] 安装在哪里？
SelectDirLabel3=安装程序将把 [name] 安装到以下文件夹。
SelectDirBrowseLabel=点击「下一步」继续；如需更改安装路径（例如 D:\Games\EraLauncher），请点击「浏览」。
DiskSpaceMBLabel=至少需要 [mb] MB 可用磁盘空间。
WizardSelectTasks=选择附加任务
SelectTasksDesc=请选择需要执行的附加任务。
SelectTasksLabel2=勾选你在安装 [name] 时希望创建的快捷方式，然后点击「下一步」。
WizardReady=准备安装
ReadyLabel1=安装程序已准备好将 [name] 安装到你的电脑。
ReadyLabel2a=点击「立即安装」开始安装；如需修改设置，请点击「上一步」。
ReadyMemoDir=目标位置：
ReadyMemoTasks=附加任务：
WizardInstalling=正在安装
InstallingLabel=正在安装 [name]，请稍候片刻...
FinishedHeadingLabel=[name] 安装完成
FinishedLabelNoIcons=[name] 已成功安装到你的电脑。
FinishedLabel=[name] 已成功安装到你的电脑，你可以通过桌面或开始菜单快捷方式随时启动。
ClickFinish=点击「完成」退出安装向导。
ExitSetupTitle=退出安装
ExitSetupMessage=安装尚未完成。如果现在退出，程序将不会被安装。%n%n确定要退出安装向导吗？
ConfirmUninstall=确定要彻底卸载 %1 及其程序文件吗？（你的游戏存档与数据目录不会被误删）
UninstallStatusLabel=正在卸载 %1，请稍候...
UninstalledAll=%1 已成功从电脑卸载。

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式（推荐）"; GroupDescription: "附加任务："

[Files]
; 打包免运行库完整版（自带 .NET 8 与 portable.flag，兼容内置自动更新且零前置依赖）
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "data\*,data,runtime\*,runtime"

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; Comment: "现代轻量开源 Minecraft Java 启动器"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon; Comment: "现代轻量开源 Minecraft Java 启动器"

[Run]
Filename: "{app}\{#AppExeName}"; Description: "立即启动 {#AppName}"; Flags: nowait postinstall skipifsilent

;----------------------------------------------------------------------
; AirType → 搜狗输入法 音频桥接 —— Inno Setup 6 安装脚本
;
; 当前交付方案：AirMic 的音频经 WebSocket 送到本机桥接程序，桥接程序把
; 裸 PCM 写进虚拟声卡 CABLE Input，搜狗输入法语音输入读 CABLE Output
; 完成识别与上屏。PC 端不再有自研 TSF 文本服务 / 本地 ASR / 文本注入。
;
; 0.4.0 起桥接本体是单个 AirType.exe（.NET Framework 4.8 WinForms，系统自带
; 运行时），不再需要 Python、不再需要 PowerShell 启动脚本、不再绕执行策略。
;
; 安装内容：AirType.exe + 配置 + 自检文档 + 两个可选维护脚本（装虚拟声卡 / 清旧 TSF）。
; 不注册任何 DLL、不改 CTF/TIP 注册表、不重启 explorer。
;
; 依赖（安装器不代装，见 VERIFY.md / docs/SOGOU_BRIDGE.md）：
;   1. VB-Audio Virtual Cable（提供 CABLE Input / CABLE Output）
;   2. 搜狗输入法 Windows 版，语音输入麦克风设为 CABLE Output
;   3. .NET Framework 4.8（Windows 10 1903+ 已内置，无需另装）
;
; 旧 TSF 安装脚本（含版本目录隔离 / DLL 让路 / profile 清理逻辑）已停用，
; 完整内容保留在 git 历史里：git show <替换前提交>:AirTypeIME/installer/airtype.iss
;
; 构建：powershell -ExecutionPolicy Bypass -File build_inno.ps1
;----------------------------------------------------------------------

#define MyAppName      "AirType 语音输入桥接"
#define MyAppVersion   "0.4.0"
#define MyAppPublisher "AirType"
#define MyAppExe       "AirType.exe"

[Setup]
; 沿用旧版 AppId：从 TSF 版 / 0.3.0 脚本版升级时覆盖同一卸载项，不会留下两个 AirType。
AppId={{2A953F76-1683-47D8-BCA4-A4C9B3171A1F}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\AirType
DefaultGroupName={#MyAppName}
UninstallDisplayName={#MyAppName} {#MyAppVersion}
OutputDir=dist
OutputBaseFilename=AirType-Bridge-Setup-{#MyAppVersion}-x64
Compression=lzma2/max
SolidCompression=yes
ArchitecturesInstallIn64BitMode=x64compatible
ArchitecturesAllowed=x64os
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
WizardStyle=modern
MinVersion=10.0
DisableProgramGroupPage=yes
CloseApplications=no
UninstallDisplayIcon={app}\{#MyAppExe}

[Languages]
Name: "chinese"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加任务:"; Flags: unchecked

[Files]
; 桥接主程序：单 exe，WS 服务 + 虚拟麦 + 右 Ctrl + 状态界面全在里面。
Source: "..\..\AirTypeApp\bin\Release\net48\{#MyAppExe}"; DestDir: "{app}"; Flags: ignoreversion; AfterInstall: CheckExeVersion
; 用户会自己改快捷键 / 端口，所以配置只在首次安装时投放，升级不覆盖。
Source: "..\config\sogou_bridge.json";          DestDir: "{app}\config"; Flags: onlyifdoesntexist
; 无硬件协议自检：伪装成 AirMic 推一段音频，验证桥接能收帧并正常收尾。
Source: "tools\simulate_voice.ps1";             DestDir: "{app}\tools"; Flags: ignoreversion
; 一键装虚拟声卡驱动：只从官网下载并提权安装，不把驱动本体打进安装包（许可限制）。
Source: "tools\install_vbcable.ps1";            DestDir: "{app}\tools"; Flags: ignoreversion
; 老版本 TSF 输入法残留清理（会抢 8765 端口），默认只报告。
Source: "tools\uninstall_legacy_tsf.ps1";       DestDir: "{app}\tools"; Flags: ignoreversion
Source: "VERIFY.md";                           DestDir: "{app}"; Flags: ignoreversion
Source: "..\docs\SOGOU_BRIDGE.md";             DestDir: "{app}\docs"; Flags: ignoreversion

[Icons]
; 开始菜单与桌面（桌面默认不勾）：直接指向 exe，没有脚本层。
Name: "{group}\AirType 语音输入桥接"; Filename: "{app}\{#MyAppExe}"; WorkingDir: "{app}"
Name: "{group}\查看自检指引"; Filename: "{app}\VERIFY.md"
Name: "{commondesktop}\AirType 语音输入桥接"; Filename: "{app}\{#MyAppExe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加任务:"; Flags: unchecked

[InstallDelete]
; 0.3.0 及更早版本装的是 Python 桥接 + 一堆脚本，升级后这些文件不再由 [Files] 管理。
Type: files; Name: "{app}\tools\sogou_bridge.py"
Type: files; Name: "{app}\tools\start_bridge.cmd"
Type: files; Name: "{app}\tools\start_sogou_bridge.ps1"
Type: files; Name: "{app}\tools\check_sogou_bridge.ps1"
; 更老的 TSF 版遗留目录。
Type: filesandordirs; Name: "{app}\versions"
Type: filesandordirs; Name: "{app}\lib"
Type: filesandordirs; Name: "{app}\models"

[UninstallDelete]
; 配置与文档不在 [Files] 里被删除（onlyifdoesntexist 投放的会被记录，这里兜底清目录）。
Type: filesandordirs; Name: "{app}\tools"
Type: filesandordirs; Name: "{app}\config"
Type: filesandordirs; Name: "{app}\docs"

[Run]
; 装完直接开桥接（默认勾选）。它是常驻窗口程序，关掉窗口即停止桥接并退出，没有托盘图标。
Filename: "{app}\{#MyAppExe}"; WorkingDir: "{app}"; Description: "启动 AirType 桥接"; Flags: nowait postinstall skipifsilent
; 装完可选打开自检指引（默认不勾，静默安装不弹）。
Filename: "{sys}\notepad.exe"; Parameters: """{app}\VERIFY.md"""; Description: "查看配置与自检指引"; Flags: postinstall skipifsilent unchecked
; 可选一键装虚拟声卡驱动；勾了才会下载驱动并弹 UAC，装完需重启。
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\tools\install_vbcable.ps1"""; Description: "安装 VB-Audio 虚拟声卡驱动（装完需重启）"; Flags: postinstall skipifsilent unchecked

[Code]
// 安装时断言：装到目标目录的 exe，其文件版本必须与 {#MyAppVersion} 一致。
// 编译期的版本校验在 build_inno.ps1 里做（那里能真正拦住出包）；
// 这里再兜一层，防止有人绕过脚本直接拿 ISCC 编译旧 exe。
procedure CheckExeVersion;
var
  Ver: String;
begin
  if not GetVersionNumbersString(ExpandConstant('{app}\{#MyAppExe}'), Ver) then
    RaiseException('读不到 ' + '{#MyAppExe}' + ' 的文件版本，请确认已用 Release 配置编译 AirTypeApp。');

  if Pos('{#MyAppVersion}', Ver) <> 1 then
    RaiseException('AirType.exe 文件版本 (' + Ver + ') 与安装包版本 {#MyAppVersion} 不一致，请先重新编译 AirTypeApp。');
end;

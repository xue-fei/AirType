;----------------------------------------------------------------------
; AirType → 搜狗输入法 音频桥接 —— Inno Setup 6 安装脚本
;
; 当前交付方案：AirMic 的音频经 WebSocket 送到本机桥接程序，桥接程序把
; 裸 PCM 写进虚拟声卡 CABLE Input，搜狗输入法语音输入读 CABLE Output
; 完成识别与上屏。PC 端不再有自研 TSF 文本服务 / 本地 ASR / 文本注入。
;
; 安装内容：Python 桥接脚本 + 配置 + 五个 PowerShell 工具 + 双击启动器 + 自检文档。
; 不注册任何 DLL、不改 CTF/TIP 注册表、不重启 explorer。
;
; 依赖（安装器不代装，见 VERIFY.md / docs/SOGOU_BRIDGE.md）：
;   1. Python 3.8+（脚本零第三方依赖）
;   2. VB-Audio Virtual Cable（提供 CABLE Input / CABLE Output）
;   3. 搜狗输入法 Windows 版，语音输入麦克风设为 CABLE Output
;
; 旧 TSF 安装脚本（含版本目录隔离 / DLL 让路 / profile 清理逻辑）已停用，
; 完整内容保留在 git 历史里：git show <替换前提交>:AirTypeIME/installer/airtype.iss
;
; 构建：powershell -ExecutionPolicy Bypass -File build_inno.ps1
;----------------------------------------------------------------------

#define MyAppName      "AirType 语音输入桥接"
#define MyAppVersion   "0.3.0"
#define MyAppPublisher "AirType"

[Setup]
; 沿用旧版 AppId：从 TSF 版升级时覆盖同一卸载项，不会留下两个 AirType。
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

[Languages]
Name: "chinese"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
; 桥接主程序（零第三方依赖，装在 tools 下供启动脚本按同目录定位）
Source: "..\tools\sogou_bridge.py";            DestDir: "{app}\tools"; Flags: ignoreversion
; 用户会自己改快捷键 / 端口，所以配置只在首次安装时投放，升级不覆盖。
Source: "..\config\sogou_bridge.json";          DestDir: "{app}\config"; Flags: onlyifdoesntexist
Source: "tools\start_sogou_bridge.ps1";        DestDir: "{app}\tools"; Flags: ignoreversion
; 双击启动器：系统默认 Restricted 策略会禁掉 .ps1，.cmd 内自带 -ExecutionPolicy Bypass。
Source: "tools\start_bridge.cmd";              DestDir: "{app}\tools"; Flags: ignoreversion
Source: "tools\check_sogou_bridge.ps1";        DestDir: "{app}\tools"; Flags: ignoreversion
Source: "tools\uninstall_legacy_tsf.ps1";      DestDir: "{app}\tools"; Flags: ignoreversion
; 一键装虚拟声卡驱动：只从官网下载并提权安装，不把驱动本体打进安装包（许可限制）。
Source: "tools\install_vbcable.ps1";           DestDir: "{app}\tools"; Flags: ignoreversion
; 帧协议自检：伪装成 AirMic 推一段音频，验证桥接服务能收帧并正常收尾。
Source: "tools\simulate_voice.ps1";            DestDir: "{app}\tools"; Flags: ignoreversion
Source: "VERIFY.md";                           DestDir: "{app}"; Flags: ignoreversion
Source: "..\docs\SOGOU_BRIDGE.md";             DestDir: "{app}\docs"; Flags: ignoreversion

[Icons]
; 开始菜单：双击启动器优先，避免用户手工执行 .ps1 被执行策略拦下。
Name: "{group}\启动 AirType 桥接"; Filename: "{app}\tools\start_bridge.cmd"; WorkingDir: "{app}\tools"
Name: "{group}\环境自检"; Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -NoExit -ExecutionPolicy Bypass -File ""{app}\tools\check_sogou_bridge.ps1"""; WorkingDir: "{app}\tools"

[UninstallDelete]
; 从旧 TSF 版升级过来的机器，这些目录不再由 [Files] 管理，卸载时显式清掉。
Type: filesandordirs; Name: "{app}\versions"
Type: filesandordirs; Name: "{app}\lib"
Type: filesandordirs; Name: "{app}\models"
Type: filesandordirs; Name: "{app}\tools"
Type: filesandordirs; Name: "{app}\config"
Type: filesandordirs; Name: "{app}\docs"

[Run]
; 装完可选打开自检指引（默认不勾，静默安装不弹）。
Filename: "{sys}\notepad.exe"; Parameters: """{app}\VERIFY.md"""; Description: "查看配置与自检指引"; Flags: postinstall skipifsilent unchecked
; 可选一键装虚拟声卡驱动；勾了才会下载驱动并弹 UAC，装完需重启。
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\tools\install_vbcable.ps1"""; Description: "安装 VB-Audio 虚拟声卡驱动（装完需重启）"; Flags: postinstall skipifsilent unchecked

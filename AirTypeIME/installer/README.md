# AirType → 搜狗输入法 桥接安装器

当前主线方案：**把 AirMic 送来的音频转发给搜狗输入法语音输入**，由搜狗完成识别与上屏。
自研 TSF 输入法、本地 sherpa ASR、文本注入链路的代码与配置已从仓库移除，不再打包。

## 产物与安装内容

Inno Setup 6 产物：`dist\AirType-Bridge-Setup-<版本>-x64.exe`（需管理员）。
双击安装到 `%ProgramFiles%\AirType`：

```
tools\sogou_bridge.py            桥接主程序（零第三方依赖）
tools\start_bridge.cmd           双击启动服务（内含 -ExecutionPolicy Bypass）
tools\start_sogou_bridge.ps1     启动服务（命令行入口）
tools\check_sogou_bridge.ps1     环境自检（只读）
tools\uninstall_legacy_tsf.ps1   清理旧 TSF 输入法注册（默认只报告）
tools\install_vbcable.ps1        一键下载并提权安装 VB-Audio 虚拟声卡驱动
tools\simulate_voice.ps1         帧协议自检（伪装 AirMic 推流）
config\sogou_bridge.json         配置（已存在时不覆盖）
docs\SOGOU_BRIDGE.md             完整配置与排障文档
VERIFY.md                        安装后自检指引
```

**安装器不代装依赖**：Python 3.8+、VB-Audio Virtual Cable、搜狗输入法 Windows 版
都需要用户自行安装与设置，步骤见 `VERIFY.md` 与 `docs/SOGOU_BRIDGE.md`。
安装向导最后有一个不勾选的可选项「安装 VB-Audio 虚拟声卡驱动」，勾了会调用
`install_vbcable.ps1` 从官网下载并提权安装（官方许可禁止把驱动包集成进安装包），
装完需重启。安装器不注册 DLL、不改注册表、不重启 explorer。
开始菜单提供「启动 AirType 桥接」与「环境自检」两个快捷方式；前者指向 `start_bridge.cmd`，
双击即可，不需要手工放开 PowerShell 执行策略。

## 生成安装包

```powershell
powershell -ExecutionPolicy Bypass -File build_inno.ps1
```

`build_inno.ps1` 需要已安装 Inno Setup 6（编译器 `ISCC.exe`），会先核对所有源文件
再编译。需中文界面时把官方 `ChineseSimplified.isl`（备份在 `installer\languages\`）
放进 Inno Setup 的 `Languages\` 目录：
`https://raw.githubusercontent.com/jrsoftware/issrc/refs/heads/main/Files/Languages/ChineseSimplified.isl`。

常用参数：

```
AirType-Bridge-Setup-0.3.0-x64.exe /SILENT
AirType-Bridge-Setup-0.3.0-x64.exe /VERYSILENT
AirType-Bridge-Setup-0.3.0-x64.exe /DIR="D:\AirType" /SILENT
```

## 安装 / 升级 / 卸载

- AppId 沿用旧版，从 TSF 版升级会覆盖同一卸载项，不会留下两个 AirType。
- 升级不覆盖 `config\sogou_bridge.json`（用户改过快捷键/端口要保留）。
- 卸载：控制面板「应用和功能」→ AirType 语音输入桥接，或安装目录下 `unins000.exe`。
- 从 TSF 版升级过来的机器，卸载时会清掉遗留的 `versions\` / `lib\` / `models\` 目录。
- 若旧 TSF 输入法仍注册在 CTF/TIP（会抢 8765 端口），先跑
  `& "$env:ProgramFiles\AirType\tools\uninstall_legacy_tsf.ps1"` 看报告，确认后加 `-Apply`。

## 历史

旧 TSF / 本地 ASR 方案的 Rust 工程、C++ 外壳、配置、打包脚本与开关脚本已从仓库移除；
旧 `airtype.iss` 内容见 git 历史。仅保留 `uninstall_legacy_tsf.ps1` 用于清理老版本
留下的系统注册项（会抢 8765 端口）。

## 常见问题

- **`.ps1` 报「running scripts is disabled on this system」**：系统默认是
  `Restricted` 执行策略。优先双击 `start_bridge.cmd`（已内置 `-ExecutionPolicy Bypass`），
  或只给当前窗口临时放行，不改系统设置、不需要管理员：
  ```powershell
  Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
  .\start_sogou_bridge.ps1
  ```
  也可用 `powershell -ExecutionPolicy Bypass -File .\start_sogou_bridge.ps1` 一次起。
- **`check_sogou_bridge.ps1` 报 CABLE Input/Output 缺失**：跑
  `powershell -ExecutionPolicy Bypass -File "$env:ProgramFiles\AirType\tools\install_vbcable.ps1"`，
  弹出 UAC 时点「是」，装完重启。
- **桥接启动报端口绑定失败**：8765 被旧 TSF 输入法或另一个桥接实例占用，
  先清理旧输入法，或 `--port 8767` 并同步改 AirMic 配置。
- **有音频但搜狗不出字**：确认搜狗语音输入的麦克风是 `CABLE Output`，
  语音快捷键是默认的**右 Ctrl 长按说话**（按下 PTT 时电脑右 Ctrl 应处于按下状态）；
  若改过键，同步改 `hotkey` / `hotkey_mode`，并用短句单独实测。
- **`simulate_voice.ps1` 最后 `[TEXT]` 为空是故意的**：本方案不产出文本，
  空串只是让旧客户端正常收尾，识别文字由搜狗直接上屏。

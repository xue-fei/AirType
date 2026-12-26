# AirType → 搜狗输入法 桥接安装器

把 AirMic 送来的音频转发给搜狗输入法语音输入，由搜狗完成识别与上屏。
自研 TSF 输入法、本地 sherpa ASR、文本注入链路的代码与配置已从仓库移除，不再打包。

## 0.4.0 的变化

| 项 | 0.3.0 | 0.4.0 |
|---|---|---|
| 桥接本体 | `tools\sogou_bridge.py`（需 Python 3.8+） | **`AirType.exe`**（.NET Framework 4.8，系统自带） |
| 启动方式 | `start_bridge.cmd`（绕 PowerShell 执行策略） | 双击 exe，开始菜单 / 桌面快捷方式 |
| 状态查看 | 控制台日志 | 内置窗口：链路状态 / 电池电量 / 会话与配置三个标签页 |
| 环境自检 | `check_sogou_bridge.ps1` | 窗口内「环境自检」按钮 |
| 关机语义 | Ctrl+C | **关闭窗口 = 停止桥接并退出**（自动松开右 Ctrl） |

安装后目录：

```
AirType.exe                    桥接主程序（WS 服务 + 虚拟麦 + 右 Ctrl + 状态界面）
config\sogou_bridge.json       配置（已存在时不覆盖）
tools\install_vbcable.ps1      一键下载并提权安装 VB-Audio 虚拟声卡驱动
tools\uninstall_legacy_tsf.ps1 清理旧 TSF 输入法注册（默认只报告）
tools\simulate_voice.ps1       帧协议自检（伪装 AirMic 推流）
docs\SOGOU_BRIDGE.md           完整配置与排障文档
VERIFY.md                      安装后自检指引
```

**安装器不代装依赖**：VB-Audio Virtual Cable 与搜狗输入法 Windows 版需要用户自行安装与设置，
步骤见 `VERIFY.md` 与 `docs\SOGOU_BRIDGE.md`。安装向导最后有一个默认不勾的可选项
「安装 VB-Audio 虚拟声卡驱动」，勾了会调用 `install_vbcable.ps1` 从官网下载并提权安装
（官方许可禁止把驱动包集成进安装包），装完需重启。安装器不注册 DLL、不改注册表、
不重启 explorer。

开始菜单提供「AirType 语音输入桥接」与「查看自检指引」；桌面快捷方式默认不勾。

## 生成安装包

```powershell
powershell -ExecutionPolicy Bypass -File build_inno.ps1
```

`build_inno.ps1` 会先判断 `AirTypeApp\bin\Release\net48\AirType.exe` 是否缺失或比源码旧，
必要时自动 `dotnet build -c Release`，然后核对全部源文件再调 ISCC 编译。
需已安装 Inno Setup 6（编译器 `ISCC.exe`）；中文界面用官方 `ChineseSimplified.isl`
（备份在 `installer\languages\`），放进 Inno Setup 的 `Languages\` 目录即可。

版本号有三处必须一致，`build_inno.ps1` 在编译前会逐项比对，对不上直接退出（不会出包）：

| 位置 | 值 |
|---|---|
| `airtype.iss` | `#define MyAppVersion "0.4.0"` |
| `AirTypeApp/AirTypeApp.csproj` | `<Version>0.4.0</Version>`（同时写 `AssemblyVersion` / `FileVersion`） |
| `AirType.exe` 文件版本 | `0.4.0.0`（由 csproj 决定，编译后可查文件属性） |

另有一层安装时保险：`airtype.iss` 的 `AfterInstall: CheckExeVersion` 会在安装过程中
再校验一次装进去的 exe 版本，不一致就弹错中断——用来防「绕过脚本直接拿 ISCC 编译」。

常用参数：

```
AirType-Bridge-Setup-0.4.0-x64.exe /SILENT
AirType-Bridge-Setup-0.4.0-x64.exe /VERYSILENT
AirType-Bridge-Setup-0.4.0-x64.exe /DIR="D:\AirType" /SILENT
```

## 安装 / 升级 / 卸载

- AppId 沿用旧版，从 TSF 版或 0.3.0 脚本版升级会覆盖同一卸载项，不会留下两个 AirType。
- 升级不覆盖 `config\sogou_bridge.json`（用户改过快捷键/端口要保留）。
- 升级到 0.4.0 时，`[InstallDelete]` 会删掉 0.3.0 留下的 `tools\sogou_bridge.py`、
  `start_bridge.cmd`、`start_sogou_bridge.ps1`、`check_sogou_bridge.ps1`，
  以及更老的 `versions\` / `lib\` / `models\` 目录。
  仓库里的 `installer\tools\` 仍留着这几个 0.3.0 专用脚本（`check_sogou_bridge.ps1`、
  `start_sogou_bridge.ps1`、`start_bridge.cmd`）**只作留档对照，不再投放到安装目录**，
  留着是为了能查到旧版是怎么跑的。
- 卸载：控制面板「应用和功能」→ AirType 语音输入桥接，或安装目录下 `unins000.exe`。
- 若旧 TSF 输入法仍注册在 CTF/TIP（会抢 8765 端口），先跑
  `& "$env:ProgramFiles\AirType\tools\uninstall_legacy_tsf.ps1"` 看报告，确认后加 `-Apply`。

## 常见问题

- **exe 双击后提示缺少 .NET Framework**：只可能出现在 Windows 7/8 上。Win10 1903+ 自带
  .NET Framework 4.8；缺失时从微软官网装 4.8 运行时即可。
- **SmartScreen 提示「已保护你的电脑」**：安装包与 exe 都未做代码签名，点「更多信息 → 仍要运行」。
- **报「端口绑定失败 8765」**：窗口会正常打开、日志里提示原因。通常是另一个桥接实例
  （旧 Python 版或 TSF 输入法）占着 8765，先关掉它，或 `--port 8767` 并同步改 AirMic 配置。
- **「环境自检」提示 CABLE Input/Output 缺失**：跑
  `powershell -ExecutionPolicy Bypass -File "$env:ProgramFiles\AirType\tools\install_vbcable.ps1"`，
  弹出 UAC 时点「是」，装完重启。
- **有音频但搜狗不出字**：确认搜狗语音输入的麦克风是 `CABLE Output`，
  语音快捷键是默认的**右 Ctrl 长按说话**（按下 PTT 时电脑右 Ctrl 应处于按下状态）；
  若改过键，同步改 `hotkey` / `hotkey_mode`，并用短句单独实测。
- **`simulate_voice.ps1` 最后 `[TEXT]` 为空是故意的**：本方案不产出文本，
  空串只是让旧客户端正常收尾，识别文字由搜狗直接上屏。

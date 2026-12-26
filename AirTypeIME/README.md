# AirTypeIME

AirType 的 PC 端：**把 AirMic 送来的音频转发给搜狗输入法语音输入**，由搜狗完成识别与上屏。
自研 TSF 输入法、本地 sherpa ASR、daemon 与文本注入链路的代码已从仓库移除。

0.4.0 起 PC 端是**单个 `AirType.exe`**（.NET Framework 4.8 WinForms，系统自带运行时），
不再需要 Python、不再需要 PowerShell 启动脚本。仓库里的 `tools/sogou_bridge.py` 保留作
协议对照与排障参考，安装包不再投放。

## 链路

```text
[AirMic / ESP32-S3] --Wi-Fi / WebSocket v1 / 裸 PCM--> [AirType.exe]
        |-- 右 Ctrl 长按(hold) --> 搜狗输入法语音输入 --> 识别 + 上屏
        `-- PCM --> CABLE Input (VB-CABLE) --> CABLE Output --> 搜狗读取
```

PC 端**不做 ASR、不做文本注入、不注册输入法 DLL**。按下 PTT 触发电脑**右 Ctrl 按下**
（`VK_RCONTROL` + 扩展键标志），松开 PTT 松开；音频同时写进虚拟麦克风，
识别与上屏全部交给搜狗输入法。

## 目录

```
AirTypeApp/                         C# 单 exe 桥接程序（0.4.0 起的主交付物）
  AirTypeApp.csproj                 net48 / WinForms / 版本号在此
  BridgeCore.cs                     WS 服务 + 会话状态机（START/AUDIO/END/CANCEL）
  Protocol.cs                       v1 帧编解码 + RFC6455 握手/掩码/分片
  VirtualMic.cs                     waveOut 虚拟麦（GCHandle 固定 WAVEHDR）
  Hotkey.cs                         右 Ctrl 长按/切换注入
  DeviceState.cs                    轮询设备 /api/state（电量、状态）
  MainForm.cs                       状态界面：链路状态 / 电池电量 / 会话与配置
tools/sogou_bridge.py               旧 Python 桥接（协议对照与排障用，不再投放）
tools/mock_airmic.py                无硬件推流测试（v1 帧协议）
config/sogou_bridge.json            配置（默认 rctrl + hold，端口 8765）
docs/SOGOU_BRIDGE.md                完整配置、排障与验证记录
docs/PROTOCOL.md                    帧协议 v1 规范（固件与桥接共用）
installer/airtype.iss               Inno Setup 安装脚本
installer/tools/*.ps1               装虚拟声卡 / 清旧输入法 / 模拟推流
installer/README.md、VERIFY.md      安装与自检指引
```

## 常用命令

```powershell
# 编译单 exe（产物 AirTypeApp\bin\Release\net48\AirType.exe）
dotnet build AirTypeApp -c Release

# 启动（正式：右 Ctrl 长按说话 + 虚拟麦克风）
.\AirTypeApp\bin\Release\net48\AirType.exe

# 只验证协议，不碰声卡/按键
.\AirTypeApp\bin\Release\net48\AirType.exe --port 8767 --dry-run

# 看播放设备全名
.\AirTypeApp\bin\Release\net48\AirType.exe --list-devices

# 无硬件推一段音频（另开窗口）
.\installer\tools\simulate_voice.ps1 -DurationMs 300 -Port 8767
```

```bash
python tools/sogou_bridge.py --list-devices      # 旧 Python 桥接（对照用）
python tools/mock_airmic.py --duration-ms 300    # 模拟 AirMic 推一段
```

## 依赖

| 依赖 | 说明 |
|---|---|
| .NET Framework 4.8 | Windows 10 1903+ 自带，无需另装 |
| VB-Audio Virtual Cable | 提供 CABLE Input / CABLE Output，`installer/tools/install_vbcable.ps1` 一键装 |
| 搜狗输入法 Windows 版 | 语音输入麦克风设为 `CABLE Output`，快捷键保持默认右 Ctrl |
| Inno Setup 6 + 中文语言包 | 仅构建安装包时需要 |
| .NET SDK（dotnet build） | 仅构建 exe 时需要 |
| PlatformIO + pyserial | 仅编译固件时需要，见 `AirMicNode/README.md` |

构建安装包：`installer/build_inno.ps1` → `installer/dist/AirType-Bridge-Setup-0.4.0-x64.exe`。

## 历史

自研 TSF 文本服务 + 本地 sherpa-onnx ASR 的 Rust workspace、C++ 外壳、
旧配置与相关工具脚本已于 2026-12-26 从仓库移除；如需查阅，见 git 历史。
同日 PC 端从「Python 脚本 + PowerShell 启动器」改为「单个 .NET Framework 4.8 exe」，
版本号升到 0.4.0。

# AirTypeIME

AirType 的 PC 端：**把 AirMic 送来的音频转发给搜狗输入法语音输入**，由搜狗完成识别与上屏。
自研 TSF 输入法、本地 sherpa ASR、daemon 与文本注入链路的代码已从仓库移除。

## 链路

```text
[AirMic / ESP32-S3] --Wi-Fi / WebSocket v1 / 裸 PCM--> [tools/sogou_bridge.py]
        |-- 右 Ctrl 长按(hold) --> 搜狗输入法语音输入 --> 识别 + 上屏
        `-- PCM --> CABLE Input (VB-CABLE) --> CABLE Output --> 搜狗读取
```

PC 端**不做 ASR、不做文本注入、不注册输入法 DLL**。按下 PTT 触发电脑**右 Ctrl 按下**
（`VK_RCONTROL` + 扩展键标志），松开 PTT 松开；音频同时写进虚拟麦克风，
识别与上屏全部交给搜狗输入法。

## 目录

```
tools/sogou_bridge.py              桥接主程序（Python 标准库，零第三方依赖）
tools/mock_airmic.py              无硬件推流测试（v1 帧协议）
config/sogou_bridge.json          配置（默认 rctrl + hold，端口 8765）
docs/SOGOU_BRIDGE.md              完整配置、排障与验证记录
docs/PROTOCOL.md                  帧协议 v1 规范（固件与桥接共用）
installer/airtype.iss              Inno Setup 安装脚本
installer/tools/*.ps1             启动 / 自检 / 装虚拟声卡 / 清理旧输入法 / 模拟推流
installer/README.md、VERIFY.md    安装与自检指引
```

## 常用命令

```powershell
cd installer\tools
.\start_bridge.cmd                  # 双击启动（内含 -ExecutionPolicy Bypass）
.\check_sogou_bridge.ps1            # 环境自检（只读）
.\start_sogou_bridge.ps1 -DryRun    # 只验证协议，不碰声卡/按键
.\start_sogou_bridge.ps1            # 正式：右 Ctrl 长按说话 + 虚拟麦克风
.\simulate_voice.ps1 -DurationMs 300
```

```bash
python tools/sogou_bridge.py --list-devices      # 看播放设备全名
python tools/mock_airmic.py --duration-ms 300    # 模拟 AirMic 推一段
```

## 依赖

| 依赖 | 说明 |
|---|---|
| Python 3.8+ | 桥接脚本零第三方依赖 |
| VB-Audio Virtual Cable | 提供 CABLE Input / CABLE Output，`installer/tools/install_vbcable.ps1` 一键装 |
| 搜狗输入法 Windows 版 | 语音输入麦克风设为 `CABLE Output`，快捷键保持默认右 Ctrl |
| Inno Setup 6 + 中文语言包 | 仅构建安装包时需要 |
| PlatformIO + pyserial | 仅编译固件时需要，见 `AirMicNode/README.md` |

构建安装包：`installer/build_inno.ps1` → `installer/dist/AirType-Bridge-Setup-<版本>-x64.exe`。

## 历史

自研 TSF 文本服务 + 本地 sherpa-onnx ASR 的 Rust workspace、C++ 外壳、
旧配置与相关工具脚本已于 2026-12-26 从仓库移除；如需查阅，见 git 历史。


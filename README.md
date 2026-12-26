# AirType
基于 ESP32-S3 SuperMini 无线语音节点与搜狗输入法语音输入的语音输入系统

AirMicNode  
基于 ESP32-S3 SuperMini 的 Wi-Fi 语音采集节点（PTT + 裸 PCM 16kHz/16bit/mono）

AirTypeIME  
PC 端音频桥接：接收音频，写入虚拟麦克风 `CABLE Input`；
按下 PTT 触发电脑**右 Ctrl 按下**（搜狗语音输入快捷键），松开则松开；
**识别与上屏由搜狗输入法完成**，PC 端不再自研输入法与 ASR

当前方案、配置步骤与排障见 [AirTypeIME/docs/SOGOU_BRIDGE.md](AirTypeIME/docs/SOGOU_BRIDGE.md)。
自研 TSF 输入法 + 本地 sherpa ASR 链路的源码、配置与工具已移除，需要查阅见 git 历史。

## 交付产物

| 产物 | 路径 | 用法 |
|---|---|---|
| PC 安装包 | `AirTypeIME/installer/dist/AirType-Bridge-Setup-0.3.0-x64.exe` | 双击安装（管理员），向导末尾可勾选装虚拟声卡驱动 |
| 固件单文件镜像 | `AirMicNode/dist/AirMic-SuperMini-merged.bin` | 从 `0x0` 一次刷入 ESP32-S3 SuperMini |
| 一键刷机 | `AirMicNode/tools/flash.ps1` | `powershell -ExecutionPolicy Bypass -File tools\flash.ps1 -Build -Monitor` |
| 环境自检 | 安装目录 `tools\check_sogou_bridge.ps1` | 只读检查全部依赖 |

构建命令：安装包 `installer/build_inno.ps1`（需 Inno Setup 6 + 官方中文语言包），
固件 `python -m platformio run -d AirMicNode -e supermini`（需 PlatformIO + pyserial）。

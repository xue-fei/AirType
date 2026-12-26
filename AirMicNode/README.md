# AirMic Node

AirType 的硬件端：ESP32-S3 SuperMini + INMP441 数字麦克风 + PTT 按键 + 板载 WS2812，通过 Wi-Fi WebSocket 把语音推给 PC 端桥接程序 `AirType.exe`（0.4.0 起；更早是 `sogou_bridge.py`，端口同为 8765）。

**定位**：Wi-Fi 语音输入外设，不是蓝牙麦克风。固件只采集与推流，不实现 ASR；
PC 端把裸 PCM 写进虚拟声卡 `CABLE Input`，并按下/松开**右 Ctrl** 触发搜狗语音输入，
**识别与上屏全部由搜狗输入法完成**。旧的自研 TSF 输入法 / 本地 sherpa ASR 链路的
源码与配置已从仓库移除，详见 [docs/SOGOU_BRIDGE.md](../AirTypeIME/docs/SOGOU_BRIDGE.md)。

## 已实现功能

| 功能 | 实现 |
|---|---|
| I2S 采集 | INMP441，16kHz / 32bit slot → S16LE，20ms / 320 samples / 640B 一帧 |
| 音频传输 | 裸 PCM，WebSocket binary 帧，帧协议 v1（8 字节头） |
| PTT | 消抖、按下即录、短按 `<250ms` 取消、松键触发识别 |
| 状态灯 | 单色 GPIO 或板载 WS2812，非阻塞灯效区分 9 种状态 |
| 配网 | SoftAP 热点 + 网页（`http://192.168.4.1/`）+ 串口回退，Wi-Fi 与 PC 地址存 NVS，换路由器 / 换 PC 都不用重刷固件 |
| 网络 | Wi-Fi STA 断线重连、WebSocket 自动重连、Wi-Fi 恢复后主动重建连接 |
| 心跳 | 每 5s `PING`，服务端回 `PONG` |
| 服务端消息 | 解析 `STATUS` / `TEXT`，串口打印识别结果 |
| 保护 | 50s 自动结束、上传超时、录音中断网丢弃缓冲、队列满丢最旧帧 |
| 关机 / 深睡 | 双击短按关机、空闲 5 分钟自动深睡、按 PTT（GPIO2 / ext0）唤醒；长按讲话不会误关机 |
| 电池电量 | 复用 GPIO3 板载 `USB_IN` 分压，空闲时采样反推电池电压 / 百分比，写入 `/api/state` 与 `[BAT]` 串口日志；插 USB 时显示「充电中」|

## 目录

```
AirMicNode/
├── platformio.ini              supermini（目标板）/ esp32s3（通用底板）/ native（协议单测）
├── include/
│   ├── airmic_config.h         引脚 / 时序 / 特性开关（集中配置）
│   ├── secrets.h.example       Wi-Fi 与 PC 地址模板（NVS 没配过时的兜底）
│   ├── protocol.h              帧协议 v1（纯标准 C++，无 Arduino 依赖）
│   ├── wifi_credentials.h      凭据解析 / 格式化 / 校验（纯标准 C++）
│   ├── credential_store.h      凭据的 NVS 读写（Preferences）
│   ├── provisioning.h          SoftAP 配网（网页 + 串口）
│   ├── audio_capture.h         I2S 采集 + FreeRTOS 队列
│   ├── ptt_button.h            按键消抖
│   ├── status_led.h            状态灯灯效
│   ├── wifi_manager.h          Wi-Fi 连接与省电
│   └── net_client.h            WebSocket 收发封装
├── src/                        对应实现 + main.cpp 主状态机
├── test/
│   ├── test_protocol/          native 单测（字节布局对齐 Rust 端）
│   └── test_wifi_credentials/  native 单测（凭据解析 / JSON / URL 解码）
├── tools/verify_ime_bridge.py  无硬件时打真实 PC 端的协议一致性验证
└── docs/WIRING.md              接线表与灯效表
```

## 快速开始

### 1. 网络配置

**方式 A：网页配网（推荐）**——不用填任何文件，直接烧录。上电后设备发现 NVS 里没有凭据，会自己开一个热点：

```
SSID:  AirMic-XXXXXX         （XXXXXX = 芯片 MAC 后 6 位）
地址:  http://192.168.4.1/    （热点不加密，状态灯青色慢闪）
```

用手机 / 电脑连上这个热点打开页面，选 Wi-Fi、填密码、保存，设备自动重启并接入。也可以不连热点，直接在串口发一行：

```
MyHomeWiFi:wifi-password
```

或等价的 JSON：`{"ssid":"MyHomeWiFi","pass":"wifi-password"}`（`password` 也行，密码留空表示开放网络）。要一并配 PC 端地址就加两个字段：

```json
{"ssid":"MyHomeWiFi","pass":"wifi-password","host":"192.168.2.177","port":8765}
```

`host` / `port` 必须成对出现（或都不写 = 用编译期默认），`host` 只接受字母、数字、`.`、`-`、`_`，端口 1–65535。

**方式 B：编译期写死（调试用）**

```bash
cp include/secrets.h.example include/secrets.h
```

编辑 `include/secrets.h`：填 `WIFI_SSID` / `WIFI_PASS`。**只在 NVS 里还没有已存凭据时生效**（配网成功后以 NVS 为准）。该文件已在 `.gitignore` 中。

**重新配网**：已有凭据时，**开机 250ms 内按住 PTT** 会强制进入配网模式，用来换路由器、纠正错误凭据或改 PC 端地址。配网模式等 5 分钟超时，超时后退回旧凭据（没有旧凭据就离线待机）。

### PC 端地址（`host` / `port`）

设备连哪个 PC 由优先级决定：

| 优先级 | 来源 | 说明 |
|---|---|---|
| 1 | NVS（配网页面 / 串口 JSON） | 换 PC 时重新配网即可，**不用重刷固件** |
| 2 | `secrets.h` 的 `AIRTYPE_HOST` / `AIRTYPE_PORT` | 编译期默认，仅作兜底 |

配网页面的地址栏**只在 NVS 里已配过时回填**；没配过就留空，占位符显示编译期默认。留空保存不会把编译期默认写进 NVS，`secrets.h` 因此始终是兜底权威。串口 JSON 与网页表单等价。

PC 端桥接程序默认监听局域网，见 `AirTypeIME/config/sogou_bridge.json`：

```json
"bind": "0.0.0.0",
"port": 8765,
"path": "/ws",
"hotkey": "rctrl",
"hotkey_mode": "hold"
```

本机编译期默认已写在 `include/secrets.h`（gitignore）：`AIRTYPE_HOST=192.168.2.177`、
`AIRTYPE_PORT=8765`。配网页面的「PC 地址」留空即用这两个值，换 PC 只需重新配网。

### 2. 接线

按 [docs/WIRING.md](docs/WIRING.md) 接 INMP441、按键、状态灯。引脚不同就改 `include/airmic_config.h`。

### 3. 编译 / 烧录 / 监视

PlatformIO 用 `pip install --user platformio` 安装，`pio.exe` 不在 PATH 时统一用 `python -m platformio`：

```bash
cd AirMicNode
python -m platformio run -d . -e supermini            # 编译（目标板 ESP32-S3 SuperMini）
python -m platformio run -d . -e supermini -t upload  # 烧录（USB-C 口）
python -m platformio device monitor -d . -b 115200    # 串口日志（走 USB CDC）
python -m platformio test  -d . -e native             # 纯逻辑单测（帧协议 + 凭据解析），无需硬件
```

首次编译会自动下载 ESP32 platform、Xtensa 工具链与依赖库。

也可以一键编译 + 烧录（自动挑 USB 串口，插上设备后直接跑）：

```powershell
powershell -ExecutionPolicy Bypass -File tools\flash.ps1 -Build -Monitor
```

`flash.ps1` 会检查 PlatformIO、枚举串口、编译并上传；卡在 `Connecting...` 时
按住板上 BOOT 键再点一下 RESET 进入下载模式后重试。

SuperMini 的引脚是 **2.54mm 间距、半孔 + 通孔混合焊盘**：焊排针可直插面包板做原型，也可以贴焊在载板上。板载 WS2812 在 **GPIO48**，灯效直接用，不用外接 LED。

### 4. 联调

```powershell
# PC 端（另一个终端）：启动桥接服务
& "$env:ProgramFiles\AirType\AirType.exe"
# 仓库内调试跑（先看协议自检，不用真声卡）
& "..\AirTypeApp\bin\Release\net48\AirType.exe" --port 8767 --dry-run
```

无硬件时先验证帧协议能被桥接程序正确接受：

```powershell
python ../AirTypeIME/tools/mock_airmic.py --duration-ms 300
# 或
& "../AirTypeIME/installer/tools/simulate_voice.ps1" -DurationMs 300
```

上电后串口应依次出现 `[WiFi] 已连接` → `[WS] 已连接` → 状态灯进入待机慢闪。
按住 PTT 说话、松开，串口打印 `START / END / [STATUS] done / [TEXT]`，
其中 `[TEXT]` 为空是**故意的**（桥接不产出文本，识别文字由搜狗直接上屏）。

## 帧协议 v1

完整规范见 [../AirTypeIME/docs/PROTOCOL.md](../AirTypeIME/docs/PROTOCOL.md)。固件侧只做这些事：

```
[0]=0xA1 [1]=0x01 [2]=kind [3]=0 [4..5]=seq:u16 LE [6..7]=payload_len:u16 LE [8..]=payload
```

| kind | 方向 | payload |
|---|---|---|
| `0x01` START | → | `{"device":"...","codec":"pcm_s16le","sample_rate":16000,"channels":1,"bits_per_sample":16}` |
| `0x02` AUDIO | → | 640B 裸 PCM S16LE |
| `0x03` END | → | 空 |
| `0x04` CANCEL | → | 空 |
| `0x05` PING / `0x06` PONG | ↔ | 空 |
| `0x81` STATUS | ← | JSON，`state` = ready / recognizing / done / cancelled / error |
| `0x82` TEXT | ← | UTF-8 最终文本 |

**seq 策略**：固件使用**全局连续递增**，不按 PTT 段重置。服务端 `Session` 用 `last_seq+1` 做乱序诊断，重置会导致每段开头多一条告警；协议 v1 未强制 `START` 的 seq 必须为 0，`u16` 自然回绕。

**时序保证**：松键时先 `drainAudio()` 把队列里在途的 AUDIO 全部发出，再发 END/CANCEL，避免尾音落在收尾帧之后被丢弃。连接断开且未收到 END 时，服务端按协议丢弃缓冲，不会把半句话打进输入框。

## 状态灯

见 [docs/WIRING.md](docs/WIRING.md) 的灯效表。**默认使用板载 WS2812**（SuperMini 的板载灯在 GPIO48），无需外接元件；设 `AIRMIC_LED_WS2812=0` 可改回 GPIO2 外接单色 LED（串 330Ω）。

## 关键配置（`include/airmic_config.h`）

| 项 | 默认 | 说明 |
|---|---|---|
| `AIRMIC_LED_WS2812` | 1 | 1 = 板载 WS2812 RGB（GPIO48）；0 = 外接单色 LED（GPIO2）|
| `PIN_WS2812` | 48 | 板载灯信号脚，可在 `secrets.h` 覆盖（个别板型为 GPIO21）|
| `AIRMIC_LED_ACTIVE_HIGH` | 1 | LED 电平极性 |
| `AIRMIC_PTT_ACTIVE_LOW` | 0 | 按键极性（0 = 按下 3V3 / 高电平有效，需外部下拉 10kΩ）|
| `AIRMIC_I2S_LEFT_CHANNEL` | 1 | 0 = 切右声道（L/R 接 VDD 时）|
| `AIRMIC_DEVICE_ID` | 空 | 空则由 MAC 生成 `airmic-XXXXXX` |
| `PTT_CANCEL_MS` | 250 | 短按取消阈值 |
| `MAX_RECORD_MS` | 50000 | 忘记松键的兜底（服务端 60000）|
| `AUDIO_QUEUE_LEN` | 32 | 采集→发送的帧队列深度（640B × 32 ≈ 640ms 缓冲）|
| `POWER_GESTURE_GAP_MS` | 500 | 双击关机：两次短按的最大间隔 |
| `POWER_HINT_MS` | 1200 | 关机提示灯效 / 等松手时长 |
| `POWER_GESTURE_ABORT_MS` | 400 | 第二击按住超过此时长取消关机（判定为想说话）|
| `POWER_IDLE_MS` | 300000 | 空闲 5 分钟自动深睡 |
| `PIN_BATTERY_SENSE` | 3 | 板载 `USB_IN` 分压中点（ADC1_CH2），复用测电池电压 |
| `BATTERY_POLL_MS` | 5000 | 电量采样间隔（仅空闲时）|
| `BATTERY_DIODE_DROP_MV` | 250 | BAT60B 压降补偿，可在 `secrets.h` 覆盖 |
| `BATTERY_CALIBRATION` | 1.0 | ADC / 分压误差校准，可在 `secrets.h` 覆盖 |
| `PROVISION_TIMEOUT_MS` | 300000 | 配网页面等待上限（5 分钟）|
| `PTT_BOOT_HOLD_MS` | 250 | 开机按住 PTT 强制配网的窗口（深睡唤醒时跳过）|
| `PROVISION_SCAN_MAX` | 12 | 配网页面最多列出多少个附近热点 |
| `AIRTYPE_HOST` | `192.168.1.100` | PC 端地址**编译期默认**；NVS 里配过就以 NVS 为准 |
| `AIRTYPE_PORT` | 8765 | PC 端端口**编译期默认**；同上 |

## 验证记录

本机无硬件，验证覆盖「编译 + 协议字节 + 打真实 PC 端」三层：

| 项目 | 结果 |
|---|---|
| `pio run -e supermini` | **SUCCESS**，无编译警告；RAM 15.4%（50508 / 327680 B）、Flash 70.4%（922413 / 1310720 B）；`firmware.bin` 922784 B；链接进 `sdk/esp32s3/qio_qspi/` 的 `spiram*.c.obj`，证明 quad PSRAM 已按 `qio` 编入 |
| `pio run -e esp32s3` | **SUCCESS**，无编译警告；`firmware.bin` 862KB；RAM 15.3%（50200 / 327680 B）、Flash 26.4%（882233 / 3342336 B） |
| `pio test -e native` | **30 / 30 PASSED**（`test_protocol` 9 + `test_wifi_credentials` 21）：帧头字节布局与 PC 端 `sogou_bridge.py` 的 `make_frame` / `parse_frame` 逐字节对齐；凭据解析覆盖 `"SSID:PASS"`、JSON 转义 / `\uXXXX` 代理对、URL 解码、32/63 字节边界，以及 `host`/`port` 的成对校验、字符集与端口范围 |
| `tools/verify_ime_bridge.py` 打真实 daemon | **3 / 3 PASS**：正常 PTT（含 u16 seq 回绕 + PING/PONG）、连续 seq 多段会话、短按取消；服务端均正常回 `done` + `TEXT` / `cancelled` 且无 `error` |

工具链：PlatformIO Core 6.2.0 / espressif32 6.13.0 / Arduino-ESP32 2.0.17（IDF 4.4）/ WebSockets 2.7.3 / Adafruit NeoPixel 1.16.0。

**本次交付（2026-12-26）**：`tools/flash.ps1` 一键编译刷机脚本、`include/secrets.h`
（本机 PC 地址 192.168.2.177:8765）、文档改为搜狗桥接方案；重新编译 `firmware.bin` 915 KB 成功。
本机只枚举到 COM1，ESP32-S3 SuperMini 尚未接入，刷机待插线后执行。

`supermini` 与 `esp32s3` 两个 env 的差异只在构建配置（Flash 4MB / quad PSRAM / USB CDC），**GPIO 完全一致**，固件源码无差异。

**仍需上电实测**：INMP441 实际波形与左右声道选择、Wi-Fi 上行吞吐与丢帧、按键消抖手感、板载 WS2812 实灯、整段端到端延迟。这些无法在 PC 上验证。

## 已知限制 / 下一步

- **配网安全**：配网热点不加密（本机没有屏幕可展示随机密码），密码经明文 HTTP 提交，仅建议在家庭局域网内使用；配网完成即关闭热点。后续可加 DNS 强制门户（`/generate_204` 已做 302 跳转）与 HTTPS。
- **PC 端地址只支持 IPv4 / 域名**：`host` 字符集为字母、数字、`.`、`-`、`_`，不接受 IPv6 文字地址（含 `:`）；也不接受在地址里带端口或 scheme（端口单独填）。
- **配网页面无认证**：热点与页面均无密码，任何能连上热点的人都能改这台设备的 Wi-Fi / PC 地址。仅建议在家庭局域网内使用。
- **连续按键**：上一段识别结果尚未返回时（`Uploading`），新按键会被忽略，避免并发 ASR 与 seq 错乱。
- **编码**：v1 裸 PCM 256kbps，与既有三端音频流系统一致；换 Opus / ADPCM 只需改 `START` 的 `codec` 与 PC 端 `audio.rs` 的解码层。
- **电池电量为粗测**：复用 GPIO3 的 USB 插入检测分压反推电压，只在空闲时采样、二极管压降用固定值补偿，误差约 ±0.2V；插 USB 充电时读不到电池电压。精确测量需外接分压，见 [docs/WIRING.md](docs/WIRING.md)。
- **电源管理**：modem sleep + 录音时高性能切换 + 深睡按键唤醒已做。深睡唤醒等于重启（Wi-Fi/WS 需 1~2s 重连），且板载无欠压保护，深睡仍耗约 1~2mA；长期存放需物理断电。详见 [docs/WIRING.md](docs/WIRING.md) 的「电源 / 电池 / 开关机」。
- **上屏依赖搜狗**：固件与桥接程序都不做文本注入；搜狗语音输入必须已开启、麦克风设为 `CABLE Output`、语音快捷键保持默认右 Ctrl，否则桥接只会转发音频而不出字。
- 音频采集跑在 core 0，WebSocket 跑在 Arduino loop（core 1），避免跨任务调用非线程安全的 `WebSocketsClient`。

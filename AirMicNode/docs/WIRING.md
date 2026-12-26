# AirMic Node 接线说明

目标主控：**ESP32-S3 SuperMini**（ESP32-S3FH4R2，4MB Flash + 2MB PSRAM，原生 USB-C，板载 WS2812 在 GPIO48）。PlatformIO 环境见 `platformio.ini` 的 `[env:supermini]`。

其他板（Lolin S3 Mini / XIAO ESP32S3 / DevKitC-1）把 `platformio.ini` 的 `default_envs` 改成 `esp32s3`，并核对本页末尾的「避开这些脚」。

> ⚠️ **别和 ESP32-C3 SuperMini 搞混**：两者外形几乎一样，但 C3 版是 RISC-V **单核 160MHz**、400KB SRAM、**无 PSRAM**、只引出 13 个 GPIO（0–10、20、21，**GPIO12–17 被 Flash 占用**），板载灯是 **GPIO8 的蓝色单色 LED（低电平点亮）**，**没有 GPIO48**。本页所有配置（`qio_qspi` PSRAM、GPIO48 灯）都只适用于 **S3** 版。

## ESP32-S3 SuperMini 兼容性

**固件引脚与 SuperMini 完全兼容，无需改任何 GPIO**：

| 功能 | GPIO | SuperMini 状况 |
|---|---|---|
| INMP441 `SCK` / BCLK | 4 | 安全 GPIO，已引出 |
| INMP441 `WS` / LRCK | 5 | 安全 GPIO，已引出 |
| INMP441 `SD` / DOUT | 6 | 安全 GPIO，已引出 |
| PTT 按键 | 2 | 安全 GPIO，已引出；高电平有效 |
| 单色状态灯（不用） | 7 | 安全 GPIO，已引出 |
| **板载 WS2812** | **48** | **板载 RGB，正好对应** |

SuperMini 已板载 **USB-C、LDO、BOOT 按键、WS2812**，所以外部只需接 **INMP441 + PTT 按键**。

```
ESP32-S3 SuperMini
  ├─ 3V3  ─── INMP441 VDD   (+ 100nF 到 GND)
  ├─ GND  ─── INMP441 GND
  ├─ GPIO4 ─── INMP441 SCK
  ├─ GPIO5 ─── INMP441 WS
  ├─ GPIO6 ─── INMP441 SD
  ├─ GND  ─── INMP441 L/R      ← 左声道
  ├─ GPIO2 ─── PTT 按键 ─── 3V3 ← 按下 3.3V / 松开 0V，高电平有效
  └─ GPIO2 ─── [ 10kΩ ] ── GND ← 外部下拉，保证松开是稳定的 0V
  （WS2812 板载，无需接线；USB-C 供电 + 下载）
```

### 三个必须注意的点

1. **引脚是 2.54mm 间距，半孔 + 通孔混合焊盘**：可以焊排针插面包板做原型，也可以贴焊在载板上。不需要强制画 PCB。
2. **PSRAM 要在 `platformio.ini` 里显式声明**（已配好 `qio_qspi`）。本板是 **ESP32-S3FH4R2 = quad PSRAM**，`qio` 正确；只有换成 octal PSRAM 版本时才需要把 `board_build.arduino.memory_type` 改成 `opi_opi`、`board_build.psram_type` 改成 `opi`。若烧录后启动崩溃/反复重启，先核对芯片型号。
3. **板载 WS2812 在 GPIO48**（与板载红色状态灯共用），这是 S3 SuperMini 的固定设计。若你的板子是 **ESP32-C3 SuperMini**（注意：C3 版完全不同，见下），板载灯是 GPIO8 的蓝色单色 LED，代码和引脚都要改。

## 首次上电 / 配网

上电后如果 NVS 里没有凭据，固件会进入**配网模式**：

- 状态灯**青色慢闪**（单色 LED 为 1.6s 慢亮闪）
- 开热点 `AirMic-XXXXXX`（XXXXXX = MAC 后 6 位），打开 <http://192.168.4.1/> 填 Wi-Fi
- 也可以直接在串口发一行 `SSID:密码`，或 JSON `{"ssid":"..","pass":".."}`
- 已有凭据时，**开机 250ms 内按住 PTT** 可强制重新配网（深睡唤醒除外，固件会跳过该判定）
- 等待上限 5 分钟，超时退回旧凭据（没有旧凭据就离线待机）

详见 [../README.md](../README.md) 的「网络配置」一节。

## 引脚分配（`include/airmic_config.h`）

| 功能 | 默认 GPIO | 可改 |
|---|---|---|
| INMP441 `SCK` / BCLK | 4 | `PIN_I2S_BCLK` |
| INMP441 `WS` / LRCK | 5 | `PIN_I2S_WS` |
| INMP441 `SD` / DOUT | 6 | `PIN_I2S_DIN` |
| PTT 按键 | 2 | `PIN_PTT` |
| 单色状态灯（不用） | 7 | `PIN_LED` |
| WS2812 RGB（板载） | 48 | `PIN_WS2812` |

**避开这些脚**：GPIO0 / 3 / 45 / 46（strapping）、19 / 20（USB D-/D+，SuperMini 已接 USB-C）、26~32（Flash / PSRAM）、33~37（Octal PSRAM 板）。

## INMP441

| INMP441 | ESP32-S3 | 备注 |
|---|---|---|
| VDD | 3.3V | 供电范围 1.62~3.6V，**不要接 5V** |
| GND | GND | 共地 |
| SCK | GPIO4 | I2S 位时钟，由 ESP32 主设备输出 |
| WS | GPIO5 | 左右声道选择 / 帧时钟 |
| SD | GPIO6 | 麦克风数据输出 → ESP32 输入 |
| L/R | **GND** | 选择左声道（`AIRMIC_I2S_LEFT_CHANNEL=1`）|

INMP441 输出 24bit 二补码、MSB first，左对齐在一个 32bit slot 里，低 8bit 补零。固件按 `32bit slot / Philips I2S / ONLY_LEFT` 读取，再 `>>16` 取高 16bit 得到 S16LE PCM。

> 采集结果全 0 或全是噪声时，先确认 L/R 确实接了 GND；若接的是 VDD，把 `AIRMIC_I2S_LEFT_CHANNEL` 改成 `0` 切右声道。

建议在 VDD 与 GND 之间并一个 0.1µF 去耦电容，麦克风尽量远离 Wi-Fi 天线与电源开关噪声。

## PTT 按键

```
3V3 ──── [ 按键 ] ────┬──── GPIO2
                      └──── [ 10kΩ ] ──── GND   （外部下拉）
```

**按下 3.3V、松开 0V = 高电平有效**，对应 `AIRMIC_PTT_ACTIVE_LOW=0`（在
`include/airmic_config.h`），`PttButton` 用 `INPUT` 而非 `INPUT_PULLUP`。
外部下拉电阻必须有，否则 GPIO 悬空会乱触发；若用的是自带下拉的按键模块可省。
反过来若按键接 GND（按下为低电平），把宏改回 `1`，固件会自动开内部上拉、省掉外部电阻。

**行为**：按下立刻开始录音（不丢说话开头）；松开时按住时长 < 250ms 判为「取消」，发 `CANCEL` 丢弃整段；否则发 `END` 触发识别。长按讲话最长 50 秒，不会触发关机。

**关机手势**：轻点一下（<250ms 短按），500ms 内再按下 → 关机，松手后约 1.2s 进深睡；按 PTT 唤醒。详见下方「电源 / 电池 / 开关机」。

## 状态灯

方案 A（默认）：单色 LED + 限流电阻

```
GPIO7 ──── [ 330Ω ] ──── LED 阳极
LED 阴极 ─────────────── GND
```

高电平点亮（`AIRMIC_LED_ACTIVE_HIGH=1`）；若 LED 接在 3.3V 与 GPIO 之间（灌电流），改成 `0`。

方案 B：在 `include/secrets.h`（或 `include/airmic_config.h`）里设 `#define AIRMIC_LED_WS2812 1`，用板载 RGB（默认 GPIO48），颜色区分状态，无需外接元件。

### 灯效对照

| 状态 | 单色 LED | WS2812 |
|---|---|---|
| 上电 / 关机确认 | 200ms 快闪 | 蓝快闪 |
| 配网中（SoftAP 已开） | 1.6s 慢亮闪 | 青慢闪 |
| 连 Wi-Fi | 400ms 快闪 | 蓝快闪 |
| Wi-Fi 已连 / WS 未连 | 1s 慢闪 | 紫慢闪 |
| 待机（已连接） | 2s 心跳慢闪 | 绿心跳慢闪 |
| 录音中 | **常亮** | 红常亮 |
| 识别 / 上传中 | 200ms 快闪 | 黄快闪 |
| 短按取消 | 300ms 短闪 | 白短闪 |
| 错误 | 三短闪 + 长灭（1.2s 周期）| 红三短闪 |

所有灯效都基于 `millis()` 相位计算，不 `delay()`，不会拖慢音频采集与网络收发。

## 电源 / 电池 / 开关机

### 板载电池链路（SuperMini 背面有 `B+` / `B-`）

板子自带锂电充电，**不需要外置 TP4056、升压模块或隔离二极管**：

| 项目 | 实际情况 |
|---|---|
| 充电 | 板载 **TP4054**，USB-C 直接给 `B+` 上的单节锂电充电 |
| 充电电流 | 默认 100mA；短接背面 `BOOST` 焊盘变 300mA（103040 / 1500mAh 建议短接，约 6~7 小时充满） |
| 供电 | 电池 → `BAT60B` 肖特基 → 5V 线 → `ME6217C33` → 3V3，**无升压** |
| 保护 | 无电源开关、无过放保护、无反接保护、**无专用电池电压检测脚**（可复用 GPIO3 粗测，见下）|

`BOOST` 名字有误导性：它**只改充电电流，不升压**。`5V` 脚直连 USB VBUS 且无二极管，电池供电时那里只有约 3.5~3.9V，插 USB 时不要再从这个脚往外送电。蓝色充电 LED 属于充电 IC，代码管不了；没接电池时快闪是正常现象。

> ⚠️ **过放风险**：板上没有欠压保护，深睡也在耗电。请确认 103040 极耳的黄色胶带下是否带保护小板；长期存放建议拨动开关真断电。

### 电池电量检测（复用板载 `USB_IN` 分压，无需焊电阻）

官方原理图里 PR1/PR2 是 100kΩ/100kΩ，从 VBUS 分压到 GND，中点 `USB_IN` 接 **GPIO3**（ADC1_CH2）。电池供电时 VBUS = Vbat − BAT60B 压降，所以：

```
GPIO3 = (Vbat − Vf) / 2   →   Vbat ≈ GPIO3 × 2 + Vf
```

固件（`battery_monitor.cpp`）每 5s 在空闲时采 16 次平均（丢前 2 次，因 50kΩ 分压输出阻抗高、ADC 采样电容充电慢），用 `BATTERY_DIODE_DROP_MV = 250` 近似补偿 Vf，再按锂电静置电压曲线分段线性换算百分比。

| 状态 | GPIO3 | 页面 / 串口显示 |
|---|---|---|
| 插 USB 充电 | ≈2.5V（VBUS = 5V） | 「充电中」，**不报电量**（VBUS 恒定，测不到电池）|
| 电池供电 | ≈1.6~2.0V | 电压 mV / 百分比 / 高·中·低·极低 |
| 未接电池或浮空 | <1.2V 或 >2.75V | 「未知」，不触发任何动作 |

三个限制：

1. **只在空闲时采样**：录音 / 网页上传 / 按键期间负载电流变化，BAT60B 压降随之波动，忙时直接跳过采样。
2. **误差约 ±0.2V（≈20% 电量）**：Vf 随电流与温度变，ADC 与 100kΩ 电阻也有偏差。百分比只作档位参考；实测偏差可在 `secrets.h` 覆盖 `BATTERY_CALIBRATION`（如 `1.03f`）和 `BATTERY_DIODE_DROP_MV`。
3. **GPIO3 是 JTAG strapping 脚**：只用来读，不要接按键或传感器，上电时电平会影响启动模式。

`GET /api/state` 返回 `battery` 对象（`valid` / `usb` / `senseMv` / `mv` / `percent` / `level`），网页 meta 行每 10s 刷新；串口每 15s 打一行 `[BAT]`。电量检测**不参与**关机判定，低电强制深睡未启用。

> 需要精确到约 ±0.05V 时，另加 `B+ → 100k → GPIO1 → 100k → GND`（GPIO1 = ADC1_CH0，空闲），中点最大 2.1V 在 3.3V 安全范围，可再并 100nF 到地滤波；此时把 `PIN_BATTERY_SENSE` 改成 1 并去掉二极管压降补偿。

### 固件开关机（无需额外按键）

板上没有电源键，靠 **深睡 + PTT 唤醒** 实现。`PIN_PTT = GPIO2` 属于 RTC GPIO，且高电平有效、已有外部下拉，`esp_sleep_enable_ext0_wakeup(GPIO2, 1)` 直接可用，接线一点不用改。

| 动作 | 触发 | 说明 |
|---|---|---|
| 关机 | **轻点一下 + 500ms 内再按下** | 「轻点」指 <250ms 的短按（本来就会被 `CANCEL`）；第二击按下即进关机确认态，灯快闪，**松手后约 1.2s** 进深睡 |
| 关机取消 | 第二击按住超过 400ms | 判定为「其实想说话」，取消关机 |
| 自动关机 | 空闲 **5 分钟** | 录音 / 识别 / 网页上传 / 按键 / 断网期间都不计入空闲 |
| 开机 | 按一下 PTT | ext0 电平唤醒 |

**为什么不用「长按 5s 关机」**：PTT 是「按住即录音」，最长合法讲话 50 秒（`MAX_RECORD_MS`），任何基于「按住 N 秒」的判定都会砍断长句。所以关机只用「先轻点再按下」这种不会出现在正常讲话里的组合手势。

几个必须知道的行为：

1. **ext0 是电平唤醒、不是边沿**：关机流程必须等 PTT 松开（GPIO2 回低）再 `esp_deep_sleep_start()`，否则会被自己立刻唤醒。这就是关机后要等约 1.2s 的原因。
2. **唤醒等于重启**：Wi-Fi + WS 重连约 1~2 秒。唤醒那次按住的 PTT 在启动时已被 `button.begin()` 记为稳定按下，不会再产生 `Press` 事件，也不会被 `waitPttHold()` 误判成「强制配网」；**需松开、等灯变「已连接」再说话**。
3. **深睡不是真断电**：主要耗电来自板载 WS2812 与 LDO 静态，估约 1~2mA，1500mAh 大约 30~60 天（未实测）。要真 0 功耗，在电池正极与 `B+` 之间串一个拨动开关 / JST 插头；注意断开后插 USB 只供电、**不充电**。

相关常量都在 `include/airmic_config.h` 的「关机 / 深睡」段：`POWER_GESTURE_GAP_MS`、`POWER_HINT_MS`、`POWER_GESTURE_ABORT_MS`、`POWER_IDLE_MS`。

- 做成电池设备时注意 Wi-Fi 发射峰值电流（建议 ≥500mA 能力），并给 3.3V LDO 留足余量。
- 待机时固件开启 Wi-Fi modem sleep；按下 PTT 会临时关闭 sleep，降低 20ms 音频帧的上行抖动，松键后恢复。

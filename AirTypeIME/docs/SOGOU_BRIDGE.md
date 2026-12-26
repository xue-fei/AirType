# 发送音频数据给搜狗输入法（当前交付方案）

> 状态：**当前主线方案，也是唯一方案**。自研 TSF 文本服务 + 本地 sherpa ASR +
> 文本注入链路的源码、配置与工具已从仓库移除，需要查阅见 git 历史。

## 1. 链路

```text
[AirMic / ESP32-S3]  ──Wi-Fi / WebSocket v1 / 裸 PCM 16k16bit──┐
                                                              ▼
[tools/sogou_bridge.py]  ──PCM──>  CABLE Input (VB-Audio Virtual Cable 播放端)
        │                                      │
        └──右Ctrl长按(hold)──> 搜狗输入法语音输入 <── CABLE Output (录音端)
                                     │
                                     └──识别 + 上屏到当前输入框
```

PC 端**只做两件事**：把音频写进虚拟麦克风，把 PTT 按键翻译成搜狗语音输入的快捷键。
不做 ASR、不做文本注入、不注册输入法 DLL。

## 2. 为什么是虚拟麦克风

Windows 版搜狗输入法的语音输入只从**系统录音设备**读数据（状态栏右键 → 更多工具 →
语音输入，F2「点击说话」），没有对外接收音频的公开接口。要让网络音频进去，只有虚拟声卡
这一条正路：程序写 `CABLE Input`（播放端），搜狗读 `CABLE Output`（录音端），驱动内部
把两者环回。同类工具「无线麦 Win 版」用同样方式把蓝牙遥控器音频桥给搜狗语音输入，已验证可行。

> 也查到搜狗云端的流式识别端点 `srss.speech.sogou.com`，但那是逆向协议（AES-256-CBC +
> RSA-OAEP 握手 + Opus VOIP），非公开、随时可能变，且用户协议 7.3 禁止反向工程与干扰组件，
> **不作为交付方案**。

## 3. 依赖与本机现状

| 依赖 | 用途 | 本机检测 |
|---|---|---|
| Python 3.8+ | 跑 `sogou_bridge.py`，零第三方依赖 | ✅ 3.10（自检/启动脚本）/ 3.13（固件工具链） |
| 搜狗输入法 Windows 版（含语音组件） | 识别并上屏 | ✅ `SGTool` / `sogou_voice_assistant` 运行中 |
| VB-Audio Virtual Cable | 提供 CABLE Input / CABLE Output | ❌ 驱动包已下载，待管理员安装（UAC） |
| Inno Setup 6 + 中文语言包 | 编译安装包 | ✅ 6.7.3 + `ChineseSimplified.isl` |
| PlatformIO 6.2.0 / espressif32 6.13.0 | 编译固件 | ✅ 已装 |
| AirMic Node | 采集 + Wi-Fi 推流 | 固件已编译 `firmware.bin`，待插线刷机 |

`check_sogou_bridge.ps1` 会逐项检查并给结论。当前本机结论：只差 VB-CABLE 与搜狗侧设置；
端口 8765 空闲，旧 TSF 输入法未注册（不需要清理）。

## 4. 配置步骤（一次）

1. **装 VB-Audio Virtual Cable**：装完安装包后运行（会弹 UAC，点「是」）：
   ```powershell
   powershell -ExecutionPolicy Bypass -File "$env:ProgramFiles\AirType\tools\install_vbcable.ps1"
   ```
   脚本从官网下载 `VBCABLE_Driver_Pack43.zip`、解压并静默运行
   `VBCABLE_Setup_x64.exe -i -h`，装完重启一次。设备管理器/声音设置里应出现
   `CABLE Input`（播放）与 `CABLE Output`（录音）。
   安装向导最后也有同名可选项（默认不勾）。本机驱动包已预置在
   `.workbuddy\vbcable\`，也可直接右键 `VBCABLE_Setup_x64.exe` → 以管理员身份运行。
2. **搜狗语音输入**：状态栏右键 → 更多工具 → 语音输入 → 点「重新检测」；在语音设置里把
   麦克风选成 `CABLE Output (VB-Audio Virtual Cable)`。
3. **语音快捷键（默认就是右 Ctrl）**：搜狗语音输入的快捷键是**右 Ctrl 长按说话**，
   配置已按此设好：
   ```json
   "hotkey": "rctrl",
   "hotkey_mode": "hold"
   ```
   按下 PTT → 电脑右 Ctrl 按下；松开 PTT → 右 Ctrl 松开，语义与 AirMic 按键完全一致。
   搜狗侧不需额外改键（若曾改过，请恢复成右 Ctrl）。
   - 实现上用的是 `VK_RCONTROL (0xA3)` + `KEYEVENTF_EXTENDEDKEY`，**不会误发成左 Ctrl**；
     实测按下期间 `GetAsyncKeyState(0xA3)` 为真、`0xA2`（左 Ctrl）为假。
   - 若搜狗改成了别的键：用 `--hotkey` 指定（支持 `ctrl+shift+v`、`f2`、`vk113` 等）；
     `toggle` 模式则是 START/END 各短按一次，适合「点击说话(F2)」这类切换式入口。
4. **AirMic 指向 PC**：NVS 配置或编译期默认 `host` = PC 局域网 IP、`port` = 8765、`path` = `/ws`。
   桥接默认监听 `0.0.0.0`，防火墙放行 TCP 8765（仅可信局域网）。
5. **旧版残留**（若之前装过 TSF 版）：管理员运行 `installer/tools/uninstall_legacy_tsf.ps1 -Apply`
   反注册旧 DLL、清 CTF/TIP 项，避免输入法列表多余项和 8765 端口被抢。

## 5. 启动与验证

系统默认 `Restricted` 执行策略会禁掉 `.ps1`。**推荐双击** `installer\tools\start_bridge.cmd`
（或安装包创建在开始菜单的「启动 AirType 桥接」），它内部带 `-ExecutionPolicy Bypass`；
手工跑 `.ps1` 则在当前窗口先执行一次 `Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force`
（不改系统设置、不需管理员）。

```powershell
cd installer\tools
.\check_sogou_bridge.ps1                  # 环境自检（只读）
.\start_sogou_bridge.ps1 -DryRun          # 不碰声卡/按键，只验证协议
```

另开终端，用任一现有客户端伪装 AirMic 推流：

```powershell
.\simulate_voice.ps1 -DurationMs 300      # PowerShell，零依赖
python ..\..\tools\mock_airmic.py --duration-ms 300
```

预期回帧序列：

```text
[STATUS] {"state":"ready",...}
[STATUS] {"state":"recognizing",...}
[STATUS done] {"state":"done","message":"forwarded to Sogou voice input",...}
[TEXT]                              ← 空串占位，本方案不产出文本
```

正式启动：

```powershell
.\start_sogou_bridge.ps1
```

然后打开记事本、把输入法切到搜狗、光标点进正文，按住 AirMic PTT 说一句、松开，
文字应出现在光标处。

## 6. 配置项（`config/sogou_bridge.json`）

| 字段 | 默认 | 说明 |
|---|---|---|
| `bind` / `port` / `path` | `0.0.0.0` / `8765` / `/ws` | WebSocket 监听；固件目标地址要一致 |
| `device_keyword` | `CABLE Input` | 在 waveOut 播放设备名里模糊匹配；`--list-devices` 查看全部 |
| `hotkey` | `rctrl` | 按键名或组合：`rctrl`（右 Ctrl）、`lctrl`、`rshift`、`ralt`、`f2`、`ctrl+shift+v`、`vk113` |
| `hotkey_mode` | `hold` | `hold`（START 按下、END 松开，贴合 PTT）/ `toggle`（各短按一次） |
| `sample_rate` / `channels` / `bits_per_sample` | `16000` / `1` / `16` | 与 AirMic START 元数据一致 |
| `buffers` | `8` | waveOut 轮转缓冲数；全忙时短等 40ms，仍忙则丢帧并计数 |
| `tail_flush_ms` | `250` | END 后等在途缓冲播完，防尾音被截 |

命令行可覆盖：`--port`、`--bind`、`--hotkey`、`--hotkey-mode`、`--device-keyword`、
`--tail-flush-ms`、`--dry-run`、`--list-devices`。

## 7. 实现要点

- **协议不动**：仍用 v1 的 8 字节小端头帧；服务端回 `STATUS(ready/recognizing/done/cancelled)`
  与 `PONG`，固件状态机靠 `STATUS done` 回到 Idle，无需改一行固件代码。
- **TEXT 空串占位**：`mock_airmic.py` / `simulate_voice.ps1` 等客户端等 TEXT 才收尾，
  桥接不产出文本，故发空串；且刻意与 `STATUS done` 错开 20ms，否则两帧挤在同一 TCP 段里，
  客户端用 `select` 轮询会读不到第二帧、白等 15 秒超时。
- **右 Ctrl 长按说话**：`Hotkey` 在 `hold` 模式下把 START 映射为 `keybd_event(VK_RCONTROL, 按下)`、
  END 映射为松开；右 Ctrl/右 Alt/右 Shift 属于扩展键，发送时带 `KEYEVENTF_EXTENDEDKEY`
  和 `MapVirtualKey` 扫描码，避免低级键盘钩子把它认成左 Ctrl。连接异常断开时会强制松开，
  不会把右 Ctrl 卡在按下状态。
- **音频输出**：`ctypes` 调 `winmm` 的 `waveOut*`，以 16kHz/16bit/mono 打开虚拟播放设备，
  由 Windows 音频引擎重采样到设备格式（本机用 `ToDesk Virtual Audio` 虚拟声卡实测：
  打开、写 10×640 字节、`flush`、`close` 全部成功，无需自己重采样）。
- **尾音与取消**：END 先 `flush` 播完在途缓冲再松开快捷键；CANCEL 走 `waveOutReset` 丢弃在途。
- **单会话锁**：全局一把锁 + 唯一虚拟麦，同一时刻只允许一个 PTT 会话，
  第二个 START 直接回 `STATUS error(another PTT session is active)`。
- **端口冲突**：TSF 版输入法激活时占用 8765。切到本方案前先清理旧输入法，
  或用 `--port 8767` 并同步改 AirMic 配置。

## 8. 已知限制 / 风险

- 语音交给搜狗云端识别，**不再是本地离线**；按搜狗隐私政策，语音加密上传、识别后不留存，
  但政企/涉密场景需自行评估。
- VB-CABLE 是第三方驱动，安装需管理员并重启；驱动本身不在本安装包里。
- 默认 `hold` 依赖搜狗「右 Ctrl 长按说话」这一快捷键；若搜狗版本把语音键改成了别的键，
  需同步改 `hotkey`。`toggle` 模式依赖 F2 的「开始/结束」切换语义，不同版本可能不一致，
  首次配置务必用短句实测。
- 桥接服务不鉴权，`0.0.0.0` 只应在可信局域网使用；不要映射到公网。
- 音频写虚拟声卡经系统音频引擎，有几十毫秒缓冲延迟；PTT 松开后搜狗还要等云端收尾，
  体感延迟与本地 sherpa 流式方案不同，需上电实测。
- 没有文本回流：AirMic 串口不会再打印识别文字（只有 `[STATUS] done`），
  排障要看搜狗语音窗口或输入框内容。

## 9. 旧链路说明

自研 TSF / 本地 ASR 方案的 Rust 工程、C++ 外壳、旧配置与工具脚本已于 2026-12-26
从仓库移除，只保留在 git 历史中。不再提供工作区内的快速回退；如需查阅旧版安装脚本：
`git show <替换前提交>:AirTypeIME/installer/airtype.iss`。
老版本装过的 TSF DLL 若仍注册在 CTF/TIP（会抢 8765 端口），用
`installer/tools/uninstall_legacy_tsf.ps1 -Apply` 清理。

## 10. 本机验证记录（2026-12-26）

| 项目 | 结果 |
|---|---|
| `sogou_bridge.py --dry-run` + `mock_airmic.py` | ready → recognizing → done → TEXT，360ms 干净收尾 |
| CANCEL 路径 | recognizing → cancelled，411ms 收尾 |
| `simulate_voice.ps1 -DurationMs 300` | done 84ms、TEXT 87ms，总耗时 88ms |
| `VirtualMic` 真实 waveOut（ToDesk 虚拟声卡） | 打开/写 6400 字节/flush/close 全部成功，丢弃 0 |
| 右 Ctrl 按下/松开与左右区分 | 按下时 `0xA3=True`、`0xA2=False`，松开后全为假 |
| 端到端（真实声卡 + 右 Ctrl + 600ms PTT） | 右 Ctrl 持续约 0.56s，写 19200 字节、丢弃 0，done/TEXT 正常 |
| `check_sogou_bridge.ps1` | Python、脚本、搜狗进程、端口、旧 TSF 均正常；仅 VB-CABLE 缺失 |
| Inno Setup 安装包编译 | ✅ 已装 6.7.3 + 官方中文语言包，产出 `installer/dist/AirType-Bridge-Setup-0.3.0-x64.exe`（2 MB，未签名） |
| 固件编译 `pio run -e supermini` | ✅ SUCCESS，`firmware.bin` 915 KB（espressif32 6.13.0 / Arduino-ESP32 2.0.17） |
| 固件刷机 | ⏳ 本机只枚举到 COM1，ESP32-S3 SuperMini 尚未接入；插上后跑 `AirMicNode/tools/flash.ps1` |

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
| .NET Framework 4.8 | 跑 `AirType.exe`，系统自带 | ✅ 4.8.10008 |
| 搜狗输入法 Windows 版（含语音组件） | 识别并上屏 | ✅ `SGTool` / `sogou_voice_assistant` 运行中 |
| VB-Audio Virtual Cable | 提供 CABLE Input / CABLE Output | ✅ 已装（`CABLE Input` / `CABLE Output` 均在） |
| Inno Setup 6 + 中文语言包 | 编译安装包 | ✅ 6.7.3 + `ChineseSimplified.isl` |
| .NET SDK | 编译 `AirType.exe` | ✅ 9.0.321（`dotnet build` 可编 net48） |
| PlatformIO 6.2.0 / espressif32 6.13.0 | 编译固件 | ✅ 已装 |
| AirMic Node | 采集 + Wi-Fi 推流 | ✅ 固件已刷入并联网（`192.168.2.197`） |

程序窗口里的「环境自检」会逐项检查并给结论：虚拟麦是否找到、桥接是否在跑、
AirMic 是否已连、设备网页是否可达、是否处于 dry-run。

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

0.4.0 起**双击 `AirType.exe` 即可**（开始菜单「AirType 语音输入桥接」），
不再需要 Python，也不会被 PowerShell 执行策略拦。窗口打开即开始监听 8765。

协议自检用 `--dry-run` 起测试实例（不写虚拟麦、不注入按键），8765 被正式实例占用时换 8767：

```powershell
.\AirType.exe --port 8767 --dry-run
```

另开终端，用任一客户端伪装 AirMic 推流：

```powershell
.\simulate_voice.ps1 -DurationMs 300 -Port 8767   # PowerShell，零依赖
python tools\mock_airmic.py --duration-ms 300 --port 8767
```

预期回帧序列：

```text
[STATUS] {"state":"ready",...}
[STATUS] {"state":"recognizing",...}
[STATUS done] {"state":"done","message":"forwarded to Sogou voice input",...}
[TEXT]                              ← 空串占位，本方案不产出文本
```

正式启动就是双击快捷方式。窗口里应看到「链路状态」页 `Wi-Fi / WebSocket` 为「已连接 /ws」，
按住 PTT 时 `虚拟麦 CABLE Input` 与 `搜狗语音输入（右 Ctrl）` 两行变绿。

然后打开记事本、把输入法切到搜狗、光标点进正文，按住 AirMic PTT 说一句、松开，
文字应出现在光标处。

**关闭窗口 = 停止桥接并退出**：会断开 WS、关闭虚拟麦、强制松开右 Ctrl，不会留下悬挂按键。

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

`AirType.exe` 与旧 Python 桥接**读同一份 `sogou_bridge.json`、认同一组命令行参数**，
两边行为一致，可以交替使用做对照。`AirType.exe` 额外支持 `--config <路径>`。

## 7. 实现要点

- **单 exe**：0.4.0 起桥接本体是 `AirTypeApp`（.NET Framework 4.8 WinForms）。
  WebSocket 用 `TcpListener` + 手写 RFC6455 握手/掩码/分片，**不用 `HttpListener`**
  （绑 `0.0.0.0:8765` 需要 `netsh` URL ACL 管理员权限）。
- **waveOut 移植**：`[DllImport("winmm.dll")]` 调 `waveOut*`，8 个缓冲轮转；
  `WAVEHDR` 用 `GCHandle` 固定、PCM 数据用 `AllocHGlobal` 分配，避免 GC 移动后
  回调写到野地址（这是 C# 移植最容易踩的坑）。
- **右 Ctrl**：`[DllImport("user32.dll")]` 的 `keybd_event` / `MapVirtualKeyW`，
  左右 Ctrl 的扫描码规则与 Python 版一致。
- **状态界面**：`MainForm` 直接读进程内内存快照（`BridgeCore.GetSnapshot()`），
  500ms 刷新；设备数据每 3s 由 `DeviceStatePoller` 拉 `/api/state`。
  因为都在同一进程，不需要额外起状态 HTTP 服务，也没有跨域问题。
- **关闭即停**：`OnFormClosing` 无条件 `Dispose()` → `Stop()` → `ForceRelease()`，
  不会出现「关窗口但桥接还在跑」或「右 Ctrl 卡住」。
- **协议不动**：仍用 v1 的 8 字节小端头帧；服务端回 `STATUS(ready/recognizing/done/cancelled)`
  与 `PONG`，固件状态机靠 `STATUS done` 回到 Idle，无需改一行固件代码。
- **TEXT 空串占位**：`mock_airmic.py` / `simulate_voice.ps1` 等客户端等 TEXT 才收尾，
  桥接不产出文本，故发空串；且刻意与 `STATUS done` 错开 20ms，否则两帧挤在同一 TCP 段里，
  客户端用 `select` 轮询会读不到第二帧、白等 15 秒超时。
- **右 Ctrl 长按说话**：`hold` 模式下 START 映射为 `keybd_event(VK_RCONTROL, 按下)`、
  END 映射为松开；右 Ctrl/右 Alt/右 Shift 属于扩展键，发送时带 `KEYEVENTF_EXTENDEDKEY`
  和 `MapVirtualKey` 扫描码，避免低级键盘钩子把它认成左 Ctrl。连接异常断开时会强制松开，
  不会把右 Ctrl 卡在按下状态。
- **音频输出**：以 16kHz/16bit/mono 打开虚拟播放设备，由 Windows 音频引擎重采样到设备格式，
  不需要自己重采样（本机 CABLE 实测：打开、写 640 字节帧、`flush`、`close` 全部成功）。
- **尾音与取消**：END 先 `flush` 播完在途缓冲再松开快捷键；CANCEL 走 `waveOutReset` 丢弃在途。
- **单会话锁**：全局一把锁 + 唯一虚拟麦，同一时刻只允许一个 PTT 会话，
  第二个 START 直接回 `STATUS error(another PTT session is active)`。
- **端口冲突**：8765 被旧 TSF 输入法或另一个桥接实例占用时绑定失败；
  窗口仍能正常打开，顶部显示「桥接已停止」、日志框写明原因。
  用 `--port 8767` 并同步改 AirMic 配置。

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

## 10. 本机验证记录

### 10.1 0.4.0（2026-12-26 晚，单 exe 形态）

| 项目 | 结果 |
|---|---|
| 编译 `dotnet build AirTypeApp -c Release` | 0 警告 0 错误，产物 41 KB |
| exe 版本信息 | 文件版本 `0.4.0.0`、产品版本 `0.4.0`、`FileDescription=AirType 语音输入桥接` |
| 窗口标题 | `AirType 语音输入桥接 v0.4.0`（读程序集版本，不写死） |
| 窗口几何 | 窗口 460×505、客户区 444×466；最低顶层控件底边 y=450，底部留 16px，无裁切 |
| Tab 三页 | 链路状态 13 个控件 / 电池电量 6 个 / 会话与配置 15 个，三页越界控件均为 0 |
| Tab 页头宽度 | 按文本自适应，实测第 1 页 x∈4..61、第 2 页 x∈62..121（各约 58-60 px），**不是三等分**；点 x=5 / 63 / 123 分别选中第 1 / 2 / 3 页 |
| 关闭语义 | 发 `WM_CLOSE` 后 0.3s 窗口消失、进程退出；8765 只剩 `TIME_WAIT`，`LISTENING` 已撤 |
| `--dry-run` 协议自检 | `--port 8767 --dry-run` + `simulate_voice.ps1 -Port 8767 -DurationMs 300`：ready 82ms → recognizing 88ms → done 90ms → TEXT 92ms，总 94ms |
| CANCEL 路径 | ready 80ms → recognizing 87ms → cancelled 88ms，总 90ms |
| 设备自动重连 | 关掉桥接后 ESP32 掉线；重启桥接 6s 内重连 `ESTABLISHED`，远端端口 64353 → 64428（确属重新连接而非复用） |
| 设备端 `/api/state` | `started=true`、`ws=true`、`state=idle`、`freeHeap≈253KB`、`battery.usb=true` / `level=充电中` |
| 安装包编译 | `AirType-Bridge-Setup-0.4.0-x64.exe`，2,083 KB，`ProductVersion=0.4.0`，未签名 |
| 版本一致性护栏 | 故意把 iss 的 `MyAppVersion` 改成 0.4.1 再跑 `build_inno.ps1`，`exit=1` 并报「版本不一致：airtype.iss 期望 0.4.1，但 AirType.exe 文件版本是 0.4.0.0」；还原后正常出包 |

### 10.2 沿用的 0.3.0 结论（对应代码路径未改，本次未重测）

| 项目 | 结果 |
|---|---|
| `VirtualMic` 真实 waveOut（ToDesk 虚拟声卡） | 打开 / 写 6400 字节 / flush / close 全部成功，丢弃 0 |
| 右 Ctrl 按下 / 松开与左右区分 | 按下时 `0xA3=True`、`0xA2=False`，松开后全为假 |
| 端到端（真实声卡 + 右 Ctrl + 600ms PTT） | 右 Ctrl 持续约 0.56s，写 19200 字节、丢弃 0 |
| 固件 `pio run -e supermini` | SUCCESS，`firmware.bin` 915 KB（espressif32 6.13.0 / Arduino-ESP32 2.0.17） |

### 10.3 实测踩到的两个坑

1. **不要用 `TCM_GETITEMRECT` 跨进程量 Tab 页**。它是「`SendMessage` + 指针参数」，指针指向调用方进程的
   地址空间，comctl32 在对方进程里解引用必然访问冲突——实测直接把 `AirType.exe` 崩在
   `comctl32.dll`，异常码 `0xc000041d`（`AccessViolationException` at `CallWindowProc`）。
   量界面几何只用 `GetWindowRect` / `GetClientRect` / `EnumChildWindows` 这类**无指针参数**的消息；
   确实需要 `TCM_*` 时，先 `VirtualAllocEx` 在目标进程里分配缓冲再读回来。
   另外 64 位下用 Python `ctypes` 调 Win32 必须显式写 `argtypes`，否则句柄和指针会被按 32 位 int 截断。
2. **`CheckExeVersion` 只在安装时跑**。`AfterInstall` 是安装期钩子，编译阶段不会触发，
   拿它当「编译期断言」是错的。所以版本一致性改由 `build_inno.ps1` 在调 ISCC 之前显式比对三处
   （`airtype.iss` / `AirTypeApp.csproj` / exe 文件版本），不一致直接 `exit 1`；
   `airtype.iss` 里那段只是防止有人绕过脚本直接编译的第二道保险。

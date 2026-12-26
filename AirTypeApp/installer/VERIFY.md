# AirType 安装后自检（无需硬件）

0.4.0 起桥接本体是单个 `AirType.exe`，不需要 Python，也不需要放开 PowerShell 执行策略。

```
模拟音频 → WebSocket(8765) → AirType.exe → CABLE Input → CABLE Output
                                  │                        │
                                  └─右 Ctrl─> 搜狗输入法语音输入 ┘ → 输入框
```

## 一、界面自检

双击开始菜单「AirType 语音输入桥接」（或安装目录下的 `AirType.exe`）。窗口打开即开始监听 8765，
顶部状态灯会显示：

| 顶部文字 | 含义 |
|---|---|
| 正常 · 可以说话 | 桥接在跑、设备已连、设备网页可达、WS 已就绪 |
| 设备未就绪 | 桥接在跑但设备还没连上（检查固件里的 host 是否为这台 PC 的 IP） |
| 等待 AirMic 连接 | 8765 在监听，但还没有任何设备连进来 |
| 桥接已停止 | 端口绑定失败（8765 被占用），日志框里会写明原因 |

点「环境自检」按钮会弹一张清单，逐项给出结论：

```
虚拟麦 CABLE Input：已安装 / 未找到
播放设备数：N  [设备全名列表]
桥接服务：运行中 ws://0.0.0.0:8765/ws
AirMic 连接：已连接 / 未连接
设备网页：可达 /api/state / 不可达（可能在深睡）
dry-run：是 / 否
```

**CABLE Input / Output 缺失**时，一键装驱动（会弹 UAC，点「是」）：

```powershell
powershell -ExecutionPolicy Bypass -File "$env:ProgramFiles\AirType\tools\install_vbcable.ps1"
```

脚本只从 VB-Audio 官网下载驱动包并提权安装，不改动其它系统组件。装完**重启一次**。

## 二、搜狗侧设置（一次）

1. 状态栏右键 → 更多工具 → 语音输入 → 「重新检测」。
2. 语音设置里把麦克风选为 `CABLE Output (VB-Audio Virtual Cable)`。
3. 语音快捷键默认就是**右 Ctrl 长按说话**，配置已按此设好，无需改键：
   ```json
   "hotkey": "rctrl",
   "hotkey_mode": "hold"
   ```
   按下 PTT = 电脑右 Ctrl 按下，松开 PTT = 右 Ctrl 松开。
   若曾在搜狗里把语音快捷键改成别的键，请恢复成右 Ctrl，或同步改 `hotkey`
   （如 `f2` + `hotkey_mode = "toggle"` 对应「点击说话」）。

## 三、协议自检（不碰声卡与按键）

用 `--dry-run` 起一个测试实例：不写虚拟麦、不注入按键，只验证 WebSocket 与 v1 帧协议。
**8765 已被正式实例占用时，换 8767**：

```powershell
& "$env:ProgramFiles\AirType\AirType.exe" --port 8767 --dry-run
```

另开一个 PowerShell 推一段模拟音频：

```powershell
& "$env:ProgramFiles\AirType\tools\simulate_voice.ps1" -DurationMs 300 -Port 8767
```

预期窗口日志（或 `simulate_voice.ps1` 的输出）：

```
连接 ws://127.0.0.1:8767/ws ...
已连接。
START  device=airmic-mock-ps  codec=pcm_s16le  16000Hz/16bit/mono
AUDIO  15 帧 / 4800 samples
END
[STATUS 82ms] {"state":"ready","text":"","message":""}
[STATUS 88ms] {"state":"recognizing","text":"","message":""}
[STATUS done 90ms] {"state":"done","text":"","message":"forwarded to Sogou voice input"}
[TEXT 92ms]
首字=n/a  总耗时=94ms
验证完成：帧已被桥接程序接收。本方案不产出文本，识别与上屏由搜狗输入法完成。
```

`[TEXT]` 为空是**故意的**：桥接不产出文本，空串只用于让旧客户端正常收尾。
`dry-run` 下不会写虚拟声卡、不会模拟按键。

测完直接关掉那个窗口（关闭即停桥接，不影响正式实例）。

## 四、正式启动

正式实例就是开始菜单那个快捷方式，双击即可。窗口里应看到：

- 「链路状态」页：`AirMic 设备` 为在线、`Wi-Fi / WebSocket` 为「已连接 /ws」
- 「电池电量」页：插着 USB 时显示「充电中，无法测电池百分比」；拔掉 USB 后才有百分比
- 「会话与配置」页：`监听地址` 为 `ws://0.0.0.0:8765/ws`、`快捷键` 为 `rctrl(hold)`

按住 PTT 说话时，「链路状态」页的 `虚拟麦 CABLE Input` 与 `搜狗语音输入（右 Ctrl）`
两行会实时变成绿色「写入中」/「rctrl 按下」。

命令行参数（可选，一般不需要）：

```
AirType.exe --port 8767          换端口（需同步改 AirMic 的 host）
AirType.exe --dry-run            不写声卡、不注入按键
AirType.exe --list-devices       列出 waveOut 播放设备全名
AirType.exe --config <路径>      指定配置文件
AirType.exe --device-keyword "CABLE Input"   改虚拟麦匹配关键词
```

## 五、真实上屏

1. 打开记事本，把输入法切到**搜狗输入法**，光标点进正文。
2. 按住 AirMic PTT 说一句普通话，松开。
3. 文字出现在光标处即整条链路打通。窗口「会话与配置」页的 `本次音频帧` 会跳到几十帧，
   `写入丢弃` 应接近 0；设备串口会打印 `[STATUS] done`，不会再打印识别文字（识别由搜狗完成）。

## 常见问题

- **8765 没在听 / 绑定失败**：窗口会打开但顶部显示「桥接已停止」，日志框写明原因。
  用 `netstat -ano | findstr 8765` 看占用；旧 TSF 输入法残留用
  `uninstall_legacy_tsf.ps1` 清理（默认只报告，确认后加 `-Apply`，需管理员）。
- **AirMic 连不上**：`config\sogou_bridge.json` 的 `bind` 默认 `0.0.0.0`，
  防火墙放行 TCP 8765；AirMic 的 `host` 要填 PC 的局域网 IP。
- **能收到帧但不出字**：先单独验证搜狗语音快捷键能否开始/结束录音，
  再确认麦克风选的是 `CABLE Output`；`--list-devices` 可看播放设备全名。
- **尾音被截**：调大 `tail_flush_ms`（默认 250ms）。
- **音频断续**：「会话与配置」页的 `写入丢弃` 若在涨，调大 `buffers` 或检查 CPU 占用。
- **想验证取消不落字**：`& "...\tools\simulate_voice.ps1" -Cancel`。
- **想用真实录音验证**：`& "...\tools\simulate_voice.ps1" -Wav .\test.wav`，
  WAV 必须是 16kHz / 16bit / 单声道。
- **关掉窗口后设备连不上**：这是设计行为——关闭窗口即停止桥接。重新双击快捷方式即可。

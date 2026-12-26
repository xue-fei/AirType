# AirType 安装后自检（无需硬件）

新链路：

```
模拟音频 → WebSocket(8765) → sogou_bridge.py → CABLE Input → CABLE Output
                                    │                          │
                                    └─语音快捷键─> 搜狗输入法语音输入 ┘ → 输入框
```

## 一、环境自检

```powershell
& "$env:ProgramFiles\AirType\tools\check_sogou_bridge.ps1"
```

只读检查 Python、桥接脚本、CABLE Input/Output、搜狗进程、8765 端口、旧 TSF 残留。
`CABLE Input` 与 `CABLE Output` 缺失时，一键装驱动（会弹 UAC，点「是」）：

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

```powershell
& "$env:ProgramFiles\AirType\tools\start_sogou_bridge.ps1" -DryRun
```

另开一个 PowerShell：

```powershell
& "$env:ProgramFiles\AirType\tools\simulate_voice.ps1" -DurationMs 300
```

预期输出：

```
连接 ws://127.0.0.1:8765/ws ...
已连接。
START  ...
AUDIO  15 帧 / 4800 samples
END
[STATUS] {"state": "ready", ...}
[STATUS] {"state": "recognizing", ...}
[STATUS done] {"state": "done", "message": "forwarded to Sogou voice input", ...}
[TEXT]
验证完成：音频已转交搜狗语音输入，查看输入框是否落字。
```

`[TEXT]` 为空是**故意的**：桥接不产出文本，空串只用于让旧客户端正常收尾。
`dry-run` 下不会写虚拟声卡、不会模拟按键。

## 四、正式启动

关掉 dry-run 窗口（Ctrl+C）。**推荐直接双击**开始菜单「启动 AirType 桥接」或
`%ProgramFiles%\AirType\tools\start_bridge.cmd`（内部已带 `-ExecutionPolicy Bypass`）。

若手工在 PowerShell 里执行 `.ps1` 报「running scripts is disabled」，先只给当前窗口
临时放行（不改系统设置、不需管理员），再启动：

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
& "$env:ProgramFiles\AirType\tools\start_sogou_bridge.ps1"
```

日志应出现：

```
[bridge] C:\...\python.exe C:\...\sogou_bridge.py --config C:\...\sogou_bridge.json
[17:19:01] 桥接服务已启动 ws://0.0.0.0:8765/ws
[17:19:01] 虚拟麦关键词=CABLE Input  快捷键=rctrl(hold)  dry-run=False
[17:19:04] AirMic 已连接 192.168.x.x:xxxxx
[17:19:04] PTT 开始 device=... 设备=CABLE Input (VB-Audio Virtual Cable) 快捷键=rctrl(hold)
[17:19:06] PTT 结束 frames=95 bytes=60800 丢弃=0
```

## 五、真实上屏

1. 打开记事本，把输入法切到**搜狗输入法**，光标点进正文。
2. 按住 AirMic PTT 说一句普通话，松开。
3. 文字出现在光标处即整条链路打通；AirMic 串口会打印 `[STATUS] done`，
   不会再打印识别文字（识别由搜狗完成）。

## 常见问题

- **8765 没在听 / 绑定失败**：桥接没启动，或旧 TSF 输入法还占着端口。
  用 `netstat -ano | findstr 8765` 看占用；清理脚本
  `uninstall_legacy_tsf.ps1` 默认只报告，确认后加 `-Apply`（需管理员）。
- **AirMic 连不上**：`config\sogou_bridge.json` 的 `bind` 默认 `0.0.0.0`，
  防火墙放行 TCP 8765；AirMic 的 `host` 要填 PC 的局域网 IP。
- **能收到帧但不出字**：先单独验证搜狗语音快捷键能否开始/结束录音，
  再确认麦克风选的是 `CABLE Output`；`--list-devices` 可看播放设备全名。
- **尾音被截**：调大 `tail_flush_ms`（默认 250ms）。
- **音频断续**：看桥接日志里的 `丢弃=N`；调大 `buffers` 或检查 CPU 占用。
- **想验证取消不落字**：`& "...\simulate_voice.ps1" -Cancel`。
- **想用真实录音验证**：`& "...\simulate_voice.ps1" -Wav .\test.wav`，
  WAV 必须是 16kHz / 16bit / 单声道。

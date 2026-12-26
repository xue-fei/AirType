# AirMic Node ↔ PC 端桥接 帧协议 v1

> 固定 **裸 PCM / 16kHz / 16bit / 单声道 / S16LE**，20ms / 320 samples / 640 字节一帧。
> 当前服务端是 `AirType.exe`（0.4.0 起，.NET Framework 4.8 单 exe）：不做 ASR、不做文本注入，
> 只把 PCM 写进虚拟声卡 `CABLE Input` 并按下/松开右 Ctrl 触发搜狗语音输入。
> 仓库里 `tools/sogou_bridge.py` 是等价的旧 Python 实现，仅作对照，不再投放。

## 传输层

- WebSocket，端点 `ws://<host>:<port>/ws`，默认端口 `8765`，服务端 bind `0.0.0.0`。
- **业务帧一律为 binary 帧**；文本帧 v1 忽略。
- TCP 已保证有序不丢包；`seq` 只用于诊断，不做重传。
- 每 5 秒客户端发一次 `PING`，服务端回 `PONG`。

## 帧头（8 字节，全部 Little Endian）

| 偏移 | 长度 | 字段 | 说明 |
|---|---|---|---|
| 0 | 1 | `magic` | 固定 `0xA1` |
| 1 | 1 | `version` | 固定 `0x01` |
| 2 | 1 | `kind` | 帧类型，见下表 |
| 3 | 1 | `flags` | 位标志，v1 固定 `0` |
| 4 | 2 | `seq` | u16，**连接内全局连续递增**，允许回绕；不按 PTT 段重置 |
| 6 | 2 | `payload_len` | u16，payload 字节数 |
| 8.. | n | `payload` | 依 `kind` 解释 |

单个 binary 帧总长 ≤ 8 + 4096 字节。

## 客户端 → 服务端（AirMic Node）

| kind | 名称 | payload | 说明 |
|---|---|---|---|
| `0x01` | `START` | UTF-8 JSON | 按下 PTT，开启一次语音段 |
| `0x02` | `AUDIO` | 裸 PCM S16LE | 长度为偶数，建议 640 字节一帧 |
| `0x03` | `END` | 空 | 松开 PTT |
| `0x04` | `CANCEL` | 空 | 短按 `<250ms` 取消 |
| `0x05` | `PING` | 空 | 心跳 |
| `0x06` | `PONG` | 空 | 心跳响应 |

`START` payload 示例：

```json
{
  "device": "airmic-01",
  "codec": "pcm_s16le",
  "sample_rate": 16000,
  "channels": 1,
  "bits_per_sample": 16
}
```

`codec` 只支持 `pcm_s16le`；`sample_rate` 必须为 16000，否则服务端回 `STATUS(error)`。

## 服务端 → 客户端

| kind | 名称 | payload | 说明 |
|---|---|---|---|
| `0x81` | `STATUS` | UTF-8 JSON | 状态与错误：`{"state":..,"text":..,"message":..}` |
| `0x82` | `TEXT` | UTF-8 | **空串占位**，仅为兼容 v1 客户端收尾 |
| `0x06` | `PONG` | 空 | 心跳响应 |

`state` 取值：`ready` / `recognizing` / `done` / `cancelled` / `error`。
固件解析 `STATUS` 只读 `state`；识别文字由搜狗直接上屏，不回流到设备。

## 一次 PTT 的完整时序

```
AirMic Node                       sogou_bridge.py                 搜狗语音输入
    |--- START(seq=N, meta) ------->| 打开 CABLE Input + 右 Ctrl 按下 ----> 开始收音
    |<-- STATUS(recognizing) -------|
    |--- AUDIO(seq=N+1, 640B) ----->| 写 waveOut 缓冲 ---> CABLE Output ---> 读取
    |            ...                |
    |--- END(seq=N+k) ------------->| 先 flush 在途尾音，再松开右 Ctrl ---> 结束并识别
    |<-- STATUS(done) --------------|
    |<-- TEXT(空串) ----------------|
```

`STATUS(done)` 与 `TEXT` 之间错开 20ms，避免旧客户端用 `select` 轮询时漏读第二帧。
`CANCEL` 走 `waveOutReset` 丢弃缓冲并松开快捷键，回 `STATUS(cancelled)`。

## 约束与容错

- `START` 中 `codec` / `sample_rate` 不符：回 `STATUS(error)`，不开始录音。
- 同一时刻只允许一个 PTT 会话；第二个 `START` 回 `STATUS(error)`。
- `AUDIO` 帧头非法（`magic` / `version` / `payload_len` 不符）：回 `STATUS(error)` 并丢弃该帧。
- 未 `START` 就收到 `AUDIO` / `END`：忽略，不写声卡。
- 连接断开且未收到 `END`：**强制松开右 Ctrl**、清空缓冲，避免快捷键卡住。
- 松键前固件先 `drainAudio()` 发完在途 `AUDIO`，服务端 `END` 后先 `flush` 尾音再松键，
  两端共同保证不截尾音。

## 历史

旧 daemon 的 `partial`（流式实时上屏）、`timings`（ASR/注入耗时）、文本注入与本地
sherpa-onnx 引擎相关章节已随旧链路移除；需要查阅见 git 历史。

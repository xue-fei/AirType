#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""AirType → 搜狗输入法 音频桥接（Windows，零第三方依赖）。

现在的交付链路：

    [AirMic / ESP32-S3] --Wi-Fi WebSocket v1 帧-->
    [sogou_bridge.py] --PCM--> [CABLE Input (VB-Audio Virtual Cable)]
                    --按键--> [搜狗输入法语音输入] --识别/上屏--> 当前输入框

本程序**不做 ASR、不做文本注入**：只把 AirMic 送来的裸 PCM 写进虚拟声卡的
播放端（CABLE Input），搜狗语音输入把麦克风设成 CABLE Output 后就能读到；
同时把 PTT 的 START/END 映射成搜狗语音输入的快捷键（默认「右 Ctrl 长按说话」：
按下 PTT = 右 Ctrl 按下，松开 PTT = 右 Ctrl 松开）。

协议保持 v1 兼容（8 字节小端头 + STATUS/TEXT 回帧），固件不用改：
  START  -> 打开虚拟麦 + 触发语音快捷键 + STATUS(recognizing)
  AUDIO  -> 写 PCM
  END    -> 播完在途缓冲 + 松开快捷键 + STATUS(done) + TEXT(空串占位)
  CANCEL -> 丢弃在途缓冲 + 松开快捷键 + STATUS(cancelled)
  PING   -> PONG

用法：
    python tools/sogou_bridge.py --list-devices
    python tools/sogou_bridge.py --dry-run                # 无声卡、无按键，只验证协议
    python tools/sogou_bridge.py                          # 正式桥接（右 Ctrl 长按说话）
    python tools/sogou_bridge.py --hotkey f2 --hotkey-mode toggle   # 改用 F2 点击说话
"""

import argparse
import base64
import ctypes
import hashlib
import json
import os
import socket
import struct
import sys
import threading
import time
from ctypes import wintypes

try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

# ---------------------------------------------------------------- 帧协议 v1
MAGIC = 0xA1
VERSION = 0x01

K_START = 0x01
K_AUDIO = 0x02
K_END = 0x03
K_CANCEL = 0x04
K_PING = 0x05
K_PONG = 0x06
K_STATUS = 0x81
K_TEXT = 0x82

WS_GUID = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"


def make_frame(kind, seq=0, payload=b""):
    return struct.pack("<BBBBHH", MAGIC, VERSION, kind, 0, seq & 0xFFFF, len(payload)) + payload


def parse_frame(data):
    """返回 (kind, seq, payload)；非法帧返回 (None, 0, b'')。"""
    if len(data) < 8:
        return None, 0, b""
    magic, version, kind, _flags, seq, length = struct.unpack("<BBBBHH", data[:8])
    if magic != MAGIC or version != VERSION or length != len(data) - 8:
        return None, 0, b""
    return kind, seq, data[8:]


# ---------------------------------------------------------- 最小 WebSocket 服务端
class WsConnection:
    """极简 RFC6455 服务端：binary/text/close/ping/pong，客户端帧必须带掩码。"""

    def __init__(self, sock, timeout=30.0):
        self.sock = sock
        self.buf = b""
        self.sock.settimeout(timeout)
        self.send_lock = threading.Lock()

    @staticmethod
    def _accept_key(key):
        return base64.b64encode(hashlib.sha1((key + WS_GUID).encode("ascii")).digest()).decode("ascii")

    def handshake(self, expected_path):
        while b"\r\n\r\n" not in self.buf:
            chunk = self.sock.recv(4096)
            if not chunk:
                raise RuntimeError("握手期间连接关闭")
            self.buf += chunk
        head, _, rest = self.buf.partition(b"\r\n\r\n")
        self.buf = rest
        lines = head.decode("latin1").split("\r\n")
        parts = lines[0].split()
        path = parts[1] if len(parts) > 1 else ""
        key = ""
        for line in lines[1:]:
            if line.lower().startswith("sec-websocket-key:"):
                key = line.split(":", 1)[1].strip()
        if path != expected_path or not key:
            self.sock.sendall(b"HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\n\r\n")
            raise RuntimeError("非法握手 path=%r key=%r" % (path, key))
        resp = (
            "HTTP/1.1 101 Switching Protocols\r\n"
            "Upgrade: websocket\r\n"
            "Connection: Upgrade\r\n"
            "Sec-WebSocket-Accept: %s\r\n\r\n" % self._accept_key(key)
        )
        self.sock.sendall(resp.encode("ascii"))

    def _read_exact(self, n):
        while len(self.buf) < n:
            chunk = self.sock.recv(4096)
            if not chunk:
                raise EOFError("连接已关闭")
            self.buf += chunk
        out, self.buf = self.buf[:n], self.buf[n:]
        return out

    def recv_frame(self):
        """返回 (opcode, payload)。自动解客户端掩码、合并分片。"""
        pending_opcode = None
        pending = bytearray()
        while True:
            b1, b2 = self._read_exact(2)
            fin = bool(b1 & 0x80)
            opcode = b1 & 0x0F
            n = b2 & 0x7F
            if n == 126:
                n = struct.unpack("!H", self._read_exact(2))[0]
            elif n == 127:
                n = struct.unpack("!Q", self._read_exact(8))[0]
            mask = self._read_exact(4) if b2 & 0x80 else None
            payload = self._read_exact(n)
            if mask:
                payload = bytes(b ^ mask[i % 4] for i, b in enumerate(payload))
            if opcode in (0x9, 0x8, 0xA):
                return opcode, payload
            if opcode != 0x0 and pending_opcode is not None:
                raise RuntimeError("嵌套分片")
            if pending_opcode is None:
                pending_opcode = opcode
            pending.extend(payload)
            if fin:
                return pending_opcode, bytes(pending)

    def _send_raw(self, opcode, payload=b""):
        n = len(payload)
        if n < 126:
            head = struct.pack("!BB", 0x80 | opcode, n)
        elif n < 65536:
            head = struct.pack("!BBH", 0x80 | opcode, 126, n)
        else:
            head = struct.pack("!BBQ", 0x80 | opcode, 127, n)
        with self.send_lock:
            self.sock.sendall(head + payload)

    def send_binary(self, data):
        self._send_raw(0x2, data)

    def send_pong(self, data=b""):
        self._send_raw(0xA, data)

    def send_close(self):
        try:
            self._send_raw(0x8)
        except Exception:
            pass

    def close(self):
        try:
            self.sock.close()
        except Exception:
            pass


# ---------------------------------------------------------- 虚拟麦克风（winmm）
if sys.platform == "win32":
    winmm = ctypes.WinDLL("winmm.dll", use_last_error=True)
    user32 = ctypes.WinDLL("user32.dll", use_last_error=True)
    HWAVEOUT = wintypes.HANDLE

    class WAVEFORMATEX(ctypes.Structure):
        _fields_ = [
            ("wFormatTag", wintypes.WORD), ("nChannels", wintypes.WORD),
            ("nSamplesPerSec", wintypes.DWORD), ("nAvgBytesPerSec", wintypes.DWORD),
            ("nBlockAlign", wintypes.WORD), ("wBitsPerSample", wintypes.WORD),
            ("cbSize", wintypes.WORD),
        ]

    class WAVEHDR(ctypes.Structure):
        _fields_ = [
            ("lpData", ctypes.c_void_p), ("dwBufferLength", wintypes.DWORD),
            ("dwBytesRecorded", wintypes.DWORD), ("dwUser", ctypes.c_size_t),
            ("dwFlags", wintypes.DWORD), ("dwLoops", wintypes.DWORD),
            ("lpNext", ctypes.c_size_t), ("reserved", ctypes.c_size_t),
        ]

    class WAVEOUTCAPSW(ctypes.Structure):
        _fields_ = [
            ("wMid", wintypes.WORD), ("wPid", wintypes.WORD),
            ("vDriverVersion", wintypes.DWORD), ("szPname", wintypes.WCHAR * 32),
            ("dwFormats", wintypes.DWORD), ("wChannels", wintypes.WORD),
            ("wReserved1", wintypes.WORD), ("dwSupport", wintypes.DWORD),
        ]

    WHDR_DONE = 0x00000001
    WHDR_PREPARED = 0x00000002
    WAVE_FORMAT_PCM = 1

    winmm.waveOutGetNumDevs.restype = wintypes.UINT
    winmm.waveOutGetDevCapsW.argtypes = [ctypes.c_size_t, ctypes.POINTER(WAVEOUTCAPSW), wintypes.UINT]
    winmm.waveOutOpen.argtypes = [ctypes.POINTER(HWAVEOUT), wintypes.UINT,
                                 ctypes.POINTER(WAVEFORMATEX), ctypes.c_size_t,
                                 ctypes.c_size_t, ctypes.c_size_t]
    winmm.waveOutPrepareHeader.argtypes = [HWAVEOUT, ctypes.POINTER(WAVEHDR), wintypes.UINT]
    winmm.waveOutUnprepareHeader.argtypes = [HWAVEOUT, ctypes.POINTER(WAVEHDR), wintypes.UINT]
    winmm.waveOutWrite.argtypes = [HWAVEOUT, ctypes.POINTER(WAVEHDR), wintypes.UINT]
    winmm.waveOutReset.argtypes = [HWAVEOUT]
    winmm.waveOutClose.argtypes = [HWAVEOUT]
    user32.keybd_event.argtypes = [wintypes.BYTE, wintypes.BYTE, wintypes.DWORD, ctypes.c_size_t]


def list_output_devices():
    """列出 waveOut 播放设备（VB-CABLE 的 CABLE Input 在这里）。"""
    if sys.platform != "win32":
        return []
    out = []
    for i in range(winmm.waveOutGetNumDevs()):
        caps = WAVEOUTCAPSW()
        rc = winmm.waveOutGetDevCapsW(i, ctypes.byref(caps), ctypes.sizeof(caps))
        if rc == 0:
            out.append((i, caps.szPname))
    return out


class VirtualMic:
    """把 PCM 写到 waveOut 播放端；多缓冲轮转，避免播放阻塞WebSocket收帧。"""

    def __init__(self, keyword="CABLE Input", sample_rate=16000, channels=1,
                 bits=16, buffers=8, block_bytes=4096):
        self.keyword = keyword
        self.sample_rate = sample_rate
        self.channels = channels
        self.bits = bits
        self.buffers_n = max(2, buffers)
        self.block_bytes = block_bytes
        self.handle = None
        self.blocks = []
        self.headers = []
        self.device_name = ""
        self.dropped = 0
        self.written_bytes = 0

    def open(self):
        if sys.platform != "win32":
            raise RuntimeError("虚拟声卡输出仅支持 Windows")
        devices = list_output_devices()
        match = next((d for d in devices if self.keyword.lower() in d[1].lower()), None)
        if match is None:
            names = ", ".join("[%d] %s" % d for d in devices) or "（无）"
            raise RuntimeError("找不到播放设备 '%s'。请先安装 VB-CABLE。可用设备：%s"
                               % (self.keyword, names))
        self.device_name = match[1]
        block_align = self.channels * self.bits // 8
        fmt = WAVEFORMATEX(WAVE_FORMAT_PCM, self.channels, self.sample_rate,
                           self.sample_rate * block_align, block_align, self.bits, 0)
        self.handle = HWAVEOUT()
        rc = winmm.waveOutOpen(ctypes.byref(self.handle), match[0],
                               ctypes.byref(fmt), 0, 0, 0)
        if rc != 0:
            self.handle = None
            raise RuntimeError("waveOutOpen('%s') 失败 rc=%d" % (self.device_name, rc))
        try:
            for _ in range(self.buffers_n):
                buf = ctypes.create_string_buffer(self.block_bytes)
                hdr = WAVEHDR()
                hdr.lpData = ctypes.cast(buf, ctypes.c_void_p)
                hdr.dwBufferLength = self.block_bytes
                rc = winmm.waveOutPrepareHeader(self.handle, ctypes.byref(hdr),
                                                ctypes.sizeof(hdr))
                if rc != 0:
                    raise RuntimeError("waveOutPrepareHeader 失败 rc=%d" % rc)
                hdr.dwFlags &= ~WHDR_DONE
                hdr.dwBufferLength = 0
                self.blocks.append(buf)
                self.headers.append(hdr)
        except Exception:
            self.close()
            raise
        self.dropped = 0
        self.written_bytes = 0

    def _free_header(self, wait_ms=0):
        """返回一个空闲 header 索引；wait_ms>0 时短等缓冲播完。"""
        deadline = time.monotonic() + wait_ms / 1000.0
        while True:
            for i, hdr in enumerate(self.headers):
                if not (hdr.dwFlags & WHDR_DONE) and hdr.dwBufferLength:
                    continue
                return i
            if time.monotonic() >= deadline:
                return None
            time.sleep(0.002)

    def write(self, pcm):
        if self.handle is None or not pcm:
            return False
        if len(pcm) > self.block_bytes:
            # 超长帧切片递归写，避免截断
            ok = True
            for off in range(0, len(pcm), self.block_bytes):
                ok = self.write(pcm[off:off + self.block_bytes]) and ok
            return ok
        idx = self._free_header(wait_ms=40)
        if idx is None:
            self.dropped += 1
            return False
        hdr = self.headers[idx]
        ctypes.memmove(hdr.lpData, pcm, len(pcm))
        hdr.dwBufferLength = len(pcm)
        hdr.dwFlags &= ~WHDR_DONE
        rc = winmm.waveOutWrite(self.handle, ctypes.byref(hdr), ctypes.sizeof(hdr))
        if rc != 0:
            hdr.dwBufferLength = 0
            self.dropped += 1
            return False
        self.written_bytes += len(pcm)
        return True

    def flush(self, wait_ms=250):
        """等在途缓冲播完——END 之后尾音不能丢。"""
        deadline = time.monotonic() + wait_ms / 1000.0
        while time.monotonic() < deadline:
            if all(bool(h.dwFlags & WHDR_DONE) or not h.dwBufferLength
                   for h in self.headers):
                return True
            time.sleep(0.002)
        return False

    def reset(self):
        if self.handle is not None:
            winmm.waveOutReset(self.handle)
            for hdr in self.headers:
                hdr.dwFlags |= WHDR_DONE

    def close(self):
        if self.handle is None:
            return
        self.reset()
        for hdr in self.headers:
            if hdr.dwFlags & WHDR_PREPARED:
                winmm.waveOutUnprepareHeader(self.handle, ctypes.byref(hdr),
                                             ctypes.sizeof(hdr))
                hdr.dwFlags &= ~WHDR_PREPARED
        winmm.waveOutClose(self.handle)
        self.handle = None
        self.blocks.clear()
        self.headers.clear()


class NullMic:
    """--dry-run 用：不碰声卡，只统计。"""
    device_name = "（dry-run，无音频输出）"
    dropped = 0
    written_bytes = 0

    def open(self):
        self.dropped = 0
        self.written_bytes = 0

    def write(self, pcm):
        self.written_bytes += len(pcm)
        return True

    def flush(self, wait_ms=250):
        return True

    def reset(self):
        pass

    def close(self):
        pass


# ---------------------------------------------------------- 搜狗语音快捷键
VK_NAMES = {
    "ctrl": 0x11, "control": 0x11, "shift": 0x10, "alt": 0x12, "win": 0x5B,
    # 左右分开的键：搜狗语音输入默认快捷键是「右 Ctrl」，必须用 VK_RCONTROL
    # (0xA3) 而不是通用 VK_CONTROL (0x11)，否则左右不分、快捷键不生效。
    "rctrl": 0xA3, "rightctrl": 0xA3, "lctrl": 0xA2, "leftctrl": 0xA2,
    "rshift": 0xA1, "lshift": 0xA0, "ralt": 0xA5, "lalt": 0xA4,
    "f1": 0x70, "f2": 0x71, "f3": 0x72, "f4": 0x73, "f5": 0x74,
    "f6": 0x75, "f7": 0x76, "f8": 0x77, "f9": 0x78, "f10": 0x79,
    "f11": 0x7A, "f12": 0x7B, "space": 0x20, "tab": 0x09, "esc": 0x1B,
}
KEYEVENTF_KEYUP = 0x0002
KEYEVENTF_EXTENDEDKEY = 0x0001
SIDE_KEYS = {0xA2, 0xA3, 0xA0, 0xA1, 0xA4, 0xA5}
RIGHT_SIDE_KEYS = {0xA3, 0xA1, 0xA5}

if sys.platform == "win32":
    user32.MapVirtualKeyW.argtypes = [wintypes.UINT, wintypes.UINT]
    user32.MapVirtualKeyW.restype = wintypes.UINT


def parse_hotkey(spec):
    keys = []
    for part in spec.lower().replace(" ", "").split("+"):
        if not part:
            continue
        if part in VK_NAMES:
            keys.append(VK_NAMES[part])
        elif part.startswith("vk") and part[2:].isdigit():
            keys.append(int(part[2:]) & 0xFF)
        elif len(part) == 1 and part.isalnum():
            keys.append(ord(part.upper()))
        else:
            raise ValueError("无法识别的按键: %s" % part)
    if not keys:
        raise ValueError("快捷键为空")
    return keys


class Hotkey:
    """toggle：START/END 各短按一次；hold：START 按下、END 松开。

    默认 `rctrl` + `hold` = 搜狗语音输入的「右 Ctrl 长按说话」：
    AirMic 按下 PTT → 电脑右 Ctrl 按下；松开 PTT → 右 Ctrl 松开。
    右 Ctrl 是扩展键，发送时必须带 KEYEVENTF_EXTENDEDKEY，
    否则系统可能当成左 Ctrl，搜狗的快捷键识别不到。
    """

    def __init__(self, spec="rctrl", mode="hold", enabled=True):
        self.keys = parse_hotkey(spec)
        self.mode = mode
        self.enabled = enabled
        if mode not in ("toggle", "hold"):
            raise ValueError("hotkey_mode 只能是 toggle 或 hold")

    @staticmethod
    def _event(vk, up):
        if sys.platform != "win32":
            return
        flags = KEYEVENTF_KEYUP if up else 0
        scan = 0
        if vk in SIDE_KEYS:
            # 带上真实扫描码 + 扩展位，让低级键盘钩子也能区分左右 Ctrl。
            scan = user32.MapVirtualKeyW(vk, 0) & 0xFF
            if vk in RIGHT_SIDE_KEYS:
                flags |= KEYEVENTF_EXTENDEDKEY
        user32.keybd_event(vk, scan, flags, 0)

    def down(self):
        for vk in self.keys:
            self._event(vk, False)

    def up(self):
        for vk in reversed(self.keys):
            self._event(vk, True)

    def tap(self):
        self.down()
        time.sleep(0.03)
        self.up()

    def start(self):
        if not self.enabled:
            return
        (self.down if self.mode == "hold" else self.tap)()

    def stop(self):
        if not self.enabled:
            return
        (self.up if self.mode == "hold" else self.tap)()

    def force_release(self):
        """连接异常断开时兜底松开，避免按键卡住。"""
        if self.enabled and self.mode == "hold":
            self.up()


# ---------------------------------------------------------- 桥接会话
def log(msg):
    print("[%s] %s" % (time.strftime("%H:%M:%S"), msg), flush=True)


class BridgeHub:
    """全局唯一虚拟麦 + 快捷键；同一时刻只允许一个 PTT 会话。"""

    def __init__(self, cfg, dry_run):
        self.cfg = cfg
        self.dry_run = dry_run
        self.lock = threading.Lock()
        self.mic = NullMic() if dry_run else VirtualMic(
            keyword=cfg["device_keyword"], sample_rate=cfg["sample_rate"],
            channels=cfg["channels"], bits=cfg["bits_per_sample"],
            buffers=cfg["buffers"])
        self.hotkey = Hotkey(cfg["hotkey"], cfg["hotkey_mode"], enabled=not dry_run)
        self.owner = None

    def status_payload(self, state, text="", message=""):
        return json.dumps({"state": state, "text": text, "message": message},
                          ensure_ascii=False).encode("utf-8")


class BridgeSession:
    def __init__(self, ws, hub):
        self.ws = ws
        self.hub = hub
        self.active = False
        self.frames = 0
        self.bytes_in = 0

    def send(self, kind, seq=0, payload=b""):
        self.ws.send_binary(make_frame(kind, seq, payload))

    def status(self, state, seq=0, text="", message=""):
        self.send(K_STATUS, seq, self.hub.status_payload(state, text, message))

    def run(self):
        self.status("ready")
        try:
            while True:
                opcode, payload = self.ws.recv_frame()
                if opcode == 0x8:
                    break
                if opcode == 0x9:
                    self.ws.send_pong(payload)
                    continue
                if opcode == 0x1:
                    continue
                if opcode != 0x2:
                    continue
                kind, seq, body = parse_frame(payload)
                if kind is None:
                    log("丢弃非法业务帧 (%d bytes)" % len(payload))
                    self.status("error", message="invalid frame")
                    continue
                self.handle(kind, seq, body)
        except (EOFError, socket.timeout, ConnectionError, OSError) as e:
            log("连接结束: %s" % e)
        finally:
            self.finish(force=True)
            self.ws.close()

    def handle(self, kind, seq, body):
        if kind == K_START:
            self.on_start(seq, body)
        elif kind == K_AUDIO:
            if self.active:
                self.frames += 1
                self.bytes_in += len(body)
                self.hub.mic.write(body)
        elif kind == K_END:
            self.on_end(seq)
        elif kind == K_CANCEL:
            self.on_cancel(seq)
        elif kind == K_PING:
            self.send(K_PONG, seq)

    def on_start(self, seq, body):
        with self.hub.lock:
            if self.hub.owner is not None and self.hub.owner is not self:
                self.status("error", seq, message="another PTT session is active")
                return
            try:
                meta = json.loads(body.decode("utf-8"))
            except Exception:
                meta = {}
            if meta.get("codec", "pcm_s16le") != "pcm_s16le":
                self.status("error", seq, message="codec must be pcm_s16le")
                return
            if int(meta.get("sample_rate", 16000)) != self.hub.cfg["sample_rate"]:
                self.status("error", seq, message="sample_rate mismatch")
                return
            try:
                self.hub.mic.open()
            except Exception as e:
                log("打开虚拟麦失败: %s" % e)
                self.status("error", seq, message=str(e))
                return
            self.hub.owner = self
            self.active = True
            self.frames = 0
            self.bytes_in = 0
            self.hub.hotkey.start()
        log("PTT 开始 device=%s 设备=%s 快捷键=%s(%s)" % (
            meta.get("device", "?"), self.hub.mic.device_name,
            self.hub.cfg["hotkey"], self.hub.cfg["hotkey_mode"]))
        self.status("recognizing", seq)

    def _release(self):
        with self.hub.lock:
            if not self.active:
                return
            if self.hub.owner is self:
                self.hub.owner = None
            self.active = False
            self.hub.hotkey.force_release()
            self.hub.mic.close()

    def on_end(self, seq):
        if not self.active:
            self.status("done", seq, message="no active utterance")
            return
        # 先让尾音播完，再松开快捷键：否则搜狗会截掉最后半句。
        self.hub.mic.flush(wait_ms=self.hub.cfg["tail_flush_ms"])
        self.hub.hotkey.stop()
        log("PTT 结束 frames=%d bytes=%d 丢弃=%d" % (
            self.frames, self.bytes_in, self.hub.mic.dropped))
        self._release()
        self.status("done", seq, message="forwarded to Sogou voice input")
        # v1 客户端（mock_airmic.py / simulate_voice.ps1）等 TEXT 才收尾；
        # 本方案不产出文本，发空串作为「已转交」的兼容占位。
        # 必须稍微错开：客户端用 select 轮询 socket，两帧挤在同一个 TCP 段里时
        # 第二帧会滞留在用户态缓冲、select 不再 ready，客户端要等超时才退出。
        time.sleep(0.02)
        self.send(K_TEXT, seq, b"")

    def on_cancel(self, seq):
        if self.active:
            self.hub.mic.reset()
            self.hub.hotkey.stop()
            self._release()
        self.status("cancelled", seq)

    def finish(self, force=False):
        if self.active:
            log("异常断开，撤销本次 PTT")
            self.hub.hotkey.stop()
            self.hub.hotkey.force_release()
            self.hub.mic.reset()
            self._release()


DEFAULT_CFG = {
    "bind": "0.0.0.0",
    "port": 8765,
    "path": "/ws",
    "device_keyword": "CABLE Input",
    "hotkey": "rctrl",
    "hotkey_mode": "hold",
    "sample_rate": 16000,
    "channels": 1,
    "bits_per_sample": 16,
    "buffers": 8,
    "tail_flush_ms": 250,
}


def load_config(path, args):
    cfg = dict(DEFAULT_CFG)
    if path and os.path.isfile(path):
        with open(path, "r", encoding="utf-8") as f:
            cfg.update(json.load(f))
    for key in ("bind", "device_keyword", "hotkey", "hotkey_mode"):
        val = getattr(args, key, None)
        if val:
            cfg[key] = val
    for key in ("port", "tail_flush_ms"):
        val = getattr(args, key, None)
        if val is not None:
            cfg[key] = val
    cfg["path"] = args.path
    return cfg


def main():
    ap = argparse.ArgumentParser(description="AirType → 搜狗输入法 音频桥接")
    ap.add_argument("--config", default=os.path.join(os.path.dirname(__file__),
                                                     "..", "config", "sogou_bridge.json"))
    ap.add_argument("--bind")
    ap.add_argument("--port", type=int)
    ap.add_argument("--path", default=None)
    ap.add_argument("--device-keyword", dest="device_keyword")
    ap.add_argument("--hotkey")
    ap.add_argument("--hotkey-mode", dest="hotkey_mode", choices=["toggle", "hold"])
    ap.add_argument("--tail-flush-ms", dest="tail_flush_ms", type=int)
    ap.add_argument("--list-devices", action="store_true", help="列出播放设备后退出")
    ap.add_argument("--dry-run", action="store_true", help="不碰声卡与按键，只验证协议")
    args = ap.parse_args()

    if args.list_devices:
        for i, name in list_output_devices():
            print("[%d] %s%s" % (i, name, "  <== 虚拟麦候选" if "CABLE" in name.upper() else ""))
        return 0

    if args.path is None:
        # path 未在命令行给出时从配置文件读，避免覆盖掉 config 里的值
        probe = dict(DEFAULT_CFG)
        if os.path.isfile(args.config):
            with open(args.config, "r", encoding="utf-8") as f:
                probe.update(json.load(f))
        args.path = probe["path"]
    cfg = load_config(args.config, args)
    hub = BridgeHub(cfg, args.dry_run)

    srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    try:
        srv.bind((cfg["bind"], int(cfg["port"])))
    except OSError as e:
        log("端口绑定失败 %s:%s —— %s" % (cfg["bind"], cfg["port"], e))
        log("若旧的 AirType TSF 输入法仍在激活，先切到别的输入法或注销其文本服务。")
        return 1
    srv.listen(4)
    log("桥接服务已启动 ws://%s:%s%s" % (cfg["bind"], cfg["port"], cfg["path"]))
    log("虚拟麦关键词=%s  快捷键=%s(%s)  dry-run=%s" % (
        cfg["device_keyword"], cfg["hotkey"], cfg["hotkey_mode"], args.dry_run))
    log("搜狗语音输入请把麦克风设为 CABLE Output；Ctrl+C 退出。")

    try:
        while True:
            sock, peer = srv.accept()
            sock.settimeout(30.0)
            threading.Thread(target=serve, args=(sock, peer, hub, cfg), daemon=True).start()
    except KeyboardInterrupt:
        log("正在退出")
    finally:
        srv.close()
        hub.hotkey.force_release()
        hub.mic.close()
    return 0


def serve(sock, peer, hub, cfg):
    ws = WsConnection(sock)
    try:
        ws.handshake(cfg["path"])
        log("AirMic 已连接 %s:%d" % (peer[0], peer[1]))
        BridgeSession(ws, hub).run()
    except Exception as e:
        log("连接 %s:%d 异常: %s" % (peer[0], peer[1], e))
    finally:
        ws.close()
        log("AirMic 断开 %s:%d" % (peer[0], peer[1]))


if __name__ == "__main__":
    sys.exit(main())

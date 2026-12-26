"""一键定位「按 PTT 没输出」断在哪一段（零第三方依赖 + pyserial）。

同时做三件事：
  1. 读 ESP32 串口日志，抓 [PTT] / [STAT] / [STATUS] 行
  2. 从 CABLE Output 录音端录电平，判断音频有没有到搜狗能读的地方
  3. 采样右 Ctrl 按键状态，判断快捷键有没有真的被按下

用法：
    python installer/tools/diag_ptt.py                 # 自动找串口，12 秒
    python installer/tools/diag_ptt.py --port COM22 --seconds 20
    python installer/tools/diag_ptt.py --no-serial     # 只测声卡 + 按键

跑起来后按提示「按住 PTT 说一句话」，结束后直接给判读结论。
"""
import argparse
import ctypes
import ctypes.wintypes as wt
import struct
import sys
import threading
import time

try:
    import serial
    import serial.tools.list_ports
except ImportError:
    serial = None

winmm = ctypes.WinDLL('winmm')
user32 = ctypes.WinDLL('user32')
WAVE_FORMAT_PCM = 1
CALLBACK_NULL = 0
WHDR_DONE = 0x00000001
VK_RCONTROL = 0xA3


class WAVEFORMATEX(ctypes.Structure):
    _fields_ = [('wFormatTag', wt.WORD), ('nChannels', wt.WORD),
                ('nSamplesPerSec', wt.DWORD), ('nAvgBytesPerSec', wt.DWORD),
                ('nBlockAlign', wt.WORD), ('wBitsPerSample', wt.WORD),
                ('cbSize', wt.WORD)]


class WAVEHDR(ctypes.Structure):
    _fields_ = [('lpData', ctypes.c_void_p), ('dwBufferLength', wt.DWORD),
                ('dwBytesRecorded', wt.DWORD), ('dwUser', ctypes.c_void_p),
                ('dwFlags', wt.DWORD), ('dwLoops', wt.DWORD),
                ('lpNext', ctypes.c_void_p), ('reserved', ctypes.c_void_p)]


def find_cable_output():
    n = winmm.waveInGetNumDevs()
    found = None
    for i in range(n):
        caps = ctypes.create_string_buffer(256)
        winmm.waveInGetDevCapsA(i, caps, 256)
        raw = caps.raw[8:8 + 32].split(b'\0')[0]
        try:
            name = raw.decode('utf-8')
        except UnicodeDecodeError:
            name = raw.decode('gbk', 'replace')
        print('  录音设备 [%d] %s' % (i, name))
        if 'CABLE Output' in name and found is None:
            found = i
    return found


def record(dev_id, seconds, out):
    """从 CABLE Output 录 seconds 秒，返回 (峰值, 有效采样数, 有声时间段数)。"""
    fmt = WAVEFORMATEX(WAVE_FORMAT_PCM, 1, 16000, 32000, 2, 16, 0)
    handle = wt.HANDLE()
    rc = winmm.waveInOpen(ctypes.byref(handle), dev_id, ctypes.byref(fmt),
                          CALLBACK_NULL, 0, CALLBACK_NULL)
    if rc != 0:
        # 4 = MMSYSERR_ALLOCATED：设备被别的程序独占（很可能正是搜狗在录音）
        out['open_rc'] = rc
        return 0, 0, 0
    out['open_rc'] = 0

    nbuf, bsz = 8, 3200  # 100ms @ 16k/16bit/mono
    bufs, hdrs = [], []
    for _ in range(nbuf):
        b = ctypes.create_string_buffer(bsz)
        h = WAVEHDR()
        h.lpData = ctypes.cast(b, ctypes.c_void_p)
        h.dwBufferLength = bsz
        winmm.waveInPrepareHeader(handle, ctypes.byref(h), ctypes.sizeof(h))
        winmm.waveInAddBuffer(handle, ctypes.byref(h), ctypes.sizeof(h))
        bufs.append(b)
        hdrs.append(h)

    chunks = []
    winmm.waveInStart(handle)
    end = time.time() + seconds
    while time.time() < end:
        for i, h in enumerate(hdrs):
            if h.dwFlags & WHDR_DONE:
                chunks.append(bufs[i].raw[:h.dwBufferLength])
                h.dwFlags = 0
                h.dwBytesRecorded = 0
                winmm.waveInAddBuffer(handle, ctypes.byref(h), ctypes.sizeof(h))
        time.sleep(0.02)
    winmm.waveInStop(handle)
    winmm.waveInReset(handle)
    for h in hdrs:
        winmm.waveInUnprepareHeader(handle, ctypes.byref(h), ctypes.sizeof(h))
    winmm.waveInClose(handle)

    peak, nonzero, loud_chunks = 0, 0, 0
    for c in chunks:
        vals = struct.unpack('<%dh' % (len(c) // 2), c[:len(c) // 2 * 2])
        p = max((abs(v) for v in vals), default=0)
        peak = max(peak, p)
        nonzero += sum(1 for v in vals if abs(v) > 50)
        if p > 200:
            loud_chunks += 1
    return peak, nonzero, loud_chunks


def watch_serial(port, seconds, out):
    try:
        s = serial.Serial(port, 115200, timeout=0.2)
    except Exception as e:
        out['serial_error'] = str(e)
        return
    end = time.time() + seconds
    while time.time() < end:
        try:
            line = s.readline().decode('utf-8', 'replace').rstrip()
        except Exception as e:
            out['serial_error'] = str(e)
            break
        if not line:
            continue
        if any(k in line for k in ('[PTT]', '[STAT]', '[STATUS]', '[TEXT]',
                                   '[WiFi]', '[WS]', '已连接')):
            print('  串口> %s' % line)
        if '[PTT] START' in line or '[PTT] 网络未就绪' in line:
            out['ptt_seen'] += 1
        if '[PTT] END' in line or '[PTT] CANCEL' in line:
            out['ptt_end'] += 1
        if '[STAT]' in line:
            out['stat_lines'].append(line)
        if '已发音频帧=' in line:
            try:
                n = int(line.split('已发音频帧=')[1].split('/')[0].strip())
                if out['frames_start'] is None:
                    out['frames_start'] = n
                out['frames'] = n
            except ValueError:
                pass
    s.close()


def watch_key(seconds, out):
    end = time.time() + seconds
    while time.time() < end:
        if user32.GetAsyncKeyState(VK_RCONTROL) & 0x8000:
            out['rctrl_down'] += 1
        out['key_samples'] += 1
        time.sleep(0.02)


def main():
    ap = argparse.ArgumentParser(description='AirType PTT 链路一键诊断')
    ap.add_argument('--port', default=None, help='串口，默认自动找 USB 串行设备')
    ap.add_argument('--seconds', type=int, default=12)
    ap.add_argument('--no-serial', action='store_true')
    args = ap.parse_args()

    print('=== 1. 录音设备 ===')
    dev = find_cable_output()
    if dev is None:
        print('未找到 CABLE Output：先装 VB-Audio Virtual Cable 并重启。')
        return 1
    print('选中 CABLE Output 设备 ID: %d' % dev)

    port = args.port
    if not args.no_serial:
        if serial is None:
            print('缺 pyserial，串口监控跳过：python -m pip install pyserial')
        elif port is None:
            cands = [p.device for p in serial.tools.list_ports.comports()
                     if 'COM1' not in p.device]
            port = cands[0] if cands else None
        print('串口: %s' % (port or '未找到，串口监控跳过'))

    out = {'open_rc': None, 'ptt_seen': 0, 'ptt_end': 0, 'frames': 0,
           'frames_start': None, 'stat_lines': [], 'rctrl_down': 0,
           'key_samples': 0, 'serial_error': None}
    peak, nonzero, loud = [0], [0], [0]

    def rec():
        peak[0], nonzero[0], loud[0] = record(dev, args.seconds, out)

    threads = [threading.Thread(target=rec, daemon=True),
               threading.Thread(target=watch_key, args=(args.seconds, out),
                                daemon=True)]
    if port and serial and not args.no_serial:
        threads.append(threading.Thread(target=watch_serial,
                                        args=(port, args.seconds, out),
                                        daemon=True))
    for t in threads:
        t.start()

    print()
    print('=== 2. 现在请按住 PTT 说一句中文（%d 秒窗口）===' % args.seconds)
    print('    同时留意搜狗是否弹出「输入气泡」、气泡里有没有音量波动。')
    print()
    for t in threads:
        t.join()

    print()
    print('=== 3. 测量结果 ===')
    if out['open_rc']:
        print('CABLE Output 打开失败 rc=%d（4=被独占，很可能搜狗正在录它，属好现象）'
              % out['open_rc'])
    else:
        print('CABLE Output 峰值=%d 有效采样=%d 有声时间段=%d'
              % (peak[0], nonzero[0], loud[0]))
    inc = out['frames'] - (out['frames_start'] or 0)
    print('串口 PTT 事件=%d 收尾=%d 本次新增音频帧=%d (累计 %d→%d)'
          % (out['ptt_seen'], out['ptt_end'], inc,
             out['frames_start'] or 0, out['frames']))
    print('右 Ctrl 按下采样=%d/%d (约 %.2f 秒)'
          % (out['rctrl_down'], out['key_samples'],
             out['rctrl_down'] * 0.02))
    if out['serial_error']:
        print('串口读取异常: %s' % out['serial_error'])

    print()
    print('=== 4. 判读 ===')
    if out['ptt_seen'] == 0 and out['ptt_end'] == 0:
        print('→ 固件没识别到 PTT 按键。查 GPIO7 接线、按键是否接 GND、')
        print('  AIRMIC_PTT_ACTIVE_LOW；或串口出现「网络未就绪，忽略按键」。')
    elif out['frames'] - (out['frames_start'] or 0) == 0:
        print('→ 按键识别了但一帧音频都没发。查 INMP441 接线（尤其 L/R 接 GND）、')
        print('  I2S 引脚 GPIO4/5/6，或 [STAT] 里的「队列丢帧」。')
    elif out['rctrl_down'] == 0:
        print('→ 音频发了但右 Ctrl 没被按下。查桥接服务是否正式模式（非 --dry-run）、')
        print('  config 里 hotkey/hotkey_mode。')
    elif out['open_rc'] == 4:
        print('→ 全链路到搜狗都在动。搜狗已独占 CABLE Output，问题在搜狗侧：')
        print('  语音输入组件是否启用、识别是否联网、气泡有无音量波动。')
    elif peak[0] < 200:
        print('→ 右 Ctrl 按下了，但 CABLE Output 是静音。查桥接服务是否真在写')
        print('  CABLE Input（device_keyword）、waveOut 有无丢弃。')
    else:
        print('→ 音频已到 CABLE Output、右 Ctrl 也按下，链路全通。')
        print('  不出字则问题在搜狗：麦克风选 CABLE Output、语音组件启用、识别联网。')
    return 0


if __name__ == '__main__':
    sys.exit(main())

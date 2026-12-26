using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace AirType
{
    internal interface IMic
    {
        string DeviceName { get; }
        long WrittenBytes { get; }
        long Dropped { get; }
        void Open();
        bool Write(byte[] pcm);
        bool Flush(int waitMs);
        void Reset();
        void Close();
    }

    internal sealed class NullMic : IMic
    {
        public string DeviceName { get { return "（dry-run，无音频输出）"; } }
        public long WrittenBytes { get; private set; }
        public long Dropped { get { return 0; } }
        public void Open() { WrittenBytes = 0; }
        public bool Write(byte[] pcm) { WrittenBytes += pcm.Length; return true; }
        public bool Flush(int waitMs) { return true; }
        public void Reset() { }
        public void Close() { }
    }

    /// <summary>winmm waveOut 播放端，8 缓冲轮转；缓冲用非托管内存固定，避免 GC 移动。</summary>
    internal sealed class VirtualMic : IMic
    {
        private const uint WhdrDone = 0x00000001;
        private const uint WhdrPrepared = 0x00000002;
        private const ushort WaveFormatPcm = 1;

        [StructLayout(LayoutKind.Sequential)]
        private struct WaveFormatEx
        {
            public ushort wFormatTag, nChannels;
            public uint nSamplesPerSec, nAvgBytesPerSec;
            public ushort nBlockAlign, wBitsPerSample, cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WaveHeader
        {
            public IntPtr lpData;
            public uint dwBufferLength, dwBufferRecorded, dwUser;
            public uint dwFlags, dwLoops;
            public IntPtr lpNext, reserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WaveOutCaps
        {
            public ushort wMid, wPid;
            public uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
            public uint dwFormats;
            public ushort wChannels, wReserved1;
            public ushort dwSupport;
        }

        [DllImport("winmm.dll")] private static extern uint waveOutGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern uint waveOutGetDevCapsW(UIntPtr id, ref WaveOutCaps caps, uint size);
        [DllImport("winmm.dll")] private static extern uint waveOutOpen(out IntPtr handle, UIntPtr deviceId,
            ref WaveFormatEx fmt, IntPtr callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")] private static extern uint waveOutPrepareHeader(IntPtr handle, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] private static extern uint waveOutUnprepareHeader(IntPtr handle, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] private static extern uint waveOutWrite(IntPtr handle, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] private static extern uint waveOutReset(IntPtr handle);
        [DllImport("winmm.dll")] private static extern uint waveOutClose(IntPtr handle);

        public static List<string> ListDevices()
        {
            var list = new List<string>();
            uint count = waveOutGetNumDevs();
            for (uint i = 0; i < count; i++)
            {
                var caps = new WaveOutCaps();
                if (waveOutGetDevCapsW((UIntPtr)i, ref caps, (uint)Marshal.SizeOf(typeof(WaveOutCaps))) == 0)
                    list.Add(caps.szPname);
            }
            return list;
        }

        private readonly string _keyword;
        private readonly int _sampleRate, _channels, _bits, _buffersN, _blockBytes;
        private IntPtr _handle = IntPtr.Zero;
        private WaveHeader[] _headers;
        private GCHandle _pin;
        private readonly List<IntPtr> _blocks = new List<IntPtr>();
        private uint _hdrSize;

        public string DeviceName { get; private set; }
        public long WrittenBytes { get; private set; }
        public long Dropped { get; private set; }

        public VirtualMic(string keyword, int sampleRate, int channels, int bits, int buffers, int blockBytes = 4096)
        {
            _keyword = keyword;
            _sampleRate = sampleRate;
            _channels = channels;
            _bits = bits;
            _buffersN = Math.Max(2, buffers);
            _blockBytes = blockBytes;
            DeviceName = "";
        }

        public void Open()
        {
            if (_handle != IntPtr.Zero) return;
            var devices = ListDevices();
            int index = devices.FindIndex(n => n.IndexOf(_keyword, StringComparison.OrdinalIgnoreCase) >= 0);
            if (index < 0)
                throw new Exception("找不到播放设备 '" + _keyword + "'。请先安装 VB-CABLE。可用设备：" +
                                    string.Join(", ", devices.ToArray()));
            DeviceName = devices[index];
            int align = _channels * _bits / 8;
            var fmt = new WaveFormatEx
            {
                wFormatTag = WaveFormatPcm,
                nChannels = (ushort)_channels,
                nSamplesPerSec = (uint)_sampleRate,
                nAvgBytesPerSec = (uint)(_sampleRate * align),
                nBlockAlign = (ushort)align,
                wBitsPerSample = (ushort)_bits,
                cbSize = 0
            };
            uint rc = waveOutOpen(out _handle, (UIntPtr)(uint)index, ref fmt, IntPtr.Zero, IntPtr.Zero, 0);
            if (rc != 0) { _handle = IntPtr.Zero; throw new Exception("waveOutOpen 失败 rc=" + rc); }

            _hdrSize = (uint)Marshal.SizeOf(typeof(WaveHeader));
            _headers = new WaveHeader[_buffersN];
            _pin = GCHandle.Alloc(_headers, GCHandleType.Pinned);
            try
            {
                for (int i = 0; i < _buffersN; i++)
                {
                    IntPtr block = Marshal.AllocHGlobal(_blockBytes);
                    _blocks.Add(block);
                    _headers[i] = new WaveHeader { lpData = block, dwBufferLength = (uint)_blockBytes };
                    IntPtr p = Marshal.UnsafeAddrOfPinnedArrayElement(_headers, i);
                    rc = waveOutPrepareHeader(_handle, p, _hdrSize);
                    if (rc != 0) throw new Exception("waveOutPrepareHeader 失败 rc=" + rc);
                    _headers[i].dwFlags &= ~WhdrDone;
                    _headers[i].dwBufferLength = 0;
                }
            }
            catch { Close(); throw; }
            Dropped = 0;
            WrittenBytes = 0;
        }

        private int FreeHeader(int waitMs)
        {
            var deadline = Environment.TickCount + waitMs;
            while (true)
            {
                for (int i = 0; i < _headers.Length; i++)
                {
                    if ((_headers[i].dwFlags & WhdrDone) == 0 && _headers[i].dwBufferLength != 0) continue;
                    return i;
                }
                if (Environment.TickCount >= deadline) return -1;
                System.Threading.Thread.Sleep(2);
            }
        }

        public bool Write(byte[] pcm)
        {
            if (_handle == IntPtr.Zero || pcm == null || pcm.Length == 0) return false;
            if (pcm.Length > _blockBytes)
            {
                bool ok = true;
                for (int off = 0; off < pcm.Length; off += _blockBytes)
                {
                    int n = Math.Min(_blockBytes, pcm.Length - off);
                    var part = new byte[n];
                    Buffer.BlockCopy(pcm, off, part, 0, n);
                    ok = Write(part) && ok;
                }
                return ok;
            }
            int idx = FreeHeader(40);
            if (idx < 0) { Dropped++; return false; }
            Marshal.Copy(pcm, 0, _headers[idx].lpData, pcm.Length);
            _headers[idx].dwBufferLength = (uint)pcm.Length;
            _headers[idx].dwFlags &= ~WhdrDone;
            uint rc = waveOutWrite(_handle, Marshal.UnsafeAddrOfPinnedArrayElement(_headers, idx), _hdrSize);
            if (rc != 0)
            {
                _headers[idx].dwBufferLength = 0;
                Dropped++;
                return false;
            }
            WrittenBytes += pcm.Length;
            return true;
        }

        public bool Flush(int waitMs)
        {
            var deadline = Environment.TickCount + waitMs;
            while (Environment.TickCount < deadline)
            {
                bool done = true;
                foreach (var h in _headers)
                    if ((h.dwFlags & WhdrDone) == 0 && h.dwBufferLength != 0) { done = false; break; }
                if (done) return true;
                System.Threading.Thread.Sleep(2);
            }
            return false;
        }

        public void Reset()
        {
            if (_handle == IntPtr.Zero) return;
            waveOutReset(_handle);
            for (int i = 0; i < _headers.Length; i++) _headers[i].dwFlags |= WhdrDone;
        }

        public void Close()
        {
            if (_handle == IntPtr.Zero && _headers == null) return;
            if (_handle != IntPtr.Zero)
            {
                Reset();
                if (_headers != null)
                    for (int i = 0; i < _headers.Length; i++)
                        if ((_headers[i].dwFlags & WhdrPrepared) != 0)
                            waveOutUnprepareHeader(_handle, Marshal.UnsafeAddrOfPinnedArrayElement(_headers, i), _hdrSize);
                waveOutClose(_handle);
            }
            _handle = IntPtr.Zero;
            foreach (var p in _blocks) Marshal.FreeHGlobal(p);
            _blocks.Clear();
            if (_pin.IsAllocated) _pin.Free();
            _headers = null;
        }
    }
}

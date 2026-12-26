using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace AirType
{
    /// <summary>搜狗语音输入快捷键；默认右 Ctrl 长按说话，与 Python 版 VK/扫描码规则一致。</summary>
    internal sealed class Hotkey
    {
        private const uint KeyeventfKeyup = 0x0002;
        private const uint KeyeventfExtendedkey = 0x0001;

        private static readonly Dictionary<string, byte> Names = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase)
        {
            {"ctrl", 0x11}, {"control", 0x11}, {"shift", 0x10}, {"alt", 0x12}, {"win", 0x5B},
            {"rctrl", 0xA3}, {"rightctrl", 0xA3}, {"lctrl", 0xA2}, {"leftctrl", 0xA2},
            {"rshift", 0xA1}, {"lshift", 0xA0}, {"ralt", 0xA5}, {"lalt", 0xA4},
            {"f1", 0x70}, {"f2", 0x71}, {"f3", 0x72}, {"f4", 0x73}, {"f5", 0x74},
            {"f6", 0x75}, {"f7", 0x76}, {"f8", 0x77}, {"f9", 0x78}, {"f10", 0x79},
            {"f11", 0x7A}, {"f12", 0x7B}, {"space", 0x20}, {"tab", 0x09}, {"esc", 0x1B}
        };

        private static readonly HashSet<byte> SideKeys = new HashSet<byte>
            { 0xA2, 0xA3, 0xA0, 0xA1, 0xA4, 0xA5 };
        private static readonly HashSet<byte> RightSideKeys = new HashSet<byte> { 0xA3, 0xA1, 0xA5 };

        [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint code, uint mapType);

        private readonly List<byte> _keys;
        private readonly string _mode;
        private readonly bool _enabled;

        public string Spec { get; private set; }

        public Hotkey(string spec, string mode, bool enabled)
        {
            Spec = spec;
            _mode = mode;
            _enabled = enabled;
            _keys = Parse(spec);
            if (mode != "hold" && mode != "toggle") throw new Exception("hotkey_mode 只能是 hold 或 toggle");
        }

        private static List<byte> Parse(string spec)
        {
            var keys = new List<byte>();
            foreach (var raw in (spec ?? "").ToLowerInvariant().Replace(" ", "").Split('+'))
            {
                if (raw.Length == 0) continue;
                byte vk;
                if (Names.TryGetValue(raw, out vk)) keys.Add(vk);
                else if (raw.StartsWith("vk") && raw.Length > 2)
                {
                    int n;
                    if (!int.TryParse(raw.Substring(2), out n)) throw new Exception("无法识别的按键: " + raw);
                    keys.Add((byte)(n & 0xFF));
                }
                else if (raw.Length == 1 && char.IsLetterOrDigit(raw[0]))
                    keys.Add((byte)char.ToUpperInvariant(raw[0]));
                else throw new Exception("无法识别的按键: " + raw);
            }
            if (keys.Count == 0) throw new Exception("快捷键为空");
            return keys;
        }

        private static void Event(byte vk, bool up)
        {
            uint flags = up ? KeyeventfKeyup : 0;
            byte scan = 0;
            if (SideKeys.Contains(vk))
            {
                scan = (byte)(MapVirtualKeyW(vk, 0) & 0xFF);
                if (RightSideKeys.Contains(vk)) flags |= KeyeventfExtendedkey;
            }
            keybd_event(vk, scan, flags, UIntPtr.Zero);
        }

        public void Down() { if (_enabled) foreach (var k in _keys) Event(k, false); }
        public void Up() { if (_enabled) for (int i = _keys.Count - 1; i >= 0; i--) Event(_keys[i], true); }

        public void Tap()
        {
            Down();
            System.Threading.Thread.Sleep(30);
            Up();
        }

        public void Start() { if (_mode == "hold") Down(); else Tap(); }
        public void Stop() { if (_mode == "hold") Up(); else Tap(); }
        public void ForceRelease() { if (_mode == "hold") Up(); }
    }
}

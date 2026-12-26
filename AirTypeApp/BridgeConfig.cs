using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace AirType
{
    /// <summary>与 sogou_bridge.json 完全兼容的配置（缺省值同 Python 版 DEFAULT_CFG）。</summary>
    internal sealed class BridgeConfig
    {
        public string Bind = "0.0.0.0";
        public int Port = 8765;
        public string Path = "/ws";
        public string DeviceKeyword = "CABLE Input";
        public string Hotkey = "rctrl";
        public string HotkeyMode = "hold";
        public int SampleRate = 16000;
        public int Channels = 1;
        public int BitsPerSample = 16;
        public int Buffers = 8;
        public int TailFlushMs = 250;

        public string ConfigPath = "";
        public bool DryRun;

        public string ListenUrl
        {
            get { return "ws://" + Bind + ":" + Port + Path; }
        }

        public static BridgeConfig Load(string path, Dictionary<string, string> overrides)
        {
            var cfg = new BridgeConfig { ConfigPath = path ?? "" };
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                try
                {
                    var js = new JavaScriptSerializer();
                    var raw = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                    if (raw != null)
                    {
                        Str(raw, "bind", v => cfg.Bind = v);
                        Str(raw, "path", v => cfg.Path = v);
                        Str(raw, "device_keyword", v => cfg.DeviceKeyword = v);
                        Str(raw, "hotkey", v => cfg.Hotkey = v);
                        Str(raw, "hotkey_mode", v => cfg.HotkeyMode = v);
                        Num(raw, "port", v => cfg.Port = v);
                        Num(raw, "sample_rate", v => cfg.SampleRate = v);
                        Num(raw, "channels", v => cfg.Channels = v);
                        Num(raw, "bits_per_sample", v => cfg.BitsPerSample = v);
                        Num(raw, "buffers", v => cfg.Buffers = v);
                        Num(raw, "tail_flush_ms", v => cfg.TailFlushMs = v);
                    }
                }
                catch (Exception ex)
                {
                    throw new Exception("读取配置失败: " + ex.Message);
                }
            }
            string s;
            int n;
            if (overrides.TryGetValue("bind", out s)) cfg.Bind = s;
            if (overrides.TryGetValue("path", out s)) cfg.Path = s;
            if (overrides.TryGetValue("device_keyword", out s)) cfg.DeviceKeyword = s;
            if (overrides.TryGetValue("hotkey", out s)) cfg.Hotkey = s;
            if (overrides.TryGetValue("hotkey_mode", out s)) cfg.HotkeyMode = s;
            if (overrides.TryGetValue("port", out s) && int.TryParse(s, out n)) cfg.Port = n;
            if (overrides.TryGetValue("sample_rate", out s) && int.TryParse(s, out n)) cfg.SampleRate = n;
            if (overrides.TryGetValue("tail_flush_ms", out s) && int.TryParse(s, out n)) cfg.TailFlushMs = n;
            return cfg;
        }

        public void Validate()
        {
            if (Port < 1 || Port > 65535) throw new Exception("端口超出范围: " + Port);
            if (string.IsNullOrEmpty(Path) || Path[0] != '/') throw new Exception("WS path 必须以 / 开头");
            if (HotkeyMode != "hold" && HotkeyMode != "toggle")
                throw new Exception("hotkey_mode 只能是 hold 或 toggle");
            if (SampleRate <= 0 || Channels <= 0 || BitsPerSample <= 0 || Buffers < 2)
                throw new Exception("音频参数不合法");
        }

        private static void Str(Dictionary<string, object> d, string key, Action<string> set)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null) set(Convert.ToString(v));
        }

        private static void Num(Dictionary<string, object> d, string key, Action<int> set)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null)
            {
                int n;
                if (int.TryParse(Convert.ToString(v), out n)) set(n);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using System.Web.Script.Serialization;

namespace AirType
{
    internal sealed class DeviceSnapshot
    {
        public bool Online, Ws, BatteryValid, Usb;
        public string State = "", Level = "";
        public int SenseMv, Mv, Percent;
        public long FreeHeap;
        public DateTime LastSeen = DateTime.MinValue;
    }

    /// <summary>后台线程轮询设备 /api/state（同进程内无跨域问题），结果只写快照供 UI 读取。</summary>
    internal sealed class DeviceStatePoller : IDisposable
    {
        private readonly Func<string> _ipProvider;
        private readonly Thread _thread;
        private readonly ManualResetEvent _stop = new ManualResetEvent(false);
        private readonly DeviceSnapshot _snap = new DeviceSnapshot();
        private readonly object _lock = new object();

        public DeviceStatePoller(Func<string> ipProvider)
        {
            _ipProvider = ipProvider;
            _thread = new Thread(Loop) { IsBackground = true, Name = "AirType.DeviceState" };
        }

        public void Start() { _thread.Start(); }

        public DeviceSnapshot GetSnapshot()
        {
            lock (_lock)
            {
                return new DeviceSnapshot
                {
                    Online = _snap.Online, Ws = _snap.Ws,
                    BatteryValid = _snap.BatteryValid, Usb = _snap.Usb,
                    State = _snap.State, Level = _snap.Level,
                    SenseMv = _snap.SenseMv, Mv = _snap.Mv,
                    Percent = _snap.Percent, FreeHeap = _snap.FreeHeap,
                    LastSeen = _snap.LastSeen
                };
            }
        }

        private void Loop()
        {
            while (!_stop.WaitOne(3000))
            {
                string ip = "";
                try { ip = _ipProvider() ?? ""; } catch { }
                if (ip.Length == 0) continue;
                var s = new DeviceSnapshot();
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create("http://" + ip + "/api/state");
                    req.Method = "GET";
                    req.Timeout = 1500;
                    req.ReadWriteTimeout = 1500;
                    req.KeepAlive = false;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var reader = new StreamReader(resp.GetResponseStream()))
                    {
                        var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                        s.Online = true;
                        s.Ws = Bool(d, "ws");
                        s.State = Str(d, "state");
                        s.FreeHeap = Num(d, "freeHeap");
                        object b;
                        if (d != null && d.TryGetValue("battery", out b))
                        {
                            var bat = b as Dictionary<string, object>;
                            if (bat != null)
                            {
                                s.BatteryValid = Bool(bat, "valid");
                                s.Usb = Bool(bat, "usb");
                                s.SenseMv = Num(bat, "senseMv");
                                s.Mv = Num(bat, "mv");
                                s.Percent = Num(bat, "percent");
                                s.Level = Str(bat, "level");
                            }
                        }
                        s.LastSeen = DateTime.Now;
                    }
                }
                catch { s.Online = false; }
                lock (_lock)
                {
                    _snap.Online = s.Online;
                    if (!s.Online) continue;
                    _snap.Ws = s.Ws; _snap.State = s.State; _snap.FreeHeap = s.FreeHeap;
                    _snap.BatteryValid = s.BatteryValid; _snap.Usb = s.Usb;
                    _snap.SenseMv = s.SenseMv; _snap.Mv = s.Mv;
                    _snap.Percent = s.Percent; _snap.Level = s.Level;
                    _snap.LastSeen = s.LastSeen;
                }
            }
        }

        private static bool Bool(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v is bool) return (bool)v;
            return false;
        }

        private static int Num(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                int n;
                if (int.TryParse(Convert.ToString(v), out n)) return n;
            }
            return 0;
        }

        private static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return Convert.ToString(v);
            return "";
        }

        public void Dispose()
        {
            _stop.Set();
            if (_thread.IsAlive) _thread.Join(500);
        }
    }
}

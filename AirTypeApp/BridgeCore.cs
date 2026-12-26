using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace AirType
{
    internal sealed class BridgeSnapshot
    {
        public bool Running, ClientConnected, DryRun;
        public string DeviceIp = "", State = "未启动", MicDevice = "", Hotkey = "", ListenUrl = "";
        public long Frames, Bytes, Dropped;
        public bool PttDown;
        public string LastStatus = "";
        public string MicKeyword = "";
    }

    /// <summary>桥接会话状态机：START/AUDIO/END/CANCEL → 虚拟麦 + 快捷键 → STATUS/TEXT 回帧。</summary>
    internal sealed class BridgeCore : IDisposable
    {
        private readonly BridgeConfig _cfg;
        private readonly IMic _mic;
        private readonly Hotkey _hotkey;
        private readonly object _hub = new object();
        private readonly ConcurrentQueue<string> _logs = new ConcurrentQueue<string>();
        private readonly List<BridgeSession> _sessions = new List<BridgeSession>();
        private TcpListener _listener;
        private Thread _acceptThread;
        private volatile bool _stopping;
        private BridgeSession _owner;
        private readonly BridgeSnapshot _snap = new BridgeSnapshot();

        public BridgeCore(BridgeConfig cfg)
        {
            _cfg = cfg;
            _mic = cfg.DryRun
                ? (IMic)new NullMic()
                : new VirtualMic(cfg.DeviceKeyword, cfg.SampleRate, cfg.Channels,
                                 cfg.BitsPerSample, cfg.Buffers);
            _hotkey = new Hotkey(cfg.Hotkey, cfg.HotkeyMode, !cfg.DryRun);
            _snap.ListenUrl = cfg.ListenUrl;
            _snap.Hotkey = cfg.Hotkey + "(" + cfg.HotkeyMode + ")";
            _snap.DryRun = cfg.DryRun;
            _snap.MicKeyword = cfg.DeviceKeyword;
            _snap.State = "未启动";
        }

        public string DeviceIp { get { lock (_hub) return _snap.DeviceIp; } }

        public void Log(string msg)
        {
            _logs.Enqueue(DateTime.Now.ToString("HH:mm:ss") + " " + msg);
            string drop;
            while (_logs.Count > 300 && _logs.TryDequeue(out drop)) { }
        }

        public string[] DrainLogs()
        {
            var list = new List<string>();
            string s;
            while (_logs.TryDequeue(out s)) list.Add(s);
            return list.ToArray();
        }

        public BridgeSnapshot GetSnapshot()
        {
            lock (_hub)
            {
                return new BridgeSnapshot
                {
                    Running = _snap.Running,
                    ClientConnected = _snap.ClientConnected,
                    DryRun = _snap.DryRun,
                    DeviceIp = _snap.DeviceIp,
                    State = _snap.State,
                    MicDevice = _snap.MicDevice,
                    Hotkey = _snap.Hotkey,
                    ListenUrl = _snap.ListenUrl,
                    Frames = _snap.Frames,
                    Bytes = _snap.Bytes,
                    Dropped = _snap.Dropped,
                    PttDown = _snap.PttDown,
                    LastStatus = _snap.LastStatus,
                    MicKeyword = _snap.MicKeyword
                };
            }
        }

        public void Start()
        {
            if (_listener != null) return;
            IPAddress addr = _cfg.Bind == "0.0.0.0" ? IPAddress.Any : IPAddress.Parse(_cfg.Bind);
            _listener = new TcpListener(addr, _cfg.Port);
            _listener.Start();
            _stopping = false;
            lock (_hub) { _snap.Running = true; _snap.State = "待机"; }
            _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "AirType.Accept" };
            _acceptThread.Start();
            Log("桥接服务已启动 " + _cfg.ListenUrl);
            Log("虚拟麦关键词=" + _cfg.DeviceKeyword + "  快捷键=" + _cfg.Hotkey +
                "(" + _cfg.HotkeyMode + ")  dry-run=" + _cfg.DryRun);
            Log("搜狗语音输入请把麦克风设为 CABLE Output");
        }

        private void AcceptLoop()
        {
            while (!_stopping)
            {
                TcpClient client;
                try { client = _listener.AcceptTcpClient(); }
                catch (SocketException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (Exception e) { Log("accept 异常: " + e.Message); break; }
                client.ReceiveTimeout = 30000;
                var session = new BridgeSession(this, client);
                lock (_hub) _sessions.Add(session);
                var t = new Thread(() =>
                {
                    try { session.Run(); }
                    catch (Exception e) { Log("会话异常: " + e.Message); }
                    finally
                    {
                        session.Finish();
                        session.Dispose();
                        lock (_hub) { _sessions.Remove(session); RefreshConnected(); }
                    }
                }) { IsBackground = true, Name = "AirType.Session" };
                t.Start();
            }
        }

        private void RefreshConnected()
        {
            _snap.ClientConnected = _sessions.Count > 0;
            if (!_snap.ClientConnected && _snap.State != "未启动") _snap.State = "待机";
        }

        public void Stop()
        {
            if (_listener == null) return;
            _stopping = true;
            try { _listener.Stop(); } catch { }
            List<BridgeSession> copy;
            lock (_hub) { copy = new List<BridgeSession>(_sessions); }
            foreach (var s in copy) { try { s.Close(); } catch { } }
            lock (_hub)
            {
                if (_owner != null) { _hotkey.ForceRelease(); _owner = null; }
                _mic.Close();
                _snap.Running = false;
                _snap.ClientConnected = false;
                _snap.PttDown = false;
                _snap.State = "已停止";
            }
            Log("桥接服务已停止");
            _listener = null;
        }

        public void Dispose() { Stop(); }

        private static string Json(Dictionary<string, object> d)
        {
            return new JavaScriptSerializer().Serialize(d);
        }

        private static byte[] StatusPayload(string state, string text, string message)
        {
            return Encoding.UTF8.GetBytes(Json(new Dictionary<string, object>
                { {"state", state}, {"text", text ?? ""}, {"message", message ?? ""} }));
        }

        private sealed class BridgeSession : IDisposable
        {
            private readonly BridgeCore _core;
            private readonly WsConnection _ws;
            private bool _active;
            private long _frames, _bytes;
            private volatile bool _closing;

            public BridgeSession(BridgeCore core, TcpClient client)
            {
                _core = core;
                _ws = new WsConnection(client, 30000);
            }

            private void Send(byte kind, ushort seq, byte[] payload)
            {
                _ws.SendBinary(Frame.Make(kind, seq, payload));
            }

            private void Status(string state, ushort seq = 0, string message = "")
            {
                Send(Frame.KStatus, seq, StatusPayload(state, "", message));
                _core.Log("STATUS seq=" + seq + " state=" + state + (message.Length > 0 ? " / " + message : ""));
            }

            public void Run()
            {
                try { _ws.Handshake(_core._cfg.Path); }
                catch (Exception e) { _core.Log("握手失败: " + e.Message); return; }

                string ip = "";
                try
                {
                    var ep = _ws.RemoteEndPoint;
                    if (ep != null) ip = ep.Address.ToString();
                }
                catch { }
                lock (_core._hub)
                {
                    if (ip.Length > 0) _core._snap.DeviceIp = ip;
                    _core._snap.ClientConnected = true;
                    _core._snap.State = "待机";
                }
                _core.Log("AirMic 已连接 " + (ip.Length > 0 ? ip : "?"));
                Status("ready");

                try
                {
                    while (!_closing && !_core._stopping)
                    {
                        var msg = _ws.RecvMessage();
                        if (msg.Opcode == 0x8) break;
                        if (msg.Opcode == 0x9) { _ws.SendPong(msg.Payload); continue; }
                        if (msg.Opcode == 0x1 || msg.Opcode != 0x2) continue;
                        byte kind; ushort seq; byte[] body;
                        if (!Frame.Parse(msg.Payload, out kind, out seq, out body))
                        {
                            _core.Log("丢弃非法业务帧 (" + msg.Payload.Length + " bytes)");
                            Status("error", 0, "invalid frame");
                            continue;
                        }
                        Handle(kind, seq, body);
                    }
                }
                catch (EndOfStreamException e) { _core.Log("连接结束: " + e.Message); }
                catch (IOException e) { _core.Log("连接结束: " + e.Message); }
                catch (SocketException e) { _core.Log("连接结束: " + e.Message); }
                catch (Exception e) { _core.Log("会话异常: " + e.Message); }
            }

            private void Handle(byte kind, ushort seq, byte[] body)
            {
                if (kind == Frame.KStart) OnStart(seq, body);
                else if (kind == Frame.KAudio)
                {
                    if (!_active) return;
                    _frames++;
                    _bytes += body.Length;
                    _core._mic.Write(body);
                    lock (_core._hub)
                    {
                        _core._snap.Frames = _frames;
                        _core._snap.Bytes = _bytes;
                        _core._snap.Dropped = _core._mic.Dropped;
                    }
                }
                else if (kind == Frame.KEnd) OnEnd(seq);
                else if (kind == Frame.KCancel) OnCancel(seq);
                else if (kind == Frame.KPing) Send(Frame.KPong, seq, new byte[0]);
            }

            private void OnStart(ushort seq, byte[] body)
            {
                Dictionary<string, object> meta = null;
                try { meta = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(body)); }
                catch { meta = null; }
                meta = meta ?? new Dictionary<string, object>();
                string codec = meta.ContainsKey("codec") ? Convert.ToString(meta["codec"]) : "pcm_s16le";
                int rate = meta.ContainsKey("sample_rate") ? Convert.ToInt32(meta["sample_rate"]) : 16000;
                if (codec != "pcm_s16le") { Status("error", seq, "codec must be pcm_s16le"); return; }
                if (rate != _core._cfg.SampleRate) { Status("error", seq, "sample_rate mismatch"); return; }

                lock (_core._hub)
                {
                    if (_core._owner != null && _core._owner != this)
                    {
                        Status("error", seq, "another PTT session is active");
                        return;
                    }
                    try { _core._mic.Open(); }
                    catch (Exception e)
                    {
                        _core.Log("打开虚拟麦失败: " + e.Message);
                        Status("error", seq, e.Message);
                        return;
                    }
                    _core._owner = this;
                    _active = true;
                    _frames = 0;
                    _bytes = 0;
                    _core._snap.Frames = 0;
                    _core._snap.Bytes = 0;
                    _core._snap.Dropped = 0;
                    _core._snap.PttDown = true;
                    _core._snap.State = "录音中";
                    _core._snap.MicDevice = _core._mic.DeviceName;
                    _core._hotkey.Start();
                }
                _core.Log("PTT 开始 设备=" + (meta.ContainsKey("device") ? Convert.ToString(meta["device"]) : "?") +
                          " 虚拟麦=" + _core._mic.DeviceName + " 快捷键=" + _core._cfg.Hotkey);
                Status("recognizing", seq);
            }

            private void Release()
            {
                lock (_core._hub)
                {
                    if (!_active) return;
                    if (_core._owner == this) _core._owner = null;
                    _active = false;
                    _core._hotkey.ForceRelease();
                    _core._mic.Close();
                    _core._snap.PttDown = false;
                    _core._snap.Dropped = _core._mic.Dropped;
                }
            }

            private void OnEnd(ushort seq)
            {
                if (!_active) { Status("done", seq, "no active utterance"); return; }
                // 尾音播完再松开快捷键，否则搜狗会截掉最后半句。
                _core._mic.Flush(_core._cfg.TailFlushMs);
                _core._hotkey.Stop();
                _core.Log("PTT 结束 frames=" + _frames + " bytes=" + _bytes +
                          " 丢弃=" + _core._mic.Dropped);
                Release();
                lock (_core._hub) { _core._snap.State = "已转交"; _core._snap.LastStatus = "done"; }
                Status("done", seq, "forwarded to Sogou voice input");
                // v1 客户端等 TEXT 才收尾；两帧挤在一个 TCP 段里时客户端 select 会漏读。
                Thread.Sleep(20);
                Send(Frame.KText, seq, new byte[0]);
            }

            private void OnCancel(ushort seq)
            {
                if (_active)
                {
                    _core._mic.Reset();
                    _core._hotkey.Stop();
                    Release();
                }
                lock (_core._hub) { _core._snap.State = "已取消"; _core._snap.LastStatus = "cancelled"; }
                Status("cancelled", seq);
            }

            public void Finish()
            {
                if (_active)
                {
                    _core.Log("异常断开，撤销本次 PTT");
                    _core._hotkey.Stop();
                    _core._hotkey.ForceRelease();
                    _core._mic.Reset();
                    Release();
                }
            }

            public void Close()
            {
                _closing = true;
                _ws.SendClose();
            }

            public void Dispose()
            {
                _ws.Dispose();
                lock (_core._hub) _core.RefreshConnected();
            }
        }
    }
}

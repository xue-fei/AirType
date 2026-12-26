using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace AirType
{
    /// <summary>帧协议 v1：8 字节小端头 + payload，与 ESP32 固件完全一致。</summary>
    internal static class Frame
    {
        public const byte Magic = 0xA1;
        public const byte Version = 0x01;

        public const byte KStart = 0x01;
        public const byte KAudio = 0x02;
        public const byte KEnd = 0x03;
        public const byte KCancel = 0x04;
        public const byte KPing = 0x05;
        public const byte KPong = 0x06;
        public const byte KStatus = 0x81;
        public const byte KText = 0x82;

        public static byte[] Make(byte kind, ushort seq, byte[] payload)
        {
            payload = payload ?? new byte[0];
            var buf = new byte[8 + payload.Length];
            buf[0] = Magic;
            buf[1] = Version;
            buf[2] = kind;
            buf[3] = 0;
            buf[4] = (byte)(seq & 0xFF);
            buf[5] = (byte)((seq >> 8) & 0xFF);
            buf[6] = (byte)(payload.Length & 0xFF);
            buf[7] = (byte)((payload.Length >> 8) & 0xFF);
            Buffer.BlockCopy(payload, 0, buf, 8, payload.Length);
            return buf;
        }

        public static bool Parse(byte[] data, out byte kind, out ushort seq, out byte[] payload)
        {
            kind = 0; seq = 0; payload = new byte[0];
            if (data == null || data.Length < 8) return false;
            if (data[0] != Magic || data[1] != Version) return false;
            int len = data[6] | (data[7] << 8);
            if (len != data.Length - 8) return false;
            kind = data[2];
            seq = (ushort)(data[4] | (data[5] << 8));
            payload = new byte[len];
            Buffer.BlockCopy(data, 8, payload, 0, len);
            return true;
        }
    }

    internal struct WsMessage
    {
        public byte Opcode;
        public byte[] Payload;
    }

    /// <summary>极简 RFC6455 服务端，与 Python 版 WsConnection 行为一致：客户端帧必须带掩码。</summary>
    internal sealed class WsConnection : IDisposable
    {
        private const string Guid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";

        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly byte[] _buf = new byte[4096];
        private int _off, _len;
        private readonly object _sendLock = new object();
        private bool _closed;

        public WsConnection(TcpClient client, int timeoutMs)
        {
            _client = client;
            _stream = client.GetStream();
            _stream.ReadTimeout = timeoutMs;
            _stream.WriteTimeout = timeoutMs;
        }

        private byte[] ReadExact(int n)
        {
            var result = new byte[n];
            int got = 0;
            while (got < n)
            {
                if (_off < _len)
                {
                    int take = Math.Min(n - got, _len - _off);
                    Buffer.BlockCopy(_buf, _off, result, got, take);
                    _off += take;
                    got += take;
                }
                else
                {
                    int r = _stream.Read(_buf, 0, _buf.Length);
                    if (r <= 0) throw new EndOfStreamException("连接已关闭");
                    _len = r;
                    _off = 0;
                }
            }
            return result;
        }

        private byte[] ReadHandshake()
        {
            var acc = new List<byte>();
            while (true)
            {
                acc.Add(ReadExact(1)[0]);
                int c = acc.Count;
                if (c >= 4 && acc[c - 4] == '\r' && acc[c - 3] == '\n' &&
                    acc[c - 2] == '\r' && acc[c - 1] == '\n')
                {
                    acc.RemoveRange(c - 4, 4);
                    return acc.ToArray();
                }
                if (c > 16384) throw new Exception("握手头过长");
            }
        }

        public void Handshake(string expectedPath)
        {
            string head = Encoding.GetEncoding(28591).GetString(ReadHandshake());
            var lines = head.Replace("\r", "").Split('\n');
            var parts = lines[0].Split(' ');
            string path = parts.Length > 1 ? parts[1] : "";
            string key = "";
            foreach (var line in lines)
            {
                int colon = line.IndexOf(':');
                if (colon > 0 && line.Substring(0, colon).Trim().Equals(
                        "Sec-WebSocket-Key", StringComparison.OrdinalIgnoreCase))
                    key = line.Substring(colon + 1).Trim();
            }
            if (path != expectedPath || string.IsNullOrEmpty(key))
            {
                SendRawHttp("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\n\r\n");
                throw new Exception("非法握手 path=" + path);
            }
            string accept;
            using (var sha = SHA1.Create())
            {
                var hash = sha.ComputeHash(Encoding.ASCII.GetBytes(key + Guid));
                accept = Convert.ToBase64String(hash);
            }
            SendRawHttp("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\n" +
                        "Connection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n");
        }

        private void SendRawHttp(string text)
        {
            var b = Encoding.ASCII.GetBytes(text);
            _stream.Write(b, 0, b.Length);
            _stream.Flush();
        }

        public WsMessage RecvMessage()
        {
            byte pendingOpcode = 0;
            var pending = new List<byte>();
            while (true)
            {
                var h = ReadExact(2);
                bool fin = (h[0] & 0x80) != 0;
                byte opcode = (byte)(h[0] & 0x0F);
                long n = h[1] & 0x7F;
                if (n == 126)
                {
                    var e = ReadExact(2);
                    n = (e[0] << 8) | e[1];
                }
                else if (n == 127)
                {
                    var e = ReadExact(8);
                    n = 0;
                    for (int i = 0; i < 8; i++) n = (n << 8) | e[i];
                }
                if (n > 4 * 1024 * 1024) throw new Exception("WS 帧过大");
                bool masked = (h[1] & 0x80) != 0;
                var mask = masked ? ReadExact(4) : null;
                var payload = ReadExact((int)n);
                if (mask != null)
                    for (int i = 0; i < payload.Length; i++) payload[i] ^= mask[i % 4];

                if (opcode == 0x9 || opcode == 0x8 || opcode == 0xA)
                    return new WsMessage { Opcode = opcode, Payload = payload };
                if (opcode != 0 && pendingOpcode != 0) throw new Exception("嵌套分片");
                if (pendingOpcode == 0) pendingOpcode = opcode;
                pending.AddRange(payload);
                if (fin)
                    return new WsMessage { Opcode = pendingOpcode, Payload = pending.ToArray() };
            }
        }

        public void Send(byte opcode, byte[] payload)
        {
            payload = payload ?? new byte[0];
            int n = payload.Length;
            byte[] head;
            if (n < 126)
            {
                head = new byte[2];
                head[0] = (byte)(0x80 | opcode);
                head[1] = (byte)n;
            }
            else if (n < 65536)
            {
                head = new byte[4];
                head[0] = (byte)(0x80 | opcode);
                head[1] = 126;
                head[2] = (byte)(n >> 8);
                head[3] = (byte)(n & 0xFF);
            }
            else
            {
                head = new byte[10];
                head[0] = (byte)(0x80 | opcode);
                head[1] = 127;
                long v = n;
                for (int i = 9; i >= 2; i--) { head[i] = (byte)(v & 0xFF); v >>= 8; }
            }
            lock (_sendLock)
            {
                if (_closed) return;
                _stream.Write(head, 0, head.Length);
                if (n > 0) _stream.Write(payload, 0, n);
                _stream.Flush();
            }
        }

        public IPEndPoint RemoteEndPoint
        {
            get { try { return _client.Client.RemoteEndPoint as IPEndPoint; } catch { return null; } }
        }

        public void SendBinary(byte[] data) { Send(0x2, data); }
        public void SendPong(byte[] data) { Send(0xA, data); }

        public void SendClose()
        {
            try { Send(0x8, new byte[0]); }
            catch { /* 断开时忽略 */ }
        }

        public void Dispose()
        {
            lock (_sendLock) _closed = true;
            try { _stream.Dispose(); } catch { }
            try { _client.Close(); } catch { }
        }
    }
}

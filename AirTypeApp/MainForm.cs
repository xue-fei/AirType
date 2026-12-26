using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace AirType
{
    internal sealed class MainForm : Form
    {
        private static readonly Color OkColor = Color.FromArgb(40, 170, 90);
        private static readonly Color WarnColor = Color.FromArgb(220, 165, 30);
        private static readonly Color BadColor = Color.FromArgb(205, 65, 60);
        private static readonly Color DimColor = Color.FromArgb(150, 150, 150);

        private readonly BridgeCore _core;
        private readonly DeviceStatePoller _device;
        private readonly BridgeConfig _cfg;
        private readonly Timer _timer = new Timer { Interval = 500 };

        private readonly Panel _lampOverall = Lamp();
        private readonly Label _lblOverall = new Label { AutoSize = true };
        private readonly Panel[] _lamps = { Lamp(), Lamp(), Lamp(), Lamp() };
        private readonly Label[] _linkValues = { new Label(), new Label(), new Label(), new Label() };
        private readonly Panel _batteryTrack = new Panel();
        private readonly Panel _batteryFill = new Panel();
        private readonly Label _lblPercent = new Label();
        private readonly Label _lblBatteryDetail = new Label();
        private readonly Label _lblBatteryHint = new Label();
        private readonly Label[] _sessionValues = new Label[7];
        private readonly TextBox _log = new TextBox();

        private static Panel Lamp()
        {
            return new Panel { Size = new Size(11, 11), BackColor = DimColor };
        }

        private static string AppVersion()
        {
            try { return System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3); }
            catch { return "?"; }
        }

        public MainForm(BridgeCore core, DeviceStatePoller device, BridgeConfig cfg)
        {
            _core = core;
            _device = device;
            _cfg = cfg;
            for (int i = 0; i < _sessionValues.Length; i++) _sessionValues[i] = new Label();
            Text = "AirType 语音输入桥接 v" + AppVersion();
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            Size = new Size(460, 620);
            Font = new Font("Microsoft YaHei UI", 9F);
            Icon = SystemIcons.Application;

            int y = 16;
            var title = new Label
            {
                Text = "AirType 语音输入桥接",
                Location = new Point(18, y),
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold)
            };
            Controls.Add(title);
            _lampOverall.Location = new Point(22, y + 40);
            _lblOverall.Location = new Point(42, y + 36);
            _lblOverall.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            Controls.Add(_lampOverall);
            Controls.Add(_lblOverall);
            y += 72;

            var tabs = new TabControl
            {
                Location = new Point(18, y),
                Size = new Size(422, 204),
                Font = new Font("Microsoft YaHei UI", 9F)
            };
            var pageLink = new TabPage("链路状态") { BackColor = SystemColors.Control };
            var pageBat = new TabPage("电池电量") { BackColor = SystemColors.Control };
            var pageSession = new TabPage("会话与配置") { BackColor = SystemColors.Control };
            tabs.TabPages.AddRange(new TabPage[] { pageLink, pageBat, pageSession });
            Controls.Add(tabs);

            string[] names = { "AirMic 设备", "Wi-Fi / WebSocket", "虚拟麦 CABLE Input", "搜狗语音输入（右 Ctrl）" };
            for (int i = 0; i < 4; i++)
            {
                int ly = 12 + i * 30;
                _lamps[i].Location = new Point(14, ly + 5);
                pageLink.Controls.Add(_lamps[i]);
                pageLink.Controls.Add(new Label
                {
                    Text = names[i], Location = new Point(34, ly), Size = new Size(228, 20)
                });
                _linkValues[i].Location = new Point(266, ly);
                _linkValues[i].Size = new Size(138, 20);
                _linkValues[i].TextAlign = ContentAlignment.MiddleRight;
                pageLink.Controls.Add(_linkValues[i]);
            }

            _batteryTrack.Location = new Point(12, 14);
            _batteryTrack.Size = new Size(394, 16);
            _batteryTrack.BackColor = SystemColors.ControlLight;
            _batteryFill.Location = new Point(0, 0);
            _batteryFill.Size = new Size(0, 16);
            _batteryFill.BackColor = OkColor;
            _batteryTrack.Controls.Add(_batteryFill);
            pageBat.Controls.Add(_batteryTrack);
            _lblPercent.Location = new Point(12, 36);
            _lblPercent.Size = new Size(112, 28);
            _lblPercent.Font = new Font("Microsoft YaHei UI", 14F, FontStyle.Bold);
            pageBat.Controls.Add(_lblPercent);
            _lblBatteryDetail.Location = new Point(128, 40);
            _lblBatteryDetail.Size = new Size(280, 20);
            pageBat.Controls.Add(_lblBatteryDetail);
            _lblBatteryHint.Location = new Point(12, 74);
            _lblBatteryHint.Size = new Size(394, 30);
            _lblBatteryHint.ForeColor = SystemColors.ControlDarkDark;
            pageBat.Controls.Add(_lblBatteryHint);

            string[] keys = { "当前状态", "PTT 按键", "本次音频帧", "写入丢弃", "设备 IP", "快捷键", "监听地址" };
            for (int i = 0; i < keys.Length; i++)
            {
                int ly = 8 + i * 22;
                pageSession.Controls.Add(new Label
                {
                    Text = keys[i], Location = new Point(12, ly), Size = new Size(110, 20),
                    ForeColor = SystemColors.ControlDarkDark
                });
                _sessionValues[i].Location = new Point(126, ly);
                _sessionValues[i].Size = new Size(282, 20);
                pageSession.Controls.Add(_sessionValues[i]);
            }
            y += 214;

            var btnCheck = new Button { Text = "环境自检", Location = new Point(18, y), Size = new Size(94, 28) };
            btnCheck.Click += (s, e) => SelfCheck();
            Controls.Add(btnCheck);
            var btnWeb = new Button { Text = "设备网页", Location = new Point(120, y), Size = new Size(94, 28) };
            btnWeb.Click += (s, e) => OpenDevicePage();
            Controls.Add(btnWeb);
            y += 38;

            _log.Location = new Point(18, y);
            _log.Size = new Size(400, 110);
            _log.Multiline = true;
            _log.ReadOnly = true;
            _log.ScrollBars = ScrollBars.Vertical;
            _log.BackColor = SystemColors.Window;
            Controls.Add(_log);

            // 窗口高度按内容自动收敛：写死 Size 会把按钮行和日志框切到客户区外
            ClientSize = new Size(ClientSize.Width, _log.Bottom + 16);

            _timer.Tick += (s, e) => RefreshUi();
            _timer.Start();
            RefreshUi();
        }

        private void SelfCheck()
        {
            var dev = VirtualMic.ListDevices();
            bool hasCable = dev.Exists(n => n.IndexOf(_cfg.DeviceKeyword, StringComparison.OrdinalIgnoreCase) >= 0);
            var b = _core.GetSnapshot();
            var d = _device.GetSnapshot();
            string msg = "虚拟麦 " + _cfg.DeviceKeyword + "：" + (hasCable ? "已安装" : "未找到") + "\n" +
                         "播放设备数：" + dev.Count + "  [" + string.Join(" / ", dev.ToArray()) + "]\n" +
                         "桥接服务：" + (b.Running ? "运行中 " + b.ListenUrl : "未启动") + "\n" +
                         "AirMic 连接：" + (b.ClientConnected ? "已连接" : "未连接") + "\n" +
                         "设备网页：" + (d.Online ? "可达 /api/state" : "不可达（可能在深睡）") + "\n" +
                         "dry-run：" + (b.DryRun ? "是（不写声卡、不注入按键）" : "否");
            AppendLog("环境自检 → " + msg.Replace("\n", " | "));
            MessageBox.Show(this, msg, "环境自检", MessageBoxButtons.OK,
                            hasCable ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }

        private void OpenDevicePage()
        {
            string ip = _core.DeviceIp;
            if (string.IsNullOrEmpty(ip)) { MessageBox.Show(this, "还没有 AirMic 连接过，拿不到设备 IP。", "设备网页"); return; }
            try { Process.Start("http://" + ip + "/"); }
            catch (Exception e) { AppendLog("打开设备网页失败: " + e.Message); }
        }

        private void AppendLog(string text)
        {
            _log.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + text + Environment.NewLine);
            if (_log.TextLength > 16000) _log.Text = _log.Text.Substring(_log.TextLength - 12000);
        }

        private void RefreshUi()
        {
            foreach (var s in _core.DrainLogs()) _log.AppendText("[" + s.Substring(0, 8) + "] " + s.Substring(9) + Environment.NewLine);
            if (_log.TextLength > 16000) _log.Text = _log.Text.Substring(_log.TextLength - 12000);
            var b = _core.GetSnapshot();
            var d = _device.GetSnapshot();

            bool ok = b.Running && b.ClientConnected && d.Online && d.Ws;
            _lampOverall.BackColor = !b.Running ? BadColor : (ok ? OkColor : WarnColor);
            _lblOverall.Text = !b.Running ? "桥接已停止" : (ok ? "正常 · 可以说话" :
                (b.ClientConnected ? "设备未就绪" : "等待 AirMic 连接"));

            SetLink(0, d.Online, d.Online ? (d.State.Length > 0 ? d.State : "在线") : "离线 / 深睡");
            SetLink(1, b.ClientConnected && b.Running, b.ClientConnected ? "已连接 /ws" : "未连接");
            SetLink(2, b.PttDown, b.PttDown ? (b.MicDevice.Length > 0 ? b.MicDevice : "写入中") :
                (b.DryRun ? "dry-run" : b.MicKeyword));
            SetLink(3, b.PttDown, b.PttDown ? b.Hotkey + " 按下" : "待机");

            bool showPercent = d.Online && d.BatteryValid && !d.Usb && d.Percent > 0;
            _lblPercent.Text = showPercent ? d.Percent + "%" : "--";
            int width = showPercent ? (int)(_batteryTrack.Width * Math.Min(100, Math.Max(0, d.Percent)) / 100.0) : 0;
            _batteryFill.Width = width;
            _batteryFill.BackColor = d.Percent < 10 ? BadColor : (d.Percent < 40 ? WarnColor : OkColor);
            _lblBatteryDetail.Text = d.Online
                ? (d.Mv > 0 ? d.Mv + " mV · " + (d.Level.Length > 0 ? d.Level : "未知") : "采样 " + d.SenseMv + " mV")
                : "无数据";
            _lblBatteryHint.Text = !d.Online
                ? "设备网页不可达：可能在深睡、断网或 IP 已变化"
                : (d.Usb ? "插着 USB：充电中，无法测电池百分比" :
                   (!d.BatteryValid ? "读数无效：未接电池或超出量程" :
                    "采样自 GPIO3 分压，误差约 ±0.2V，百分比仅作档位参考"));
            _batteryTrack.BackColor = SystemColors.ControlLight;

            _sessionValues[0].Text = b.State;
            _sessionValues[1].Text = b.PttDown ? "按下（录音中）" : "松开";
            _sessionValues[2].Text = b.Frames + " 帧 / " + (b.Bytes / 1024) + " KB";
            _sessionValues[3].Text = b.Dropped + " 帧";
            _sessionValues[4].Text = (b.DeviceIp.Length > 0 ? b.DeviceIp : "未知") +
                                     (d.Online ? "" : "（离线）");
            _sessionValues[5].Text = b.Hotkey + (b.DryRun ? "  [dry-run]" : "");
            _sessionValues[6].Text = b.ListenUrl;
        }

        private void SetLink(int i, bool on, string text)
        {
            _lamps[i].BackColor = on ? OkColor : DimColor;
            _linkValues[i].Text = text;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // 关闭窗口即停止桥接并退出：Dispose 会断开 WS、关闭虚拟麦并松开右 Ctrl，避免留下悬挂按键。
            _timer.Stop();
            _core.Dispose();
            _device.Dispose();
            base.OnFormClosing(e);
        }
    }
}

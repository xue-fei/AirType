using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace AirType
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            var opts = ParseArgs(args);
            if (opts.ContainsKey("list-devices"))
            {
                var names = VirtualMic.ListDevices();
                MessageBox.Show("waveOut 播放设备：\n\n" +
                    (names.Count == 0 ? "（无）" : string.Join("\n", names.ToArray())),
                    "AirType · 播放设备列表", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string cfgPath;
            if (!opts.TryGetValue("config", out cfgPath))
                cfgPath = FindConfig();

            BridgeConfig cfg;
            try
            {
                cfg = BridgeConfig.Load(cfgPath, opts);
                cfg.Validate();
                cfg.DryRun = opts.ContainsKey("dry-run");
            }
            catch (Exception e)
            {
                MessageBox.Show("配置错误：" + e.Message, "AirType", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            BridgeCore core;
            try { core = new BridgeCore(cfg); }
            catch (Exception e)
            {
                MessageBox.Show("初始化失败：" + e.Message, "AirType", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            try { core.Start(); }
            catch (Exception e)
            {
                core.Log("端口绑定失败 " + cfg.ListenUrl + " —— " + e.Message);
                core.Log("请确认没有另一个 AirType 桥接（Python 版或本程序）占用同一端口。");
            }

            var device = new DeviceStatePoller(() => core.DeviceIp);
            device.Start();
            Application.Run(new MainForm(core, device, cfg));
        }

        private static string FindConfig()
        {
            // 安装版：exe 与 config 同级（{app}\AirType.exe + {app}\config\sogou_bridge.json）。
            // 开发时：exe 在 AirTypeApp\bin\Release\net48，要上溯三级才到 AirTypeApp\config。
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var candidates = new[]
            {
                Path.Combine(baseDir, "config", "sogou_bridge.json"),
                Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "config", "sogou_bridge.json"))
            };
            foreach (var p in candidates) if (File.Exists(p)) return p;
            return "";
        }

        private static Dictionary<string, string> ParseArgs(string[] args)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var switches = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                { "dry-run", "list-devices" };
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (!a.StartsWith("--")) continue;
                string key = a.Substring(2);
                if (switches.Contains(key)) d[key] = "1";
                else if (i + 1 < args.Length && !args[i + 1].StartsWith("--")) d[key] = args[++i];
                else d[key] = "1";
            }
            return d;
        }
    }
}

using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace DeskHud
{
    static class Program
    {
        public static string AppDir;
        public static int IdleThresholdMs = 30000;
        public static bool ForceBatteryFail;

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool GetTokenInformation(IntPtr tokenHandle, int tokenInformationClass, IntPtr tokenInformation, int tokenInformationLength, out int returnLength);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool ConvertSidToStringSid(IntPtr sid, out IntPtr stringSid);
        [DllImport("kernel32.dll")]
        static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")]
        static extern IntPtr LocalFree(IntPtr handle);

        public static void Log(string s)
        {
            try
            {
                string path = Path.Combine(AppDir, "hud.log");
                var fi = new FileInfo(path);
                // Rotate by renaming (never delete): one 2 MB budget per file, and
                // the old content survives as hud-<timestamp>.log.
                if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                {
                    string moved = Path.Combine(AppDir,
                        "hud-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
                    File.Move(path, moved);
                }
                File.AppendAllText(path,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + s + Environment.NewLine);
            }
            catch { }
        }

        /// <summary>低完整性进程不能写 HKCU\...\Run，也不能注册托盘图标。</summary>
        public static bool IsLowIntegrity()
        {
            IntPtr token;
            if (!OpenProcessToken(GetCurrentProcess(), 0x0008, out token)) return false;
            try
            {
                int len;
                GetTokenInformation(token, 25, IntPtr.Zero, 0, out len);
                if (len <= 0) return false;
                IntPtr buf = Marshal.AllocHGlobal(len);
                try
                {
                    if (!GetTokenInformation(token, 25, buf, len, out len)) return false;
                    IntPtr sid = Marshal.ReadIntPtr(buf, 0);
                    IntPtr s;
                    if (!ConvertSidToStringSid(sid, out s)) return false;
                    try
                    {
                        string sidStr = Marshal.PtrToStringUni(s) ?? "";
                        return sidStr.EndsWith("-4096") || sidStr.EndsWith("-2048") || sidStr.EndsWith("-0");
                    }
                    finally { LocalFree(s); }
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            finally { CloseHandle(token); }
        }

        [STAThread]
        static void Main(string[] args)
        {
            AppDir = Path.GetDirectoryName(Application.ExecutablePath);
            if (string.IsNullOrEmpty(AppDir)) AppDir = ".";

            bool aware = false;
            try { aware = SetProcessDpiAwarenessContext(new IntPtr(-4)); } // PER_MONITOR_AWARE_V2
            catch { }
            if (!aware) { try { SetProcessDPIAware(); } catch { } }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) { Log("UI exception: " + e.Exception); };

            if (Array.IndexOf(args, "--idle-test") >= 0) IdleThresholdMs = 2000;
            if (Array.IndexOf(args, "--stale-test") >= 0) ForceBatteryFail = true;

            try
            {
                if (args.Length >= 2 && args[0] == "--preview")
                {
                    float scale = 0f;
                    string theme = null;
                    bool compact = false;
                    bool warn = false;
                    for (int i = 2; i + 1 < args.Length; i++)
                    {
                        if (args[i] == "--scale") float.TryParse(args[i + 1], out scale);
                        if (args[i] == "--theme") theme = args[i + 1];
                    }
                    for (int i = 2; i < args.Length; i++)
                    {
                        if (args[i] == "--compact") compact = true;
                        if (args[i] == "--warn") warn = true;
                    }

                    string outPath = Path.GetFullPath(args[1]);
                    using (var f = new HudForm(true))
                    {
                        f.SetPreviewMode(theme, compact);
                        if (warn) f.SetPreviewWarn(true);
                        f.RenderPreview(outPath, scale);
                    }
                    Log("preview " + outPath + " scale=" + scale + " theme=" + (theme ?? "cfg") + " compact=" + compact);
                    return;
                }

                if (args.Length >= 2 && args[0] == "--capture")
                {
                    CaptureMode(Path.GetFullPath(args[1]));
                    return;
                }

                if (args.Length > 0 && args[0] == "--selftest")
                {
                    SelfTest();
                    return;
                }

                if (args.Length > 0 && args[0] == "--wininfo")
                {
                    Log("wininfo " + HudForm.DescribeForeground());
                    return;
                }

                if (args.Length > 0 && args[0] == "--diagnose")
                {
                    string err;
                    HidBattery.Tracer = delegate(string line) { Log(line); };
                    int? level = HidBattery.Read(0x373B, 0xFF05, out err);
                    Log("USB 1312=" + HidBattery.Wired + " battery=" + (level.HasValue ? level.Value+"%" : "--") + " " + err);
                    double result = PingStats.Read(HudConfig.Load().PingHost, 550);
                    Log("latency=" + result + " ms " + PingStats.Source);
                    return;
                }
                if (args.Length > 0 && args[0] == "--pingtest")
                {
                    for (int i = 0; i < 3; i++)
                        Log("pingtest " + i + " -> " + PingStats.Read(HudConfig.Load().PingHost, 550) + "ms " + PingStats.Source);
                    return;
                }

                if (args.Length > 0 && args[0] == "--icmptest")
                {
                    Log("icmptest -> " + PingStats.IcmpTest(HudConfig.Load().PingHost));
                    return;
                }

                if (args.Length > 0 && args[0] == "--snaptest")
                {
                    var wa = Screen.PrimaryScreen.WorkingArea;
                    int w = 453, h = 627;
                    int right = wa.Right - w;
                    int bottom = wa.Bottom - h;
                    var cases = new Rectangle[]
                    {
                        new Rectangle(wa.Right - 10, bottom - 10, w, h),   // 越界右侧/底部
                        new Rectangle(right - 37, bottom - 20, w, h),      // 距右边 37（应吸）
                        new Rectangle(wa.Left + 84, wa.Top + 48, w, h),    // 距边 84/48，不应吸
                        new Rectangle(wa.Left + 5, wa.Top - 20, w, h),     // 越界左上
                        new Rectangle(right - 10, bottom - 10, w, h)       // 正好右/下边距
                    };
                    foreach (var b in cases)
                        Log("snaptest " + b + " -> " + HudForm.SnapPoint(wa, b, 36, 15));
                    return;
                }

                bool created;
                using (var mutex = new Mutex(true, "DeskHud_SingleInstance", out created))
                {
                    if (!created) { Log("another instance is running, exit"); return; }
                    Application.Run(new HudForm(false));
                }
            }
            catch (Exception ex)
            {
                Log("fatal: " + ex);
            }
        }

        static void CaptureMode(string path)
        {
            var form = new HudForm(false);
            var timer = new System.Windows.Forms.Timer();
            timer.Interval = 4500;

            timer.Tick += delegate
            {
                timer.Stop();
                try
                {
                    Rectangle r = form.Bounds;
                    int pad = 26;
                    var src = new Rectangle(r.Left - pad, r.Top - pad, r.Width + pad * 2, r.Height + pad * 2);
                    Rectangle scr = Screen.PrimaryScreen.Bounds;
                    src.Intersect(scr);

                    using (var bmp = new Bitmap(src.Width, src.Height))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.CopyFromScreen(src.Location, Point.Empty, src.Size);
                        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                    }
                    Log("capture saved " + path + " form=" + r + " src=" + src);
                }
                catch (Exception ex)
                {
                    Log("capture fail: " + ex.Message);
                }
                form.Close();
            };

            form.Shown += delegate { timer.Start(); };
            using (timer) Application.Run(form);
        }

        static void SelfTest()
        {
            double cpu1 = SystemStats.CpuPercent();
            Thread.Sleep(500);
            double cpu2 = SystemStats.CpuPercent();
            double used, total, pct;
            SystemStats.Memory(out used, out total, out pct);
            double inBps, outBps;
            SystemStats.NetRates(out inBps, out outBps);
            Thread.Sleep(1000);
            SystemStats.NetRates(out inBps, out outBps);

            string err = "";
            int? battery = null;
            try { battery = HidBattery.Read(0x373B, 0xFF05, out err); }
            catch (Exception ex) { err = ex.Message; }

            double gpuPct, vramUsed, vramTotal, gpuTemp, gpuPower;
            int gpuFan;
            bool gpuOk = GpuStats.Read(out gpuPct, out vramUsed, out vramTotal, out gpuTemp, out gpuPower, out gpuFan);

            Log(string.Format(
                "selftest cpu={0:0.0}/{1:0.0}% mem={2:0.0}/{3:0.0}GB {4:0}% net={5:0}B/s {6:0}B/s battery={7} err={8} scale={9} low={10} gpu={11} {12:0}% vram={13:0.0}/{14:0.0}GB temp={15:0} power={16:0}W fan={17}",
                cpu1, cpu2, used, total, pct, inBps, outBps,
                battery.HasValue ? battery.Value.ToString() : "null", err,
                HudForm.DetectScale(), IsLowIntegrity(),
                gpuOk ? "ok" : "na", gpuPct, vramUsed, vramTotal, gpuTemp, gpuPower, gpuFan));
        }
    }
}

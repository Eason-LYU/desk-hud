using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DeskHud
{
    /// <summary>
    /// 右下角常驻 HUD：时钟 / 鼠标电量 / CPU / 内存 / 网络 / 邮件日报待办。
    /// 低权限（沙盒）环境不能注册托盘图标，所以用无边框悬浮窗；不抢焦点、不占任务栏。
    /// </summary>
    class HudForm : Form
    {
        [DllImport("user32.dll")]
        static extern uint GetDpiForSystem();
        [DllImport("user32.dll")]
        static extern uint GetDpiForWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")]
        static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")]
        static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
        [DllImport("user32.dll")]
        static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

        const float BaseW = 302f;
        const float BaseH = 404f;
        const float PAD = 18f;

        // 主题色：ApplyTheme 按深/浅覆盖
        static Color BgTop = Color.FromArgb(28, 29, 35);
        static Color BgBottom = Color.FromArgb(18, 19, 24);
        static Color BorderCol = Color.FromArgb(45, 47, 56);
        static Color DividerCol = Color.FromArgb(34, 36, 43);
        static Color TextPrimary = Color.FromArgb(239, 241, 245);
        static Color TextSecondary = Color.FromArgb(151, 156, 168);
        static Color TextDim = Color.FromArgb(100, 105, 117);
        static Color TrackCol = Color.FromArgb(35, 37, 44);
        static Color HighlightCol = Color.FromArgb(16, 255, 255, 255);
        static Color WarnCol = Color.FromArgb(243, 201, 105);
        static Color ChipBg = Color.FromArgb(38, 40, 48);
        static Color ChipFg = Color.FromArgb(155, 161, 173);
        static Color ChipRedBg = Color.FromArgb(56, 32, 36);
        static Color ChipRedFg = Color.FromArgb(255, 158, 158);
        static Color ChipAmberBg = Color.FromArgb(54, 46, 28);
        static Color ChipAmberFg = Color.FromArgb(243, 201, 105);
        static Color TodoTitle2 = Color.FromArgb(210, 214, 222);
        static Color BatteryHi = Color.FromArgb(74, 222, 128);
        static Color BatteryMid = Color.FromArgb(245, 185, 66);
        static Color BatteryLow = Color.FromArgb(242, 109, 109);
        static readonly Color AccentCpu = Color.FromArgb(76, 194, 255);
        static readonly Color AccentMem = Color.FromArgb(167, 139, 250);
        static readonly Color AccentGpu = Color.FromArgb(246, 164, 74);
        static readonly Color AccentVram = Color.FromArgb(45, 212, 191);
        static readonly Color AccentPing = Color.FromArgb(52, 211, 153);
        static readonly Color AccentNetIn = Color.FromArgb(91, 168, 255);
        static readonly Color AccentNetOut = Color.FromArgb(244, 114, 182);

        readonly bool _preview;
        readonly HudConfig _cfg;
        float _scale;

        System.Windows.Forms.Timer _timer;
        int _tick, _deviceGeneration;
        System.Windows.Forms.Timer _raise;
        Font _menuFont;

        int? _battery;
        string _batteryErr = "";
        DateTime _batteryAt = DateTime.MinValue;
        bool _batteryBusy, _wired;
        bool? _lastLoggedWired;
        string _pingSource = "";

        bool _pingOk;
        double _pingMs = -1;
        double _pingJitter;
        bool _pingBusy;
        readonly List<double> _pingHist = new List<double>();

        double _cpu;
        double _memPct, _memUsedGb, _memTotalGb;
        bool _gpuOk;
        double _gpuPct, _gpuUsedGb, _gpuTotalGb, _gpuTemp;
        double _gpuPowerW;
        int _gpuFanPct = -1;
        bool _compact;
        bool _autoCompact;
        bool _focusEnabled = true;
        bool _lowPower;
        bool _previewWarn;
        string _theme = "dark";
        int _layoutH;
        int _fsSamples;
        int _fsOffSamples;
        bool _manualOverride;
        bool _overrideFs;
        string _fsClass = "";
        string _fsTitle = "";
        DateTime _lastTodos = DateTime.MinValue;
        DateTime _lastBattery = DateTime.MinValue;
        int _lastLowRefresh;
        System.Windows.Forms.Timer _logTimer;
        string _logHour = "";

        // 平滑动画与趋势
        bool _animInit;
        double _anCpu, _anMemPct, _anMemUsed, _anGpu, _anVramUsed, _anBattery = -1;
        int _blinkPhase = -1;
        System.Windows.Forms.Timer _animTimer;
        readonly List<double> _histCpu = new List<double>();
        readonly List<double> _histGpu = new List<double>();
        double _netIn, _netOut;
        readonly List<double> _histIn = new List<double>();
        readonly List<double> _histOut = new List<double>();

        List<TodoItem> _todos = new List<TodoItem>();
        int _openCount;
        string _todoErr = "";

        Font _fClock, _fDate, _fWeek, _fLabel, _fValue, _fBig, _fTodo, _fChip, _fTiny;
        ToolTip _tip;
        ToolStripMenuItem _opMenu, _topMenu, _themeMenu, _compactMenu, _focusMenu, _logMenu;
        bool _dragging;
        Point _dragOffset;

        public HudForm(bool preview)
        {
            _preview = preview;
            _cfg = HudConfig.Load();
            _theme = _cfg.Theme;
            _compact = _cfg.Compact;
            _focusEnabled = _cfg.FocusMode;
            if (_cfg.BatteryLevel >= 0)
            {
                _battery = _cfg.BatteryLevel;
                DateTime savedAt;
                if (DateTime.TryParse(_cfg.BatteryAt, out savedAt)) _batteryAt = savedAt;
            }
            ApplyTheme();
            _scale = preview ? 1f : DetectScale();

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = BgBottom;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Opacity = Clamp(_cfg.Opacity, 0.75, 1.0);

            RebuildFonts();
            _layoutH = LayoutHeight();
            ClientSize = new Size(S(BaseW), S(_layoutH));
            PlaceWindow();
            UpdateRegion();

            if (!preview)
            {
                _tip = new ToolTip();
                BuildMenu();

                MouseDown += OnMouseDownH;
                MouseMove += OnMouseMoveH;
                MouseUp += OnMouseUpH;
                DoubleClick += delegate { RefreshAll(); };

                _timer = new System.Windows.Forms.Timer();
                _timer.Interval = 1000;
                _timer.Tick += OnTick;

                _animTimer = new System.Windows.Forms.Timer();
                _animTimer.Interval = 33;
                _animTimer.Tick += OnAnimTick;

                _logTimer = new System.Windows.Forms.Timer();
                // 秒数先夹到 1–3600 再乘 1000；直接 Math.Max(1, x) * 1000 在 x > 2147483 时溢出成负数，
                // Timer.Interval 会抛 ArgumentOutOfRangeException，整个 HUD 起不来。
                int logSecs = _cfg.MetricsIntervalSec;
                if (logSecs < 1) logSecs = 1;
                if (logSecs > 3600) logSecs = 3600;
                _cfg.MetricsIntervalSec = logSecs;
                _logTimer.Interval = logSecs * 1000;
                _logTimer.Tick += delegate { LogSample(); };
            }
        }

        // ---------- 基础 ----------

        public static float DetectScale()
        {
            try
            {
                uint dpi = GetDpiForSystem();
                if (dpi >= 96) return dpi / 96f;
            }
            catch { }
            return 1f;
        }

        void ApplyTheme()
        {
            if (_theme == "light")
            {
                BgTop = Color.FromArgb(248, 249, 251);
                BgBottom = Color.FromArgb(235, 237, 242);
                BorderCol = Color.FromArgb(203, 208, 217);
                DividerCol = Color.FromArgb(220, 224, 231);
                TextPrimary = Color.FromArgb(26, 28, 33);
                TextSecondary = Color.FromArgb(92, 98, 108);
                TextDim = Color.FromArgb(130, 136, 146);
                TrackCol = Color.FromArgb(216, 220, 227);
                HighlightCol = Color.FromArgb(36, 0, 0, 0);
                WarnCol = Color.FromArgb(176, 100, 10);
                ChipBg = Color.FromArgb(232, 235, 240);
                ChipFg = Color.FromArgb(70, 76, 86);
                ChipRedBg = Color.FromArgb(252, 230, 230);
                ChipRedFg = Color.FromArgb(176, 42, 36);
                ChipAmberBg = Color.FromArgb(253, 243, 216);
                ChipAmberFg = Color.FromArgb(140, 96, 10);
                TodoTitle2 = Color.FromArgb(60, 66, 76);
                BatteryHi = Color.FromArgb(34, 160, 84);
                BatteryMid = Color.FromArgb(201, 130, 20);
                BatteryLow = Color.FromArgb(212, 70, 63);
            }
            else
            {
                BgTop = Color.FromArgb(28, 29, 35);
                BgBottom = Color.FromArgb(18, 19, 24);
                BorderCol = Color.FromArgb(45, 47, 56);
                DividerCol = Color.FromArgb(34, 36, 43);
                TextPrimary = Color.FromArgb(239, 241, 245);
                TextSecondary = Color.FromArgb(151, 156, 168);
                TextDim = Color.FromArgb(100, 105, 117);
                TrackCol = Color.FromArgb(35, 37, 44);
                HighlightCol = Color.FromArgb(16, 255, 255, 255);
                WarnCol = Color.FromArgb(243, 201, 105);
                ChipBg = Color.FromArgb(38, 40, 48);
                ChipFg = Color.FromArgb(155, 161, 173);
                ChipRedBg = Color.FromArgb(56, 32, 36);
                ChipRedFg = Color.FromArgb(255, 158, 158);
                ChipAmberBg = Color.FromArgb(54, 46, 28);
                ChipAmberFg = Color.FromArgb(243, 201, 105);
                TodoTitle2 = Color.FromArgb(210, 214, 222);
                BatteryHi = Color.FromArgb(74, 222, 128);
                BatteryMid = Color.FromArgb(245, 185, 66);
                BatteryLow = Color.FromArgb(242, 109, 109);
            }
            BackColor = BgBottom;
        }

        bool CompactActive { get { return _compact || _autoCompact; } }

        int LayoutHeight()
        {
            float h = 104f;
            if (!CompactActive) h += 38f + 31f;   // CPU(带趋势) + 内存
            h += 38f + 31f;                       // GPU(带趋势) + 显存
            if (!CompactActive) h += 42f;         // 网络 + sparkline
            h += 38f;                             // 延迟 + 趋势
            h += CompactActive ? 37f : 134f;
            return (int)Math.Round(h);
        }

        static double Clamp(double v, double min, double max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        int S(float v)
        {
            return (int)Math.Round(v * _scale);
        }

        RectangleF RF(float x, float y, float w, float h)
        {
            return new RectangleF(x * _scale, y * _scale, w * _scale, h * _scale);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80;        // WS_EX_TOOLWINDOW
                cp.ExStyle |= 0x08000000;  // WS_EX_NOACTIVATE
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UpdateRegion();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateRegion();
        }

        void UpdateRegion()
        {
            int w = ClientSize.Width, h = ClientSize.Height;
            if (w <= 0 || h <= 0) return;
            using (var path = RoundRect(new RectangleF(0, 0, w, h), S(14)))
            {
                Region = new Region(path);
            }
        }

        void PlaceWindow()
        {
            var wa = Screen.PrimaryScreen.WorkingArea;
            bool saved = _cfg.X != int.MinValue && _cfg.Y != int.MinValue;
            if (saved)
            {
                var probe = new Point(_cfg.X + S(20), _cfg.Y + S(20));
                var r = new Rectangle(_cfg.X, _cfg.Y, Width, Height);
                if (!wa.IntersectsWith(r) || !wa.Contains(probe)) saved = false;
            }

            if (saved) Location = new Point(_cfg.X, _cfg.Y);
            else Location = new Point(wa.Right - Width - S(16), wa.Bottom - Height - S(14));

            // 面板变高后把位置拉回工作区；边距与吸附一致（10），避免把贴边的位置又推回去
            int x = Math.Max(wa.Left, Math.Min(Location.X, wa.Right - Width - S(10)));
            int y = Math.Max(wa.Top, Math.Min(Location.Y, wa.Bottom - Height - S(10)));
            Location = new Point(x, y);

            if (!_preview)
                Program.Log("place wa=" + wa + " size=" + Size + " -> " + Location);
        }

        void RebuildFonts()
        {
            DisposeFonts();
            _fClock = new Font("Segoe UI Light", 31f * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
            _fDate = new Font("Microsoft YaHei UI", 11f * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
            _fWeek = new Font("Microsoft YaHei UI", 9.5f * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
            _fLabel = new Font("Microsoft YaHei UI", 10.5f * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
            _fValue = new Font("Microsoft YaHei UI", 11.5f * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
            _fBig = new Font("Segoe UI", 20f * _scale, FontStyle.Bold, GraphicsUnit.Pixel);
            _fTodo = new Font("Microsoft YaHei UI", 11f * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
            _fChip = new Font("Microsoft YaHei UI", 9f * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
            _fTiny = new Font("Microsoft YaHei UI", 8.5f * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
        }

        void DisposeFonts()
        {
            if (_fClock != null) _fClock.Dispose();
            if (_fDate != null) _fDate.Dispose();
            if (_fWeek != null) _fWeek.Dispose();
            if (_fLabel != null) _fLabel.Dispose();
            if (_fValue != null) _fValue.Dispose();
            if (_fBig != null) _fBig.Dispose();
            if (_fTodo != null) _fTodo.Dispose();
            if (_fChip != null) _fChip.Dispose();
            if (_fTiny != null) _fTiny.Dispose();
        }

        // ---------- 绘制 ----------

        protected override void WndProc(ref Message m)
        {
            // WM_DPICHANGED：系统会给出一个“建议矩形”，WinForms 会直接采用，
            // 导致真正尺寸和 _scale 脱节（面板被裁）。这里拦下来，统一交给 CheckScale。
            if (m.Msg == 0x0219 && !_preview) {
                _deviceGeneration++;
                _lastBattery = DateTime.MinValue;
            }
            if (m.Msg == 0x02E0)
            {
                m.Result = IntPtr.Zero;
                if (!_preview) CheckScale(true);
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // A transient GDI+ failure while the window is moved/resized (the
            // 2026-10-22 ArgumentException out of CheckErrorStatus) must not crash
            // the HUD: log it and let the next paint redraw.
            try { Render(e.Graphics); }
            catch (ArgumentException ex) { Program.Log("paint: " + ex.Message); }
            catch (Exception ex) { Program.Log("paint: " + ex.Message); }
        }

        void Render(Graphics g)
        {
            int w = ClientSize.Width, h = ClientSize.Height;
            if (w <= 1 || h <= 1) return;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            using (var path = RoundRect(new RectangleF(0, 0, w, h), S(14)))
            using (var bg = new LinearGradientBrush(new RectangleF(0, 0, w, h), BgTop, BgBottom, 90f))
            {
                g.FillPath(bg, path);
            }

            // 顶部内高光
            using (var pen = new Pen(HighlightCol, 1f))
                g.DrawLine(pen, S(16), 1.5f, w - S(16), 1.5f);

            // 描边
            using (var path = RoundRect(new RectangleF(0.5f, 0.5f, w - 1f, h - 1f), S(14)))
            using (var pen = new Pen(BorderCol, 1f))
            {
                g.DrawPath(pen, path);
            }

            DrawHeader(g);
            DrawBattery(g);

            float y = 104f;
            if (!CompactActive)
            {
                DrawCpu(g, y); y += 38f;
                DrawMem(g, y); y += 31f;
            }
            DrawGpu(g, y); y += 38f;
            DrawVram(g, y); y += 31f;
            if (!CompactActive)
            {
                DrawNet(g, y); y += 42f;
            }
            DrawPing(g, y); y += 38f;
            Divider(g, y);

            if (CompactActive) DrawHint(g, y + 10f);
            else DrawTodos(g, y);
        }

        void DrawHeader(Graphics g)
        {
            DateTime now = DateTime.Now;
            Txt(g, now.ToString("HH:mm"), _fClock, TextPrimary, RF(PAD - 2, 4, 210, 42),
                StringAlignment.Near, StringAlignment.Center, false);
            Txt(g, now.Month + "月" + now.Day + "日", _fDate, TextSecondary,
                RF(BaseW - PAD - 130, 12, 130, 15), StringAlignment.Far, StringAlignment.Center, false);
            Txt(g, WeekdayCn(now.DayOfWeek), _fWeek, TextDim,
                RF(BaseW - PAD - 130, 29, 130, 14), StringAlignment.Far, StringAlignment.Center, false);
            Divider(g, 58);
        }

        void DrawBattery(Graphics g)
        {
            bool ok = _battery.HasValue;
            int level = ok ? _battery.Value : 0;
            bool stale = BatteryStale;
            bool low = ok && level <= 20;
            bool blinkOff = low && !stale && ((Environment.TickCount / 500) % 2) != 0;
            double shown = ok ? (_anBattery >= 0 ? _anBattery : level) : 0;

            Color barCol = ok ? BatteryColor(level) : Color.FromArgb(70, 72, 82);
            if (stale) barCol = Color.FromArgb(150, barCol);

            Color valCol;
            if (!ok) valCol = TextDim;
            else if (low) valCol = blinkOff ? Color.FromArgb(150, BatteryLow) : BatteryLow;
            else valCol = stale ? TextSecondary : TextPrimary;

            string batLabel = stale && _batteryAt != DateTime.MinValue
                ? "鼠标电量 · " + _batteryAt.ToString("HH:mm")
                : "鼠标电量";
            if (_wired) batLabel = "鼠标 · USB 有线";
            Txt(g, batLabel, _fLabel, low ? BatteryLow : TextSecondary, RF(PAD, 64, 150, 15),
                StringAlignment.Near, StringAlignment.Center, false);
            Txt(g, ok ? Math.Round(shown) + "%" : (_wired ? "USB" : "--"), _fBig, valCol,
                RF(BaseW - PAD - 96, 57, 96, 28), StringAlignment.Far, StringAlignment.Center, false);
            Bar(g, RF(PAD, 88, BaseW - 2 * PAD, 5), shown, barCol);
        }

        void DrawCpu(Graphics g, float y)
        {
            Txt(g, "CPU", _fLabel, TextSecondary, RF(PAD, y, 80, 15),
                StringAlignment.Near, StringAlignment.Center, false);
            Txt(g, Math.Round(_anCpu) + "%", _fValue, TextPrimary, RF(BaseW - PAD - 120, y, 120, 15),
                StringAlignment.Far, StringAlignment.Center, false);
            Bar(g, RF(PAD, y + 19, BaseW - 2 * PAD, 3), _anCpu, AccentCpu);
            DrawTrend(g, RF(PAD, y + 24, BaseW - 2 * PAD, 10), _histCpu, 0, AccentCpu);
        }

        void DrawMem(Graphics g, float y)
        {
            bool hot = _memTotalGb > 0.1 && _memPct >= 90;
            string memText = _memTotalGb > 0.1
                ? string.Format("{0:0}%  ·  {1:0.0}/{2:0.0} GB", _anMemPct, _anMemUsed, _memTotalGb)
                : "--";
            Txt(g, "内存", _fLabel, TextSecondary, RF(PAD, y, 80, 15),
                StringAlignment.Near, StringAlignment.Center, false);
            Txt(g, memText, _fValue, hot ? BatteryLow : TextPrimary, RF(BaseW - PAD - 190, y, 190, 15),
                StringAlignment.Far, StringAlignment.Center, false);
            Bar(g, RF(PAD, y + 19, BaseW - 2 * PAD, 3), _anMemPct, hot ? BatteryLow : AccentMem);
        }

        void DrawGpu(Graphics g, float y)
        {
            bool hot = _gpuOk && _gpuTemp >= 85;
            string gpuText;
            if (_gpuOk)
            {
                gpuText = string.Format("{0:0}%", _anGpu);
                if (_gpuTemp >= 0) gpuText += string.Format("  ·  {0:0}°C", _gpuTemp);
                if (_gpuPowerW > 0) gpuText += string.Format("  ·  {0:0}W", _gpuPowerW);
                if (_gpuFanPct > 0) gpuText += string.Format("  ·  风扇{0}%", _gpuFanPct);
            }
            else
            {
                gpuText = "--";
            }
            Txt(g, "GPU", _fLabel, TextSecondary, RF(PAD, y, 80, 15),
                StringAlignment.Near, StringAlignment.Center, false);
            Txt(g, gpuText, _fValue, hot ? BatteryLow : TextPrimary, RF(BaseW - PAD - 230, y, 230, 15),
                StringAlignment.Far, StringAlignment.Center, false);
            Bar(g, RF(PAD, y + 19, BaseW - 2 * PAD, 3), _gpuOk ? _anGpu : 0, AccentGpu);
            DrawTrend(g, RF(PAD, y + 24, BaseW - 2 * PAD, 10), _histGpu, 0, AccentGpu);
        }

        void DrawVram(Graphics g, float y)
        {
            double vramPct = (_gpuOk && _gpuTotalGb > 0.01) ? _anVramUsed / _gpuTotalGb * 100.0 : 0;
            string vramText = (_gpuOk && _gpuTotalGb > 0.01)
                ? string.Format("{0:0.0}/{1:0.0} GB", _anVramUsed, _gpuTotalGb)
                : "--";
            Txt(g, "显存", _fLabel, TextSecondary, RF(PAD, y, 80, 15),
                StringAlignment.Near, StringAlignment.Center, false);
            Txt(g, vramText, _fValue, TextPrimary, RF(BaseW - PAD - 190, y, 190, 15),
                StringAlignment.Far, StringAlignment.Center, false);
            Bar(g, RF(PAD, y + 19, BaseW - 2 * PAD, 3), vramPct, AccentVram);
        }

        void DrawNet(Graphics g, float y)
        {
            Txt(g, "网络", _fLabel, TextSecondary, RF(PAD, y, 80, 15),
                StringAlignment.Near, StringAlignment.Center, false);
            Txt(g, "↓ " + FmtRate(_netIn) + "    ↑ " + FmtRate(_netOut), _fValue, TextPrimary,
                RF(BaseW - PAD - 200, y, 200, 15), StringAlignment.Far, StringAlignment.Center, false);
            DrawSpark(g, RF(PAD, y + 20, BaseW - 2 * PAD, 16));
        }

        void DrawPing(Graphics g, float y)
        {
            string text;
            Color col;
            if (_pingOk)
            {
                text = string.Format("{0:0} ms", _pingMs);
                if (_pingJitter >= 0.5) text += string.Format("  ·  ±{0:0}", _pingJitter);
                col = _pingMs <= 50 ? AccentPing : (_pingMs <= 100 ? WarnCol : BatteryLow);
            }
            else
            {
                text = "超时";
                col = BatteryLow;
            }

            Txt(g, _pingSource.StartsWith("TCP") ? "延迟 TCP" : "延迟", _fLabel, TextSecondary, RF(PAD, y, 80, 15),
                StringAlignment.Near, StringAlignment.Center, false);
            Txt(g, text, _fValue, col, RF(BaseW - PAD - 190, y, 190, 15),
                StringAlignment.Far, StringAlignment.Center, false);
            DrawTrend(g, RF(PAD, y + 24, BaseW - 2 * PAD, 10), _pingHist, 0, AccentPing);
        }

        void DrawTrend(Graphics g, RectangleF r, List<double> data, double fixedMax, Color color)
        {
            if (data == null || data.Count < 2) return;
            int n = data.Count;

            double max = fixedMax;
            if (max <= 0)
            {
                max = 20;
                for (int i = 0; i < n; i++) if (data[i] > max) max = data[i];
                max *= 1.15;
            }

            var pts = new PointF[n];
            for (int i = 0; i < n; i++)
            {
                float x = r.Left + r.Width * i / (n - 1);
                double v = Math.Min(Math.Max(data[i], 0), max) / max;
                pts[i] = new PointF(x, (float)(r.Bottom - v * r.Height));
            }

            var fill = new PointF[n + 2];
            fill[0] = new PointF(r.Left, r.Bottom);
            for (int i = 0; i < n; i++) fill[i + 1] = pts[i];
            fill[n + 1] = new PointF(r.Right, r.Bottom);

            using (var br = new LinearGradientBrush(new RectangleF(r.Left, r.Top, r.Width, r.Height),
                Color.FromArgb(70, color), Color.FromArgb(8, color), 90f))
            {
                g.FillPolygon(br, fill);
            }
            using (var pen = new Pen(color, Math.Max(1f, 1.2f * _scale)))
                g.DrawLines(pen, pts);

            float dot = Math.Max(1.6f, 1.8f * _scale);
            using (var br = new SolidBrush(color))
                g.FillEllipse(br, pts[n - 1].X - dot, pts[n - 1].Y - dot, dot * 2, dot * 2);
        }

        void DrawTodos(Graphics g, float top)
        {
            float headY = top + 7f;
            Txt(g, "待办", _fLabel, TextSecondary, RF(PAD, headY, 60, 14),
                StringAlignment.Near, StringAlignment.Center, false);
            if (_openCount > 0)
            {
                bool urgent = false;
                if (_todos != null)
                {
                    for (int i = 0; i < _todos.Count; i++)
                    {
                        if (!_todos[i].Due.HasValue) continue;
                        if ((_todos[i].Due.Value.Date - DateTime.Today).Days <= 1) { urgent = true; break; }
                    }
                }
                Txt(g, "共 " + _openCount + " 条未完成", _fTiny,
                    urgent ? WarnCol : TextDim,
                    RF(BaseW - PAD - 160, headY, 160, 14), StringAlignment.Far, StringAlignment.Center, false);
            }

            int y = (int)(top + 26f);
            if (!string.IsNullOrEmpty(_todoErr))
            {
                Txt(g, _todoErr, _fTodo, Color.FromArgb(190, 132, 122), RF(PAD, y + 4, BaseW - 2 * PAD, 20),
                    StringAlignment.Near, StringAlignment.Center, true);
            }
            else if (_todos == null || _todos.Count == 0)
            {
                Txt(g, "暂无未完成待办", _fTodo, TextDim, RF(PAD, y + 4, BaseW - 2 * PAD, 20),
                    StringAlignment.Near, StringAlignment.Center, false);
            }
            else
            {
                int rows = Math.Min(3, _todos.Count);
                for (int i = 0; i < rows; i++)
                {
                    TodoItem t = _todos[i];
                    string chipText;
                    Color chipBg, chipFg;
                    DueChip(t, out chipText, out chipBg, out chipFg);

                    RectangleF chip = RF(PAD, y + 4, 42, 17);
                    FillRound(g, chip, S(4.5f), chipBg);
                    Txt(g, chipText, _fChip, chipFg, chip, StringAlignment.Center, StringAlignment.Center, false);

                    Txt(g, t.Title, _fTodo, i == 0 ? TextPrimary : TodoTitle2,
                        RF(PAD + 50, y, BaseW - PAD - (PAD + 50), 25),
                        StringAlignment.Near, StringAlignment.Center, true);
                    y += 25;
                }
            }

            DrawHint(g, top + 107f);
        }

        void DrawHint(Graphics g, float y)
        {
            string warn = BuildWarning();
            if (!string.IsNullOrEmpty(warn))
            {
                Txt(g, warn, _fTiny, WarnCol, RF(PAD, y, BaseW - 2 * PAD, 14),
                    StringAlignment.Near, StringAlignment.Center, true);
            }
            else
            {
                Txt(g, "右键 → 打开待办文件", _fTiny, TextDim, RF(PAD, y, BaseW - 2 * PAD, 14),
                    StringAlignment.Near, StringAlignment.Center, false);
            }
        }

        string BuildWarning()
        {
            var parts = new List<string>();
            if (_battery.HasValue && _battery.Value <= 20 && !BatteryStale) parts.Add("鼠标电量 " + _battery.Value + "%");
            if (_memTotalGb > 0.1 && _memPct >= 90) parts.Add("内存 " + Math.Round(_memPct) + "%");
            if (_gpuOk && _gpuTemp >= 85) parts.Add("GPU " + Math.Round(_gpuTemp) + "°C");
            if (parts.Count == 0) return null;
            return "⚠ " + string.Join(" · ", parts.ToArray());
        }

        bool BatteryStale
        {
            get
            {
                if (!_battery.HasValue) return false;
                if (_batteryAt == DateTime.MinValue) return true;
                return (DateTime.Now - _batteryAt).TotalMinutes > 5;
            }
        }

        void DrawSpark(Graphics g, RectangleF r)
        {
            int n = _histIn.Count;
            if (n < 2) return;

            double max = 4096;
            for (int i = 0; i < n; i++)
            {
                if (_histIn[i] > max) max = _histIn[i];
                if (_histOut[i] > max) max = _histOut[i];
            }

            var inPts = new PointF[n];
            var outPts = new PointF[n];
            for (int i = 0; i < n; i++)
            {
                float x = r.Left + r.Width * i / (n - 1);
                inPts[i] = new PointF(x, (float)(r.Bottom - Math.Min(1.0, _histIn[i] / max) * r.Height));
                outPts[i] = new PointF(x, (float)(r.Bottom - Math.Min(1.0, _histOut[i] / max) * r.Height));
            }

            var fill = new PointF[n + 2];
            fill[0] = new PointF(r.Left, r.Bottom);
            for (int i = 0; i < n; i++) fill[i + 1] = inPts[i];
            fill[n + 1] = new PointF(r.Right, r.Bottom);

            using (var br = new LinearGradientBrush(new RectangleF(r.Left, r.Top, r.Width, r.Height),
                Color.FromArgb(55, AccentNetIn), Color.FromArgb(0, AccentNetIn), 90f))
            {
                g.FillPolygon(br, fill);
            }

            using (var pen = new Pen(AccentNetIn, Math.Max(1f, 1.1f * _scale)))
                g.DrawLines(pen, inPts);
            using (var pen = new Pen(Color.FromArgb(175, AccentNetOut), Math.Max(1f, 1f * _scale)))
                g.DrawLines(pen, outPts);
        }

        // ---------- 绘制辅助 ----------

        void Txt(Graphics g, string s, Font f, Color c, RectangleF rect,
                 StringAlignment h, StringAlignment v, bool trim)
        {
            if (string.IsNullOrEmpty(s)) return;
            using (var sf = new StringFormat())
            using (var br = new SolidBrush(c))
            {
                sf.Alignment = h;
                sf.LineAlignment = v;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                if (trim) sf.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(s, f, br, rect, sf);
            }
        }

        void Bar(Graphics g, RectangleF r, double pct, Color c)
        {
            if (pct < 0) pct = 0;
            if (pct > 100) pct = 100;

            using (var path = RoundRect(r, r.Height / 2f))
            using (var br = new SolidBrush(TrackCol))
                g.FillPath(br, path);

            if (pct <= 0.001) return;

            float w = (float)(r.Width * pct / 100.0);
            if (w < r.Height) w = Math.Min(r.Width, r.Height);
            var fr = new RectangleF(r.X, r.Y, w, r.Height);
            using (var path = RoundRect(fr, r.Height / 2f))
            using (var br = new SolidBrush(c))
                g.FillPath(br, path);
        }

        void FillRound(Graphics g, RectangleF r, float radius, Color c)
        {
            using (var path = RoundRect(r, radius))
            using (var br = new SolidBrush(c))
                g.FillPath(br, path);
        }

        void Divider(Graphics g, float y)
        {
            using (var pen = new Pen(DividerCol, 1f))
                g.DrawLine(pen, S(PAD), y * _scale, ClientSize.Width - S(PAD), y * _scale);
        }

        static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            var p = new GraphicsPath();
            if (d <= 1f)
            {
                p.AddRectangle(r);
                return p;
            }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static void DueChip(TodoItem t, out string text, out Color bg, out Color fg)
        {
            bg = ChipBg;
            fg = ChipFg;

            if (!t.Due.HasValue)
            {
                text = "—";
                return;
            }

            int d = (t.Due.Value.Date - DateTime.Today).Days;
            if (d < 0)
            {
                text = "逾期";
                bg = ChipRedBg;
                fg = ChipRedFg;
            }
            else if (d == 0)
            {
                text = "今天";
                bg = ChipRedBg;
                fg = ChipRedFg;
            }
            else if (d == 1)
            {
                text = "明天";
                bg = ChipAmberBg;
                fg = ChipAmberFg;
            }
            else if (d <= 3)
            {
                text = d + "天";
                bg = ChipAmberBg;
                fg = ChipAmberFg;
            }
            else if (d <= 9)
            {
                text = d + "天";
            }
            else
            {
                text = t.Due.Value.ToString("M/d");
            }
        }

        static Color BatteryColor(int level)
        {
            if (level >= 60) return BatteryHi;
            if (level >= 30) return BatteryMid;
            return BatteryLow;
        }

        static string WeekdayCn(DayOfWeek d)
        {
            switch (d)
            {
                case DayOfWeek.Monday: return "周一";
                case DayOfWeek.Tuesday: return "周二";
                case DayOfWeek.Wednesday: return "周三";
                case DayOfWeek.Thursday: return "周四";
                case DayOfWeek.Friday: return "周五";
                case DayOfWeek.Saturday: return "周六";
                default: return "周日";
            }
        }

        static string FmtRate(double bytes)
        {
            if (bytes < 1024) return ((int)Math.Round(bytes)) + " B/s";
            if (bytes < 1048576)
            {
                double k = bytes / 1024.0;
                return (k >= 100 ? k.ToString("0") : k.ToString("0.0")) + " KB/s";
            }
            double m = bytes / 1048576.0;
            return (m >= 100 ? m.ToString("0") : m.ToString("0.0")) + " MB/s";
        }

        // ---------- 数据刷新 ----------

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_preview) return;

            Program.Log("hud shown at " + Location + " size " + Size + " scale " + _scale +
                        " low=" + Program.IsLowIntegrity());
            RefreshAll();
            if (_timer != null) _timer.Start();
            if (_animTimer != null) _animTimer.Start();
            if (_cfg.MetricsLog && _logTimer != null)
            {
                LogSample();
                _logTimer.Start();
            }

            // 重新插入 TopMost 带，压过同层的旧悬浮窗
            var raise = _raise = new System.Windows.Forms.Timer();
            raise.Interval = 300;
            raise.Tick += delegate
            {
                raise.Stop();
                raise.Dispose();
                _raise = null;
                if (!TopMost) return;
                TopMost = false;
                TopMost = true;
            };
            raise.Start();
        }

        void OnTick(object sender, EventArgs e)
        {
            _tick++;
            try
            {
                bool low = _autoCompact || IdleMs() >= (uint)Program.IdleThresholdMs;
                if (low != _lowPower) SetLowPower(low);

                UpdateFocusMode();

                int now = Environment.TickCount;
                if (_lowPower && _lastLowRefresh != 0 && unchecked(now - _lastLowRefresh) < 4000)
                    return;
                _lastLowRefresh = now;

                RefreshStats();
                if (!_lowPower) _animTimer.Start();
                if (_lowPower || _tick % 2 == 0) RefreshPing();
                CheckScale(false);

                DateTime t = DateTime.Now;
                if ((t - _lastTodos).TotalSeconds >= 30) { _lastTodos = t; RefreshTodos(); }
                if (!_batteryBusy && (t - _lastBattery).TotalSeconds >= 60) { _lastBattery = t; RefreshBattery(); }

                Invalidate();
            }
            catch (Exception ex)
            {
                Program.Log("tick: " + ex.Message);
            }
        }

        uint IdleMs()
        {
            var li = new LASTINPUTINFO();
            li.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
            if (!GetLastInputInfo(ref li)) return 0;
            return unchecked((uint)Environment.TickCount - li.dwTime);
        }

        void SetLowPower(bool on)
        {
            _lowPower = on;
            if (_animTimer != null)
            {
                if (on) _animTimer.Stop();
                else _animTimer.Start();
            }
            if (on) SnapAnim();
            Program.Log("low power " + (on ? "on" : "off") + " idle=" + IdleMs() + "ms");
        }

        void OnAnimTick(object sender, EventArgs e)
        {
            if (_preview) return;
            bool changed = false;
            changed |= StepAnim(ref _anCpu, _cpu);
            changed |= StepAnim(ref _anMemPct, _memPct);
            changed |= StepAnim(ref _anMemUsed, _memUsedGb);
            changed |= StepAnim(ref _anGpu, _gpuOk ? _gpuPct : 0);
            changed |= StepAnim(ref _anVramUsed, _gpuUsedGb);

            if (_battery.HasValue) changed |= StepAnim(ref _anBattery, _battery.Value);
            else _anBattery = -1;

            if (_battery.HasValue && _battery.Value <= 20)
            {
                int phase = (Environment.TickCount / 500) & 1;
                if (phase != _blinkPhase) { _blinkPhase = phase; changed = true; }
            }

            if (changed) Invalidate();
            else if (!_battery.HasValue || _battery.Value > 20 || BatteryStale) _animTimer.Stop();
        }

        static bool StepAnim(ref double cur, double target)
        {
            if (cur == target) return false;
            double d = target - cur;
            if (Math.Abs(d) < 0.05) { cur = target; return true; }
            cur += d * 0.22;
            return true;
        }

        /// <summary>低功耗时动画定时器是停的：直接把动画值对齐到实时值，避免数字停在旧值。</summary>
        void SnapAnim()
        {
            _anCpu = _cpu;
            _anMemPct = _memPct;
            _anMemUsed = _memUsedGb;
            _anGpu = _gpuOk ? _gpuPct : 0;
            _anVramUsed = _gpuUsedGb;
            _anBattery = _battery.HasValue ? _battery.Value : -1;
            Invalidate();
        }

        void RefreshAll()
        {
            RefreshStats();
            RefreshTodos();
            RefreshBattery();
            RefreshPing();
            _lastTodos = DateTime.Now;
            _lastBattery = DateTime.Now;
            _lastLowRefresh = Environment.TickCount;
            Invalidate();
        }

        void CheckScale(bool force)
        {
            uint dpi = 0;
            try { dpi = GetDpiForWindow(Handle); } catch { }
            if (dpi == 0)
            {
                try { dpi = GetDpiForSystem(); } catch { }
            }
            float s = dpi / 96f;
            if (s < 1f) s = 1f;

            float old = _scale;
            _scale = s;

            // 不只比 DPI：窗口尺寸被外部改掉（WM_DPICHANGED 的建议矩形）时也要纠正。
            // 用原生 GetClientRect 比较，WinForms 的 ClientSize 在外部 SetWindowPos 后可能是陈旧的。
            RECT cr;
            GetClientRect(Handle, out cr);
            int cw = cr.Right - cr.Left;
            int ch = cr.Bottom - cr.Top;

            int wantW = S(BaseW);
            int wantH = S(LayoutHeight());
            bool scaleChanged = Math.Abs(s - old) >= 0.02f;
            bool sizeWrong = cw != wantW || ch != wantH;
            if (!force && !scaleChanged && !sizeWrong) return;

            Program.Log("scale fix scale=" + _scale + " client=" + cw + "x" + ch +
                        " want=" + wantW + "x" + wantH +
                        " changed=" + scaleChanged + " sizeWrong=" + sizeWrong);

            int bottom = Bottom;
            RebuildFonts();
            _layoutH = LayoutHeight();

            var wa = Screen.FromControl(this).WorkingArea;
            int x = Math.Max(wa.Left, Math.Min(Left, wa.Right - wantW - S(10)));
            int y = Math.Max(wa.Top, Math.Min(bottom - wantH, wa.Bottom - wantH - S(10)));

            // 强制设原生尺寸：ClientSize 属性在失配状态下可能被 WinForms 忽略
            SetWindowPos(Handle, IntPtr.Zero, Left, Top, wantW, wantH, 0x0014);
            Location = new Point(x, y);
            UpdateRegion();
            Invalidate();
        }

        void RefreshPing()
        {
            if (_preview || _pingBusy) return;
            _pingBusy = true;
            string host = string.IsNullOrEmpty(_cfg.PingHost) ? "1.1.1.1" : _cfg.PingHost;

            ThreadPool.QueueUserWorkItem(delegate
            {
                double ms = PingStats.Read(host, 500);
                try
                {
                    if (IsDisposed) return;
                    BeginInvoke((Action)delegate
                    {
                        _pingBusy = false;
                        if (_cfg.PingHost != host) { RefreshPing(); return; }
                        if (_pingSource != PingStats.Source) {
                            _pingHist.Clear(); _pingJitter = 0;
                            _pingSource = PingStats.Source; UpdateTip();
                        }
                        if (ms >= 0)
                        {
                            _pingOk = true;
                            _pingMs = ms;
                            _pingHist.Add(ms);
                            while (_pingHist.Count > 30) _pingHist.RemoveAt(0);

                            int n = _pingHist.Count;
                            int from = Math.Max(1, n - 9);
                            double sum = 0;
                            int cnt = 0;
                            for (int i = from; i < n; i++)
                            {
                                sum += Math.Abs(_pingHist[i] - _pingHist[i - 1]);
                                cnt++;
                            }
                            _pingJitter = cnt > 0 ? sum / cnt : 0;
                        }
                        else
                        {
                            _pingOk = false;
                        }
                        Invalidate();
                    });
                }
                catch
                {
                    _pingBusy = false;
                }
            });
        }

        void RefreshStats()
        {
            _cpu = SystemStats.CpuPercent();

            double used, total, pct;
            SystemStats.Memory(out used, out total, out pct);
            _memUsedGb = used;
            _memTotalGb = total;
            _memPct = pct;

            double gpuPct, vramUsed, vramTotal, gpuTemp, gpuPower;
            int gpuFan;
            _gpuOk = GpuStats.Read(out gpuPct, out vramUsed, out vramTotal, out gpuTemp, out gpuPower, out gpuFan);
            _gpuPct = gpuPct;
            _gpuUsedGb = vramUsed;
            _gpuTotalGb = vramTotal;
            _gpuTemp = gpuTemp;
            _gpuPowerW = gpuPower;
            _gpuFanPct = gpuFan;

            double inBps, outBps;
            SystemStats.NetRates(out inBps, out outBps);
            _netIn = inBps;
            _netOut = outBps;
            Push(_histIn, inBps);
            Push(_histOut, outBps);

            Push30(_histCpu, _cpu);
            Push30(_histGpu, _gpuOk ? _gpuPct : 0);

            if (_lowPower) SnapAnim();

            if (!_animInit)
            {
                _anCpu = _cpu;
                _anMemPct = _memPct;
                _anMemUsed = _memUsedGb;
                _anGpu = _gpuOk ? _gpuPct : 0;
                _anVramUsed = _gpuUsedGb;
                _animInit = true;
            }
        }

        static void Push30(List<double> l, double v)
        {
            l.Add(v);
            while (l.Count > 30) l.RemoveAt(0);
        }

        static void Push(List<double> l, double v)
        {
            l.Add(v);
            while (l.Count > 60) l.RemoveAt(0);
        }

        void RefreshTodos()
        {
            string err;
            int open;
            _todos = TodoStore.Load(_cfg.TodosPath, out open, out err);
            _openCount = open;
            _todoErr = err ?? "";
        }

        void RefreshBattery()
        {
            if (_preview || _batteryBusy) return;
            _batteryBusy = true;
            int generation = _deviceGeneration;

            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = "";
                int? v = null;
                if (Program.ForceBatteryFail)
                {
                    err = "模拟：接收器无响应";
                }
                else
                {
                    try { v = HidBattery.Read(0x373B, 0xFF05, out err); }
                    catch (Exception ex) { err = ex.Message; }
                }

                try
                {
                    if (IsDisposed) return;
                    BeginInvoke((Action)delegate
                    {
                        _batteryBusy = false;
                        if (generation != _deviceGeneration) { _lastBattery = DateTime.MinValue; return; }
                        if (_wired != HidBattery.Wired) { _battery = null; _anBattery = -1; }
                        _wired = HidBattery.Wired;
                        if (_wired && !v.HasValue) { _battery = null; _anBattery = -1; }
                        if (v.HasValue)
                        {
                            if (_battery != v || _batteryErr.Length > 0 || _wired != _lastLoggedWired)
                                Program.Log("battery " + (_wired ? "USB " : "2.4G ") + v + "%");
                            _lastLoggedWired = _wired;
                            _battery = v;
                            if (!_lowPower) _animTimer.Start();
                            _batteryAt = DateTime.Now;
                            _batteryErr = "";
                        }
                        else
                        {
                            // 读不到时保留上次读数，只记录错误
                            _batteryErr = err ?? "";
                        }
                        UpdateTip();
                        if (_lowPower) SnapAnim();
                        Invalidate();
                    });
                }
                catch
                {
                    _batteryBusy = false;
                }
            });
        }

        void UpdateTip()
        {
            if (_tip == null) return;
            string text;
            if (_battery.HasValue)
            {
                string when = _batteryAt == DateTime.MinValue ? "未知" : _batteryAt.ToString("HH:mm");
                string extra = string.IsNullOrEmpty(_batteryErr) ? "" : "（鼠标无响应，显示 " + when + " 的读数）";
                text = "鼠标电量 " + _battery.Value + "%" + extra + "   ·   左键拖动，右键菜单";
            }
            else if (!string.IsNullOrEmpty(_batteryErr)) text = _batteryErr + "   ·   右键 → 立即刷新";
            else text = "正在读取鼠标电量…";
            if (_pingSource.Length > 0) text += "\n延迟 · " + _pingSource;
            _tip.SetToolTip(this, text);
        }

        // ---------- 交互 ----------

        void OnMouseDownH(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _dragging = true;
                _dragOffset = e.Location;
                Capture = true;   // 拖出窗口边界后仍能收到 MouseMove/MouseUp
            }
        }

        void OnMouseMoveH(object sender, MouseEventArgs e)
        {
            if (_dragging) Location = new Point(Left + e.X - _dragOffset.X, Top + e.Y - _dragOffset.Y);
        }

        void OnMouseUpH(object sender, MouseEventArgs e)
        {
            if (_dragging)
            {
                _dragging = false;
                Capture = false;
                SnapToEdges();
                SaveConfig();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_timer != null) _timer.Stop();
            if (_animTimer != null) _animTimer.Stop();
            if (_logTimer != null) _logTimer.Stop();
            SaveConfig();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) {
                if (_timer != null) _timer.Dispose();
                if (_animTimer != null) _animTimer.Dispose();
                if (_logTimer != null) _logTimer.Dispose();
                if (_raise != null) _raise.Dispose();
                if (_tip != null) _tip.Dispose();
                if (ContextMenuStrip != null) ContextMenuStrip.Dispose();
                if (_menuFont != null) _menuFont.Dispose();
                DisposeFonts();
            }
            base.Dispose(disposing);
        }

        void SaveConfig()
        {
            if (_preview) return;
            _cfg.X = Left;
            _cfg.Y = Top;
            _cfg.Opacity = Opacity;
            _cfg.BatteryLevel = _battery.HasValue ? _battery.Value : -1;
            _cfg.BatteryAt = _batteryAt == DateTime.MinValue ? "" : _batteryAt.ToString("o");
            _cfg.Save();
        }

        void ApplyOpacity(double v)
        {
            Opacity = v;
            _cfg.Opacity = v;
            _cfg.Save();
            UpdateMenuText();
        }

        void SetTheme(string theme)
        {
            if (theme != "light") theme = "dark";
            if (theme == _theme) return;
            _theme = theme;
            _cfg.Theme = theme;
            ApplyTheme();
            RefreshMenuTheme();
            _cfg.Save();
            Invalidate();
            UpdateMenuText();
        }

        void ToggleCompact()
        {
            if (_autoCompact) SetCompact(false);   // 看到的是自动极简 → 这次点击就是“关掉”
            else SetCompact(!_compact);
        }

        void SetCompact(bool compact)
        {
            bool wasAuto = _autoCompact;
            if (wasAuto)
            {
                // 自动极简时的手动点击：关掉它，并让手动选择压过自动逻辑
                _autoCompact = false;
                compact = false;
            }
            else if (compact == _compact)
            {
                return;
            }

            int bottom = Bottom;
            _compact = compact;
            _cfg.Compact = compact;
            _cfg.Save();

            _layoutH = LayoutHeight();
            ClientSize = new Size(S(BaseW), S(_layoutH));

            var wa = Screen.FromControl(this).WorkingArea;
            int y = Math.Max(wa.Top, Math.Min(bottom - Height, wa.Bottom - Height - S(10)));
            int x = Math.Max(wa.Left, Math.Min(Left, wa.Right - Width - S(10)));
            Location = new Point(x, y);
            UpdateRegion();
            Invalidate();

            _fsSamples = 0;
            _fsOffSamples = 0;
            _manualOverride = true;
            _overrideFs = IsForegroundFullscreen();
            Program.Log("compact manual " + compact + " size=" + Size +
                        " overrideFs=" + _overrideFs + " wasAuto=" + wasAuto);
            UpdateMenuText();
        }

        void SetFocusMode(bool on)
        {
            if (on == _focusEnabled) return;
            _focusEnabled = on;
            _cfg.FocusMode = on;
            _cfg.Save();
            _manualOverride = false;
            _fsSamples = 0;
            _fsOffSamples = 0;
            if (!on && _autoCompact) SetAutoCompact(false);
            UpdateMenuText();
        }

        void SetMetricsLog(bool on)
        {
            _cfg.MetricsLog = on;
            _cfg.Save();
            if (_logTimer != null)
            {
                if (on)
                {
                    _logHour = "";
                    LogSample();
                    _logTimer.Start();
                }
                else
                {
                    _logTimer.Stop();
                }
            }
            UpdateMenuText();
        }

        void LogSample()
        {
            try
            {
                string hour = DateTime.Now.ToString("yyyyMMdd-HH");
                if (hour != _logHour)
                {
                    _logHour = hour;
                    MetricsLog.Prune(_cfg.MetricsHours);
                }

                string line = string.Format(CultureInfo.InvariantCulture,
                    "{0:yyyy-MM-dd HH:mm:ss},{1:0.0},{2:0.0},{3:0.0},{4:0.0},{5:0.0},{6:0.0},{7:0.0},{8},{9},{10:0},{11},{12}",
                    DateTime.Now,
                    _cpu, _memPct, _memUsedGb,
                    _gpuOk ? _gpuPct : 0, _gpuUsedGb, _gpuTemp, _gpuPowerW,
                    (long)_netIn, (long)_netOut,
                    _pingOk ? _pingMs : -1, _pingOk ? 1 : 0,
                    _battery.HasValue ? _battery.Value : -1);

                MetricsLog.Write(line);
            }
            catch (Exception ex)
            {
                Program.Log("metrics sample: " + ex.Message);
            }
        }

        void UpdateFocusMode()
        {
            if (_preview) return;

            if (!_focusEnabled)
            {
                _fsSamples = 0;
                _fsOffSamples = 0;
                if (_autoCompact) SetAutoCompact(false);
                return;
            }

            bool fs = IsForegroundFullscreen();

            // 手动切过极简之后，只要还处在同一个全屏状态，就不让自动逻辑把选择顶掉
            if (_manualOverride)
            {
                if (fs == _overrideFs) return;
                _manualOverride = false;
            }

            if (fs)
            {
                _fsOffSamples = 0;
                if (_fsSamples < 6) _fsSamples++;
            }
            else
            {
                _fsSamples = 0;
                if (_fsOffSamples < 6) _fsOffSamples++;
            }

            bool want = _autoCompact;
            if (fs && _fsSamples >= 2) want = true;        // 连续 2 秒全屏才进
            if (!fs && _fsOffSamples >= 3) want = false;   // 连续 3 秒非全屏才退（防抖动）
            if (want != _autoCompact) SetAutoCompact(want);
        }

        bool IsForegroundFullscreen()
        {
            IntPtr h = GetForegroundWindow();
            if (h == IntPtr.Zero || h == Handle) return false;

            var cls = new StringBuilder(256);
            GetClassName(h, cls, cls.Capacity);
            string c = cls.ToString();

            // 桌面 / 任务栏 / 锁屏 / UWP 外壳不算全屏
            if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" ||
                c == "Windows.UI.Core.CoreWindow" || c == "LockApp" || c == "MultitaskingViewFrame")
                return false;

            // 最大化窗口不算全屏（任务栏自动隐藏时最大化会盖满屏幕）
            long style = GetWindowLongPtr(h, -16).ToInt64();
            if ((style & 0x01000000L) != 0) return false;   // WS_MAXIMIZE

            RECT r;
            if (!GetWindowRect(h, out r)) return false;

            var scr = Screen.FromHandle(h).Bounds;
            const int tol = 2;
            bool full = r.Left <= scr.Left + tol && r.Top <= scr.Top + tol &&
                        r.Right >= scr.Right - tol && r.Bottom >= scr.Bottom - tol;
            if (full)
            {
                var tb = new StringBuilder(256);
                GetWindowText(h, tb, tb.Capacity);
                _fsClass = c;
                _fsTitle = tb.ToString();
            }
            return full;
        }

        public static string DescribeForeground()
        {
            IntPtr h = GetForegroundWindow();
            if (h == IntPtr.Zero) return "foreground=none";

            var cls = new StringBuilder(256);
            GetClassName(h, cls, cls.Capacity);
            var tb = new StringBuilder(256);
            GetWindowText(h, tb, tb.Capacity);
            RECT r;
            GetWindowRect(h, out r);
            long style = GetWindowLongPtr(h, -16).ToInt64();
            var scr = Screen.FromHandle(h).Bounds;

            return "hwnd=0x" + h.ToInt64().ToString("X") + " class=" + cls +
                   " title=\"" + tb + "\" rect=" + r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom +
                   " style=0x" + style.ToString("X") + " screen=" + scr;
        }

        void SetAutoCompact(bool on)
        {
            if (_autoCompact == on) return;
            _autoCompact = on;

            if (_compact)
            {
                // 用户已手动极简，尺寸不需要变
                Invalidate();
                return;
            }

            int bottom = Bottom;
            _layoutH = LayoutHeight();
            ClientSize = new Size(S(BaseW), S(_layoutH));

            var wa = Screen.FromControl(this).WorkingArea;
            int y = Math.Max(wa.Top, Math.Min(bottom - Height, wa.Bottom - Height - S(10)));
            int x = Math.Max(wa.Left, Math.Min(Left, wa.Right - Width - S(10)));
            Location = new Point(x, y);
            UpdateRegion();
            Invalidate();
            Program.Log("focus mode " + (on ? "on" : "off") + " size=" + Size +
                        " class=" + _fsClass + " title=\"" + _fsTitle + "\"");
        }

        void SnapToEdges()
        {
            var wa = Screen.FromControl(this).WorkingArea;
            int snap = S(24), margin = S(10);
            var p = SnapPoint(wa, Bounds, snap, margin);
            if (p.X != Left || p.Y != Top)
            {
                Rectangle old = Bounds;
                Location = p;
                Program.Log("snap " + old + " -> " + p + " wa=" + wa);
            }
        }

        /// <summary>
        /// 越界也算吸附：左/上边用 &lt;=，右/下边用剩余距离 &lt;=。这样拖过头再松手也会贴回来。
        /// </summary>
        public static Point SnapPoint(Rectangle wa, Rectangle bounds, int snap, int margin)
        {
            int x = bounds.X, y = bounds.Y;

            if (bounds.Left <= wa.Left + snap) x = wa.Left + margin;
            else if (wa.Right - bounds.Right <= snap) x = wa.Right - bounds.Width - margin;

            if (bounds.Top <= wa.Top + snap) y = wa.Top + margin;
            else if (wa.Bottom - bounds.Bottom <= snap) y = wa.Bottom - bounds.Height - margin;

            return new Point(x, y);
        }

        void OpenTodos()
        {
            try
            {
                string path = _cfg.TodosPath;
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    MessageBox.Show(this,
                        "还没有待办文件：\n" + path + "\n\n" +
                        "把 hud-config.json 里的 todosPath 指向你的 todos.json，" +
                        "格式参考仓库里的 todos.example.json。",
                        "Desk HUD", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                    "explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "打开待办文件失败：" + ex.Message, "Desk HUD",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void ToggleAutoStart()
        {
            if (Program.IsLowIntegrity())
            {
                MessageBox.Show(this,
                    "当前程序是低权限运行的，Windows 不允许它写入启动项。\n\n" +
                    "手动设置（推荐用任务计划程序）：\n" +
                    "1. Win+R 输入 shell:startup 回车；\n" +
                    "2. 把 " + Path.Combine(Program.AppDir, "launch.vbs") + " 的快捷方式放进去。\n\n" +
                    "用 launch.vbs 启动可以避开「打开文件 – 安全警告」提示。",
                    "Desk HUD", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    object existing = key.GetValue("DeskHud");
                    if (existing == null)
                        key.SetValue("DeskHud", "\"" + Application.ExecutablePath + "\"");
                    else
                        key.DeleteValue("DeskHud", false);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "设置开机自启失败：" + ex.Message, "Desk HUD",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // ---------- 菜单 ----------

        void BuildMenu()
        {
            var menu = new ContextMenuStrip();
            var renderer = new ToolStripProfessionalRenderer(new DarkColorTable());
            renderer.RoundedEdges = false;

            menu.Renderer = renderer;
            menu.ShowImageMargin = false;
            menu.Font = _menuFont = new Font("Microsoft YaHei UI", 9f);

            menu.Items.Add("打开待办文件", null, delegate { OpenTodos(); });
            menu.Items.Add("立即刷新", null, delegate { RefreshAll(); });

            var op = new ToolStripMenuItem("透明度");
            op.DropDown.Renderer = renderer;
            op.DropDown.Font = menu.Font;
            double[] vals = { 0.88, 0.96, 0.99 };
            for (int i = 0; i < vals.Length; i++)
            {
                double v = vals[i];
                var it = new ToolStripMenuItem();
                it.Tag = v;
                it.Click += delegate { ApplyOpacity(v); };
                op.DropDownItems.Add(it);
            }
            _opMenu = op;
            menu.Items.Add(op);
            var targets = new ToolStripMenuItem("延迟检测");
            var modes = new [] {"auto","cn","global"};
            var labels = new [] {"自动 · 优先中国内地","仅中国内地 · 阿里 / 腾讯","仅 1.1.1.1"};
            for (int i=0;i<modes.Length;i++) {
                string mode=modes[i];
                var item=new ToolStripMenuItem(labels[i]);
                item.Checked=_cfg.PingHost==mode || (mode=="auto" && _cfg.PingHost=="1.1.1.1");
                item.Click += delegate {
                    foreach (ToolStripMenuItem other in targets.DropDownItems) other.Checked=false;
                    item.Checked=true; _cfg.PingHost=mode; _cfg.Save();
                    _pingOk=false; _pingHist.Clear(); RefreshPing();
                };
                targets.DropDownItems.Add(item);
            }
            menu.Items.Add(targets);

            _topMenu = new ToolStripMenuItem();
            _topMenu.Click += delegate { TopMost = !TopMost; };
            menu.Items.Add(_topMenu);

            var themeItem = new ToolStripMenuItem("主题");
            themeItem.DropDown.Renderer = renderer;
            themeItem.DropDown.Font = menu.Font;
            string[] themeKeys = { "dark", "light" };
            string[] themeNames = { "深色", "浅色" };
            for (int i = 0; i < themeKeys.Length; i++)
            {
                string key = themeKeys[i];
                var it = new ToolStripMenuItem(themeNames[i]);
                it.Tag = key;
                it.Click += delegate { SetTheme(key); };
                themeItem.DropDownItems.Add(it);
            }
            _themeMenu = themeItem;
            menu.Items.Add(themeItem);

            _compactMenu = new ToolStripMenuItem();
            _compactMenu.Click += delegate { ToggleCompact(); };
            menu.Items.Add(_compactMenu);

            _focusMenu = new ToolStripMenuItem();
            _focusMenu.Click += delegate { SetFocusMode(!_focusEnabled); };
            menu.Items.Add(_focusMenu);

            _logMenu = new ToolStripMenuItem();
            _logMenu.Click += delegate { SetMetricsLog(!_cfg.MetricsLog); };
            menu.Items.Add(_logMenu);

            menu.Items.Add("开机自启", null, delegate { ToggleAutoStart(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { Close(); });

            ContextMenuStrip = menu;
            menu.Opening += delegate { UpdateMenuText(); };

            RefreshMenuTheme();
            UpdateMenuText();
        }

        void RefreshMenuTheme()
        {
            var renderer = _theme == "light" ? new ToolStripProfessionalRenderer() :
                new ToolStripProfessionalRenderer(new DarkColorTable());
            renderer.RoundedEdges = false;
            SetMenuColors(ContextMenuStrip, renderer);
        }

        void SetMenuColors(ToolStripDropDown m, ToolStripRenderer renderer)
        {
            m.BackColor = _theme == "light" ? Color.White : Color.FromArgb(32, 33, 39);
            m.ForeColor = _theme == "light" ? Color.Black : Color.FromArgb(227, 229, 235);
            m.Renderer = renderer;
            foreach (ToolStripItem item in m.Items)
            {
                item.ForeColor = m.ForeColor;
                var mi = item as ToolStripMenuItem;
                if (mi != null && mi.HasDropDownItems) SetMenuColors(mi.DropDown, renderer);
            }
        }

        void UpdateMenuText()
        {
            if (_topMenu != null) _topMenu.Text = (TopMost ? "✓ " : "   ") + "窗口置顶";
            if (_compactMenu != null)
            {
                bool on = _compact || _autoCompact;
                _compactMenu.Text = (on ? "✓ " : "   ") + "极简模式" + (_autoCompact ? "（自动）" : "");
            }
            if (_focusMenu != null) _focusMenu.Text = (_focusEnabled ? "✓ " : "   ") + "全屏自动极简";
            if (_logMenu != null) _logMenu.Text = (_cfg.MetricsLog ? "✓ " : "   ") + "记录指标（" + _cfg.MetricsIntervalSec + " 秒）";
            if (_themeMenu != null)
            {
                for (int i = 0; i < _themeMenu.DropDownItems.Count; i++)
                {
                    var it = _themeMenu.DropDownItems[i] as ToolStripMenuItem;
                    if (it == null) continue;
                    string key = (string)it.Tag;
                    it.Text = (key == _theme ? "✓ " : "   ") + (key == "light" ? "浅色" : "深色");
                }
            }
            if (_opMenu == null) return;
            double cur = Opacity;
            for (int i = 0; i < _opMenu.DropDownItems.Count; i++)
            {
                var it = _opMenu.DropDownItems[i] as ToolStripMenuItem;
                if (it == null) continue;
                double v = (double)it.Tag;
                it.Text = (Math.Abs(cur - v) < 0.005 ? "✓ " : "   ") + (int)Math.Round(v * 100) + "%";
            }
        }

        class DarkColorTable : ProfessionalColorTable
        {
            static readonly Color Bg = Color.FromArgb(32, 33, 39);
            static readonly Color Hover = Color.FromArgb(48, 50, 59);

            public override Color ToolStripDropDownBackground { get { return Bg; } }
            public override Color MenuBorder { get { return Color.FromArgb(58, 60, 70); } }
            public override Color MenuItemBorder { get { return Hover; } }
            public override Color MenuItemSelected { get { return Hover; } }
            public override Color MenuItemSelectedGradientBegin { get { return Hover; } }
            public override Color MenuItemSelectedGradientEnd { get { return Hover; } }
            public override Color MenuItemPressedGradientBegin { get { return Hover; } }
            public override Color MenuItemPressedGradientEnd { get { return Hover; } }
            public override Color ImageMarginGradientBegin { get { return Bg; } }
            public override Color ImageMarginGradientMiddle { get { return Bg; } }
            public override Color ImageMarginGradientEnd { get { return Bg; } }
            public override Color SeparatorDark { get { return Color.FromArgb(48, 50, 60); } }
            public override Color SeparatorLight { get { return Color.FromArgb(48, 50, 60); } }
        }

        // ---------- 预览 ----------

        public void SetPreviewMode(string theme, bool compact)
        {
            if (!string.IsNullOrEmpty(theme)) _theme = theme;
            _compact = compact;
            ApplyTheme();
            _layoutH = LayoutHeight();
            ClientSize = new Size(S(BaseW), S(_layoutH));
            UpdateRegion();
        }

        public void SetPreviewWarn(bool warn)
        {
            _previewWarn = warn;
        }

        public void RenderPreview(string path, float scale)
        {
            if (scale > 0) _scale = scale;
            RebuildFonts();
            _layoutH = LayoutHeight();
            ClientSize = new Size(S(BaseW), S(_layoutH));
            UpdateRegion();
            SeedPreview();

            using (var bmp = new Bitmap(ClientSize.Width, ClientSize.Height))
            {
                using (var g = Graphics.FromImage(bmp)) Render(g);
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        void SeedPreview()
        {
            _battery = 82;
            _cpu = 23.4;
            _memPct = 41;
            _memUsedGb = 13.1;
            _memTotalGb = 31.9;
            _gpuOk = true;
            _gpuPct = 47;
            _gpuUsedGb = 6.2;
            _gpuTotalGb = 11.9;
            _gpuTemp = 62;
            _gpuPowerW = 121;
            _gpuFanPct = 45;
            if (_previewWarn)
            {
                _battery = 15;
                _memPct = 92;
                _memUsedGb = 28.7;
                _gpuTemp = 87;
            }

            _anCpu = _cpu;
            _anMemPct = _memPct;
            _anMemUsed = _memUsedGb;
            _anGpu = _gpuPct;
            _anVramUsed = _gpuUsedGb;
            _anBattery = _battery.HasValue ? _battery.Value : 0;

            for (int i = 0; i < 30; i++)
            {
                double t = i / 29.0;
                _histCpu.Add(16 + 22 * Math.Abs(Math.Sin(t * 6.4 + 1.1)) + 6 * Math.Sin(t * 21));
                _histGpu.Add(24 + 44 * Math.Abs(Math.Sin(t * 4.2 + 2.0)));
            }
            _netIn = 1.4 * 1048576;
            _netOut = 82 * 1024;

            _pingOk = true;
            _pingMs = 16;
            _pingJitter = 2;
            for (int i = 0; i < 30; i++) _pingHist.Add(14 + 4 * Math.Abs(Math.Sin(i * 0.7)));

            for (int i = 0; i < 42; i++)
            {
                double t = i / 41.0;
                double a = Math.Abs(Math.Sin(t * 6.1 + 0.7));
                double b = Math.Abs(Math.Sin(t * 13.3 + 1.9));
                _histIn.Add((0.35 + 0.65 * a) * (2.6 + 1.6 * b) * 1048576);
                _histOut.Add((0.2 + 0.8 * Math.Abs(Math.Sin(t * 4.3 + 2.1))) * 120 * 1024);
            }

            string err;
            int open;
            _todos = TodoStore.Load(_cfg.TodosPath, out open, out err);
            _openCount = open;
            _todoErr = err ?? "";
        }
    }
}

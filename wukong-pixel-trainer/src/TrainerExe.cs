// 黑神话·像素版 独立修改器 (WinForms)
// 与游戏内 BepInEx 插件通过 state.txt / status.txt 通信
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace WukongTrainerExe
{
    public class TrainerForm : Form
    {
        // ---------- 路径 ----------
        readonly string _root;
        readonly string _gameDir;
        readonly string _gameExe;
        readonly string _statePath;
        readonly string _statusPath;

        // ---------- 与插件同步的状态 ----------
        bool _god, _infHp, _infMp, _infSp, _infWine, _tenxAtk, _orbs, _tenxSpeed, _oneHit;
        float _atkMult = 1f, _expMult = 1f, _gameSpeed = 1f;
        int _cmdSeq;
        string _pendingCmd = "";
        DateTime _lastLocalWrite = DateTime.MinValue;

        // ---------- 从游戏读回的状态 ----------
        readonly Dictionary<string, string> _st = new Dictionary<string, string>();
        DateTime _statusStamp = DateTime.MinValue;
        bool _connected;
        bool _playerReady;

        // ---------- 布局 ----------
        readonly List<RectangleF> _toggleRects = new List<RectangleF>();
        readonly List<int> _toggleIds = new List<int>();
        readonly List<RectangleF> _sliderRects = new List<RectangleF>();
        readonly List<int> _sliderIds = new List<int>();
        readonly List<RectangleF> _buttonRects = new List<RectangleF>();
        readonly List<int> _buttonIds = new List<int>();
        RectangleF _closeRect, _minRect, _headerRect, _launchRect;

        // ---------- 交互 ----------
        PointF _mouse;
        bool _down, _dragging;
        Point _dragOffset;
        int _activeSlider = -1;
        bool _hover;

        // ---------- 资源 ----------
        readonly Timer _timer;
        Font _fTitle, _fTag, _fRow, _fSmall, _fVal, _fBtn, _fSection;
        static readonly Color C_BG = Color.FromArgb(14, 12, 11);
        static readonly Color C_HEAD = Color.FromArgb(28, 22, 18);
        static readonly Color C_ROW = Color.FromArgb(22, 19, 17);
        static readonly Color C_ROW_HOVER = Color.FromArgb(46, 38, 27);
        static readonly Color C_GOLD = Color.FromArgb(245, 191, 87);
        static readonly Color C_TEXT = Color.FromArgb(240, 227, 207);
        static readonly Color C_DIM = Color.FromArgb(158, 143, 128);
        static readonly Color C_LINE = Color.FromArgb(48, 43, 38);
        static readonly Color C_GREEN = Color.FromArgb(102, 219, 148);
        static readonly Color C_RED = Color.FromArgb(242, 92, 77);
        static readonly Color C_BLUE = Color.FromArgb(92, 168, 245);
        static readonly Color C_TRACK = Color.FromArgb(34, 30, 27);

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE：点修改器不抢游戏焦点
                return cp;
            }
        }

        public TrainerForm()
        {
            _root = Path.GetDirectoryName(Application.ExecutablePath);
            _gameDir = Path.Combine(_root, "game");
            _gameExe = Path.Combine(_gameDir, "黑神话像素版.exe");
            string dir = Path.Combine(_gameDir, "BepInEx", "config", "WukongTrainer");
            _statePath = Path.Combine(dir, "state.txt");
            _statusPath = Path.Combine(dir, "status.txt");

            Text = "黑神话·像素版 修改器";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(400, 782);
            BackColor = C_BG;
            TopMost = true;
            ShowInTaskbar = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);

            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(Math.Max(0, wa.Right - Width - 30), Math.Max(0, wa.Top + 40));

            try { if (File.Exists(_gameExe)) Icon = Icon.ExtractAssociatedIcon(_gameExe); }
            catch { }

            _fTitle = new Font("Microsoft YaHei UI", 14.5f, FontStyle.Bold);
            _fTag = new Font("Microsoft YaHei UI", 7f, FontStyle.Bold);
            _fRow = new Font("Microsoft YaHei UI", 9.5f);
            _fSmall = new Font("Microsoft YaHei UI", 7.5f);
            _fVal = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
            _fBtn = new Font("Microsoft YaHei UI", 9f);
            _fSection = new Font("Microsoft YaHei UI", 7f, FontStyle.Bold);

            _timer = new Timer();
            _timer.Interval = 150;
            _timer.Tick += delegate { TickStatus(); Invalidate(); };
            _timer.Start();

            Shown += delegate { WriteState(); TryLaunchGame(); };
        }

        // ================= 与游戏通信 =================

        void TickStatus()
        {
            try
            {
                if (!File.Exists(_statusPath)) { _connected = false; _playerReady = false; return; }
                var t = File.GetLastWriteTimeUtc(_statusPath);
                _connected = (DateTime.UtcNow - t).TotalSeconds < 2.5;
                if (!_connected) { _playerReady = false; return; }
                if (t != _statusStamp)
                {
                    _statusStamp = t;
                    string text;
                    using (var fs = new FileStream(_statusPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var sr = new StreamReader(fs, Encoding.UTF8))
                        text = sr.ReadToEnd();
                    var d = new Dictionary<string, string>();
                    foreach (var raw in text.Split('\n'))
                    {
                        var line = raw.Trim();
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        d[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                    }
                    _st.Clear();
                    foreach (var kv in d) _st[kv.Key] = kv.Value;
                    _playerReady = Get("player") == "1";
                    if ((DateTime.UtcNow - _lastLocalWrite).TotalSeconds > 0.8)
                        ApplyRemote();
                }
            }
            catch { _connected = false; }
        }

        string Get(string k)
        {
            string v;
            return _st.TryGetValue(k, out v) ? v : "";
        }

        static bool B(string v) { return v == "1"; }
        static float F(string v, float def)
        {
            float f;
            return float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f) ? f : def;
        }

        void ApplyRemote()
        {
            _god = B(Get("god"));
            _infHp = B(Get("infhp"));
            _infMp = B(Get("infmp"));
            _infSp = B(Get("infsp"));
            _infWine = B(Get("infwine"));
            _tenxAtk = B(Get("tenxatk"));
            _orbs = B(Get("orbs"));
            _tenxSpeed = B(Get("tenxspeed"));
            _oneHit = B(Get("onehit"));
            if (_activeSlider < 0)
            {
                _atkMult = F(Get("atkmult"), _atkMult);
                _expMult = F(Get("expmult"), _expMult);
                _gameSpeed = F(Get("gamespeed"), _gameSpeed);
            }
        }

        void WriteState()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_statePath));
                var sb = new StringBuilder();
                sb.AppendLine("# wukong pixel trainer state");
                sb.AppendLine("god=" + (B1(_god)));
                sb.AppendLine("infhp=" + (B1(_infHp)));
                sb.AppendLine("infmp=" + (B1(_infMp)));
                sb.AppendLine("infsp=" + (B1(_infSp)));
                sb.AppendLine("infwine=" + (B1(_infWine)));
                sb.AppendLine("tenxatk=" + (B1(_tenxAtk)));
                sb.AppendLine("orbs=" + (B1(_orbs)));
                sb.AppendLine("tenxspeed=" + (B1(_tenxSpeed)));
                sb.AppendLine("onehit=" + (B1(_oneHit)));
                sb.AppendLine("atkmult=" + _atkMult.ToString("0.##", CultureInfo.InvariantCulture));
                sb.AppendLine("expmult=" + _expMult.ToString("0.##", CultureInfo.InvariantCulture));
                sb.AppendLine("gamespeed=" + _gameSpeed.ToString("0.##", CultureInfo.InvariantCulture));
                sb.AppendLine("cmdseq=" + _cmdSeq);
                sb.AppendLine("cmd=" + _pendingCmd);

                string tmp = _statePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), Encoding.UTF8);
                if (File.Exists(_statePath))
                {
                    try { File.Replace(tmp, _statePath, null); }
                    catch { File.Delete(_statePath); File.Move(tmp, _statePath); }
                }
                else File.Move(tmp, _statePath);

                _lastLocalWrite = DateTime.UtcNow;
            }
            catch { }
        }

        static string B1(bool b) { return b ? "1" : "0"; }

        void Command(string cmd)
        {
            _pendingCmd = cmd;
            _cmdSeq = Environment.TickCount;
            WriteState();
        }

        void TryLaunchGame()
        {
            try
            {
                if (!File.Exists(_gameExe)) return;
                if (Process.GetProcessesByName("黑神话像素版").Length > 0) return;
                var psi = new ProcessStartInfo(_gameExe);
                psi.WorkingDirectory = _gameDir;
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch { }
        }

        // ================= 布局 + 绘制 =================

        void BuildLayout()
        {
            _toggleRects.Clear(); _toggleIds.Clear();
            _sliderRects.Clear(); _sliderIds.Clear();
            _buttonRects.Clear(); _buttonIds.Clear();

            _headerRect = new RectangleF(0, 0, ClientSize.Width, 56);
            _launchRect = RectangleF.Empty;
            _closeRect = new RectangleF(ClientSize.Width - 38, 14, 24, 24);
            _minRect = new RectangleF(ClientSize.Width - 68, 14, 24, 24);

            float x = 10, w = ClientSize.Width - 20;
            float y = 56 + 96; // header + status card

            y = Section(y, "战 斗");
            y = AddToggle(y, "无敌模式", "F2", 0);
            y = AddToggle(y, "无限生命", "F3", 1);
            y = AddToggle(y, "一击必杀", "F6", 2);
            y = AddToggle(y, "十倍攻击（内置）", "F4", 3);
            y = AddSlider(y, 0, "攻击倍率");

            y = Section(y, "身 法");
            y = AddToggle(y, "无限法力", "", 4);
            y = AddToggle(y, "无限气力", "", 5);
            y = AddToggle(y, "无限葫芦", "", 6);
            y = AddToggle(y, "三豆满棍势（内置）", "F5", 7);
            y = AddToggle(y, "十倍移速（内置）", "", 8);

            y = Section(y, "成 长 · 世 界");
            y = AddSlider(y, 1, "经验倍率");
            y = AddSlider(y, 2, "游戏速度");

            float bw = (w - 10) / 2f;
            AddButton(new RectangleF(x, y, bw, 30), 0);
            AddButton(new RectangleF(x + bw + 10, y, bw, 30), 1);
            y += 36;
            AddButton(new RectangleF(x, y, bw, 30), 2);
            AddButton(new RectangleF(x + bw + 10, y, bw, 30), 3);
        }

        float Section(float y, string name)
        {
            y += 6;
            y += 22;
            return y;
        }

        float AddToggle(float y, string name, string key, int id)
        {
            _toggleRects.Add(new RectangleF(10, y, ClientSize.Width - 20, 28));
            _toggleIds.Add(id);
            return y + 29;
        }

        float AddSlider(float y, int id, string name)
        {
            _sliderRects.Add(new RectangleF(10, y, ClientSize.Width - 20, 40));
            _sliderIds.Add(id);
            return y + 41;
        }

        void AddButton(RectangleF r, int id)
        {
            _buttonRects.Add(r);
            _buttonIds.Add(id);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.None;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            BuildLayout();

            using (var b = new SolidBrush(C_BG)) g.FillRectangle(b, ClientRectangle);
            using (var p = new Pen(C_LINE)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);

            // 标题
            using (var b = new SolidBrush(C_HEAD)) g.FillRectangle(b, 0, 0, Width, 56);
            using (var b = new SolidBrush(C_GOLD)) g.FillRectangle(b, 0, 0, 3, 56);
            DrawText(g, "黑神话 · 像素版", _fTitle, C_GOLD, new RectangleF(16, 8, 240, 26), false);
            DrawText(g, "TRAINER  ·  外部修改器", _fTag, C_DIM, new RectangleF(17, 34, 240, 14), false);
            DrawText(g, _connected ? "已连接" : "等待游戏…", _fSmall, _connected ? C_GREEN : C_DIM,
                new RectangleF(Width - 160, 22, 70, 14), true);

            // 关闭 / 最小化
            DrawIconButton(g, _closeRect, "×", _closeRect.Contains(_mouse));
            DrawIconButton(g, _minRect, "—", _minRect.Contains(_mouse));

            // 状态卡
            var card = new RectangleF(0, 56, Width, 96);
            using (var b = new SolidBrush(Color.FromArgb(20, 17, 15))) g.FillRectangle(b, card);
            if (_connected && _playerReady)
            {
                Bar(g, 16, 72, Width - 32, "生命", Get("hp"), Get("maxhp"), C_RED);
                Bar(g, 16, 98, Width - 32, "法力", Get("mp"), Get("maxmp"), C_BLUE);
                Bar(g, 16, 124, Width - 32, "气力", Get("sp"), Get("maxsp"), C_GREEN);
            }
            else
            {
                DrawText(g, _connected ? "进入游戏后读取角色数据" : "未连接：请先启动游戏", _fSmall, C_DIM,
                    new RectangleF(16, 96, Width - 170, 20), false);
                if (!_connected)
                {
                    _launchRect = new RectangleF(Width - 146, 92, 126, 30);
                    DrawButton(g, _launchRect, "启动游戏", true);
                }
            }

            // 分区与控件
            float y = 56 + 96;
            y = DrawSection(g, y, "战 斗");
            y = DrawToggle(g, y, "无敌模式", "F2", _god, 0);
            y = DrawToggle(g, y, "无限生命", "F3", _infHp, 1);
            y = DrawToggle(g, y, "一击必杀", "F6", _oneHit, 2);
            y = DrawToggle(g, y, "十倍攻击（内置）", "F4", _tenxAtk, 3);
            y = DrawSlider(g, y, 0, "攻击倍率", _atkMult, 1f, 100f, "x{0:0}");

            y = DrawSection(g, y, "身 法");
            y = DrawToggle(g, y, "无限法力", "", _infMp, 4);
            y = DrawToggle(g, y, "无限气力", "", _infSp, 5);
            y = DrawToggle(g, y, "无限葫芦", "", _infWine, 6);
            y = DrawToggle(g, y, "三豆满棍势（内置）", "F5", _orbs, 7);
            y = DrawToggle(g, y, "十倍移速（内置）", "", _tenxSpeed, 8);

            y = DrawSection(g, y, "成 长 · 世 界");
            y = DrawSlider(g, y, 1, "经验倍率", _expMult, 1f, 50f, "x{0:0}");
            y = DrawSlider(g, y, 2, "游戏速度", _gameSpeed, 0.2f, 2f, "x{0:0.0}");

            float bw = (Width - 30) / 2f;
            DrawButton(g, new RectangleF(10, y, bw, 30), "回满状态", _connected);
            DrawButton(g, new RectangleF(10 + bw + 10, y, bw, 30), "+10000 经验", _connected);
            y += 36;
            DrawButton(g, new RectangleF(10, y, bw, 30), "解锁全部技能", _connected);
            DrawButton(g, new RectangleF(10 + bw + 10, y, bw, 30), "葫芦拉满", _connected);
            y += 40;

            // 底部
            using (var b = new SolidBrush(Color.FromArgb(16, 14, 12))) g.FillRectangle(b, 0, Height - 38, Width, 38);
            using (var p = new Pen(C_LINE)) g.DrawLine(p, 0, Height - 38, Width, Height - 38);
            DrawText(g, "F1 游戏内面板 · 修改即时生效", _fSmall, C_DIM,
                new RectangleF(0, Height - 30, Width, 20), true);
        }

        float DrawSection(Graphics g, float y, string name)
        {
            y += 6;
            DrawText(g, name, _fSection, C_GOLD, new RectangleF(16, y + 4, 200, 14), false);
            using (var p = new Pen(C_LINE)) g.DrawLine(p, 16, y + 21, Width - 16, y + 21);
            return y + 22;
        }

        float DrawToggle(Graphics g, float y, string name, string key, bool value, int id)
        {
            var r = new RectangleF(10, y, Width - 20, 28);
            bool hover = r.Contains(_mouse);
            using (var b = new SolidBrush(hover ? C_ROW_HOVER : C_ROW)) g.FillRectangle(b, r);

            DrawText(g, name, _fRow, C_TEXT, new RectangleF(r.X + 10, r.Y + 5, r.Width - 100, 20), false);
            if (key.Length > 0)
                DrawText(g, key, _fSmall, C_DIM, new RectangleF(r.Right - 78, r.Y + 7, 26, 14), false);

            float sw = 34, sh = 16;
            var track = new RectangleF(r.Right - sw - 8, r.Y + 6, sw, sh);
            using (var b = new SolidBrush(value ? Color.FromArgb(220, 184, 120, 45) : Color.FromArgb(40, 255, 255, 255)))
                g.FillRectangle(b, track);
            float kx = value ? track.Right - sh + 1 : track.X + 1;
            using (var b = new SolidBrush(value ? Color.FromArgb(24, 19, 13) : Color.FromArgb(205, 194, 180)))
                g.FillRectangle(b, kx, track.Y + 1, sh - 2, sh - 2);
            return y + 29;
        }

        float DrawSlider(Graphics g, float y, int id, string name, float value, float min, float max, string fmt)
        {
            var r = new RectangleF(10, y, Width - 20, 40);
            using (var b = new SolidBrush(r.Contains(_mouse) ? C_ROW_HOVER : C_ROW)) g.FillRectangle(b, r);

            DrawText(g, name, _fRow, C_TEXT, new RectangleF(r.X + 10, r.Y + 3, 180, 18), false);
            DrawText(g, string.Format(fmt, value), _fVal, C_TEXT, new RectangleF(r.Right - 90, r.Y + 4, 80, 16), true);

            var track = new RectangleF(r.X + 10, r.Y + 27, r.Width - 20, 4);
            using (var b = new SolidBrush(C_TRACK)) g.FillRectangle(b, track);
            float t = Math.Max(0f, Math.Min(1f, (value - min) / (max - min)));
            using (var b = new SolidBrush(C_GOLD)) g.FillRectangle(b, track.X, track.Y, track.Width * t, track.Height);
            using (var b = new SolidBrush(C_TEXT)) g.FillRectangle(b, track.X + track.Width * t - 2, track.Y - 5, 4, 14);
            return y + 41;
        }

        void DrawButton(Graphics g, RectangleF r, string text, bool enabled)
        {
            bool hover = r.Contains(_mouse);
            using (var b = new SolidBrush(hover ? Color.FromArgb(52, 44, 30) : Color.FromArgb(26, 23, 20)))
                g.FillRectangle(b, r);
            using (var p = new Pen(hover ? Color.FromArgb(140, 245, 191, 87) : C_LINE)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
            DrawText(g, text, _fBtn, enabled ? C_TEXT : C_DIM, r, true);
        }

        void DrawIconButton(Graphics g, RectangleF r, string text, bool hover)
        {
            if (hover)
                using (var b = new SolidBrush(Color.FromArgb(120, 120, 40, 32))) g.FillRectangle(b, r);
            DrawText(g, text, _fBtn, hover ? Color.White : C_DIM, r, true);
        }

        void Bar(Graphics g, float x, float y, float w, string label, string cur, string max, Color col)
        {
            float c = F(cur, 0), m = F(max, 1);
            float t = m <= 0 ? 0 : Math.Max(0f, Math.Min(1f, c / m));
            DrawText(g, label, _fSmall, C_DIM, new RectangleF(x, y - 13, 60, 13), false);
            DrawText(g, Fx.Round(c) + " / " + Fx.Round(m), _fSmall, C_DIM, new RectangleF(x + w - 110, y - 13, 110, 13), true);
            using (var b = new SolidBrush(Color.FromArgb(60, 0, 0, 0))) g.FillRectangle(b, x, y, w, 5);
            using (var b = new SolidBrush(col)) g.FillRectangle(b, x, y, w * t, 5);
        }

        void DrawText(Graphics g, string s, Font f, Color c, RectangleF r, bool right)
        {
            using (var b = new SolidBrush(c))
            using (var sf = new StringFormat())
            {
                sf.Alignment = right ? StringAlignment.Far : StringAlignment.Near;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(s, f, b, r, sf);
            }
        }

        static class Fx
        {
            public static float Round(float v) { return (float)Math.Round(v); }
        }

        // ================= 交互 =================

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            _mouse = new PointF(e.X, e.Y);
            _down = true;
            Invalidate();

            if (e.Button != MouseButtons.Left) return;

            if (_closeRect.Contains(_mouse)) { Close(); return; }
            if (_minRect.Contains(_mouse)) { WindowState = FormWindowState.Minimized; return; }
            if (!_launchRect.IsEmpty && _launchRect.Contains(_mouse)) { TryLaunchGame(); return; }
            if (_headerRect.Contains(_mouse))
            {
                _dragging = true;
                _dragOffset = new Point(e.X, e.Y);
                return;
            }

            for (int i = 0; i < _toggleRects.Count; i++)
            {
                if (_toggleRects[i].Contains(_mouse)) { FlipToggle(_toggleIds[i]); return; }
            }
            for (int i = 0; i < _sliderRects.Count; i++)
            {
                if (_sliderRects[i].Contains(_mouse)) { _activeSlider = _sliderIds[i]; SetSliderFromMouse(_activeSlider); return; }
            }
            for (int i = 0; i < _buttonRects.Count; i++)
            {
                if (_buttonRects[i].Contains(_mouse)) { PressButton(_buttonIds[i]); return; }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            _mouse = new PointF(e.X, e.Y);
            if (_dragging)
            {
                Location = new Point(Location.X + e.X - _dragOffset.X, Location.Y + e.Y - _dragOffset.Y);
                return;
            }
            if (_down && _activeSlider >= 0) SetSliderFromMouse(_activeSlider);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _down = false;
            _dragging = false;
            _activeSlider = -1;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!_dragging) { _hover = false; Invalidate(); }
        }

        void FlipToggle(int id)
        {
            switch (id)
            {
                case 0: _god = !_god; break;
                case 1: _infHp = !_infHp; break;
                case 2: _oneHit = !_oneHit; break;
                case 3: _tenxAtk = !_tenxAtk; break;
                case 4: _infMp = !_infMp; break;
                case 5: _infSp = !_infSp; break;
                case 6: _infWine = !_infWine; break;
                case 7: _orbs = !_orbs; break;
                case 8: _tenxSpeed = !_tenxSpeed; break;
            }
            WriteState();
        }

        void SetSliderFromMouse(int id)
        {
            for (int i = 0; i < _sliderIds.Count; i++)
            {
                if (_sliderIds[i] != id) continue;
                var r = _sliderRects[i];
                float t = (eClamp(_mouse.X, r.X + 10, r.Right - 10) - (r.X + 10)) / (r.Width - 20);
                if (id == 0) _atkMult = 1f + 99f * t;
                else if (id == 1) _expMult = 1f + 49f * t;
                else if (id == 2) _gameSpeed = 0.2f + 1.8f * t;
                WriteState();
            }
        }

        static float eClamp(float v, float a, float b) { return v < a ? a : (v > b ? b : v); }

        void PressButton(int id)
        {
            if (id == 0) Command("heal");
            else if (id == 1) Command("exp");
            else if (id == 2) Command("unlock");
            else if (id == 3) Command("wine");
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new TrainerForm());
        }
    }
}







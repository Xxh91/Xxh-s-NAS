using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using NahTrainer.Core;

namespace WceTrainer
{
    internal sealed class MainForm : Form
    {
        private const string ProcessName = "Worst Class Ever";

        private readonly Timer _timer = new Timer();
        private RemoteProcess _rp;
        private GameModel _model;
        private string _lastError = "";
        private readonly float _scale = 1f;
        private readonly int _contentWidth;

        private Label _lblState, _lblMsg;
        private CheckBox _chkFreeMouse, _chkAutoEscape, _chkRightNoCd, _chkNoFatigue, _chkTrickFreeze,
                         _chkInvis, _chkSpeedPotion, _chkShrink;
        private Button _btnEscape;
        private NumericUpDown _numMove, _numJump;
        private CheckBox _chkStun, _chkStamina, _chkEnergy, _chkReach, _chkFreeze, _chkMech;
        private Button _btnCatch, _btnCall, _btnTrick100, _btnTrick9999, _btnTeacherWin;
        private FlowLayoutPanel _flow;

        private StatusSnapshot _snap = new StatusSnapshot();
        private bool _everApplied;

        private static readonly Color Bg = Color.FromArgb(24, 24, 28);
        private static readonly Color PanelBg = Color.FromArgb(36, 36, 44);
        private static readonly Color Ink = Color.FromArgb(228, 228, 236);
        private static readonly Color Accent = Color.FromArgb(255, 212, 96);
        private static readonly Color Section = Color.FromArgb(140, 200, 255);

        public MainForm()
        {
            Text = "我带过的最差一届 · 修改器 v1.0";
            Font = new Font("Microsoft YaHei UI", 9f);
            BackColor = Bg;
            ForeColor = Ink;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            // 注意：构造函数阶段 Control.DeviceDpi 还拿不到真实值（窗口句柄没建），
            // 必须用桌面 DC 的 DPI，否则 200% 缩放下窗口会小一半。
            _scale = DpiScale();
            _contentWidth = S(500);

            int w = S(600);
            var wa = Screen.PrimaryScreen.WorkingArea;
            int h = Math.Min(S(760), wa.Height - S(40));
            ClientSize = new Size(w, h);

            BuildUi();
            FitToContent();

            _timer.Interval = 200;
            _timer.Tick += (s, e) => Tick();
            _timer.Start();
            FormClosing += (s, e) => Cleanup();
        }

        private int S(int v) { return (int)Math.Round(v * _scale); }

        private static float DpiScale()
        {
            try
            {
                using (var g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    float s = g.DpiX / 96f;
                    if (s < 1f) s = 1f;
                    if (s > 3f) s = 3f;
                    return s;
                }
            }
            catch { return 1f; }
        }

        // ---------------- 控件工厂 ----------------

        private Label MakeLabel(string text, bool bold = false, float size = 9f)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                MaximumSize = new Size(_contentWidth, 0),
                Margin = new Padding(S(4), S(1), S(4), S(1)),
                Font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
                ForeColor = bold ? Accent : Ink,
                BackColor = Color.Transparent
            };
        }

        private CheckBox MakeCheck(string text)
        {
            return new CheckBox
            {
                Text = text,
                AutoSize = true,
                ForeColor = Ink,
                BackColor = PanelBg,
                Margin = new Padding(S(8), S(2), S(4), S(2))
            };
        }

        private Button MakeButton(string text, EventHandler onClick)
        {
            var b = new Button
            {
                Text = text,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(S(84), S(28)),
                Padding = new Padding(S(8), S(2), S(8), S(2)),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(48, 48, 58),
                ForeColor = Color.WhiteSmoke,
                Margin = new Padding(S(3), S(3), S(3), S(3))
            };
            b.FlatAppearance.BorderColor = Color.FromArgb(90, 90, 108);
            b.Click += onClick;
            return b;
        }

        /// <summary>GroupBox + 内部竖向 FlowLayoutPanel（比嵌套 AutoSize 的 TableLayoutPanel 稳，不会陷入布局循环）。</summary>
        private GroupBox MakeGroup(string title, params Control[] children)
        {
            var g = new GroupBox
            {
                Text = " " + title,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(_contentWidth, 0),
                Padding = new Padding(S(8), S(22), S(8), S(6)),
                Margin = new Padding(S(2), S(6), S(2), S(6)),
                ForeColor = Section,
                BackColor = PanelBg
            };

            var inner = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = PanelBg,
                Location = new Point(S(8), S(22))
            };
            foreach (var c in children) inner.Controls.Add(c);
            g.Controls.Add(inner);
            return g;
        }

        private FlowLayoutPanel MakeRow(params Control[] children)
        {
            var f = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                MinimumSize = new Size(_contentWidth - S(30), 0),
                BackColor = PanelBg,
                Margin = new Padding(0, S(2), 0, S(2))
            };
            foreach (var c in children) f.Controls.Add(c);
            return f;
        }

        private NumericUpDown MakeNum(decimal min, decimal max, decimal step, decimal value)
        {
            return new NumericUpDown
            {
                AutoSize = true,
                Minimum = min,
                Maximum = max,
                Increment = step,
                DecimalPlaces = 2,
                Value = value,
                Width = S(62),
                Margin = new Padding(S(3), S(2), S(10), S(2)),
                BackColor = Color.FromArgb(40, 40, 48),
                ForeColor = Color.WhiteSmoke,
                BorderStyle = BorderStyle.FixedSingle
            };
        }

        // ---------------- 界面 ----------------

        private void BuildUi()
        {
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Bg };
            Controls.Add(scroll);

            var flow = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Bg,
                Location = new Point(S(6), S(6))
            };
            scroll.Controls.Add(flow);
            _flow = flow;

            flow.Controls.Add(MakeLabel("《我带过的最差一届》Worst Class Ever · 修改器", true, 10f));

            _lblState = MakeLabel("正在查找游戏进程…");
            _lblState.BorderStyle = BorderStyle.FixedSingle;
            _lblState.Padding = new Padding(S(6));
            flow.Controls.Add(_lblState);

            // ---- 通用 ----
            _numMove = MakeNum(1m, 4m, 0.5m, 1m);
            _numJump = MakeNum(1m, 3m, 0.25m, 1m);
            _chkStun = MakeCheck("免疫眩晕 / 脚滑 / 粉笔硬直");
            _chkStamina = MakeCheck("无限体力 / 蜡烛容量");
            flow.Controls.Add(MakeGroup("通用（只作用于本机角色）",
                MakeRow(MakeLabel("移动速度倍率"), _numMove, MakeLabel("跳跃力倍率"), _numJump),
                _chkStun,
                _chkStamina));

            // ---- 老师 ----
            _chkEnergy = MakeCheck("无限技能能量 + 技能零冷却");
            _chkRightNoCd = MakeCheck("右键技能零冷却（橡皮擦 / 老师武器，正式版新增）");
            _chkReach = MakeCheck("抓人 / 点名 / 突袭距离拉满");
            _chkFreeze = MakeCheck("课堂倒计时冻结（永远不下课）");
            _chkTrickFreeze = MakeCheck("捣乱值冻结（学生永远攒不满）");
            _chkMech = MakeCheck("机关次数无限（要你是房主）");
            _chkNoFatigue = MakeCheck("老师不疲劳（不再气喘减速）");
            flow.Controls.Add(MakeGroup("老师专用（学生身份会自动禁用）",
                _chkEnergy, _chkRightNoCd, _chkReach, _chkFreeze, _chkTrickFreeze, _chkMech, _chkNoFatigue));

            // ---- 学生专用 ----
            _btnEscape = MakeButton("一键脱困（F10）", (s, e) => DoEscape());
            _chkAutoEscape = MakeCheck("自动脱困（老师抓住我的一瞬间就松脱）");
            _chkInvis = MakeCheck("隐身药水常驻（永久隐形）");
            _chkSpeedPotion = MakeCheck("加速药水常驻");
            _chkShrink = MakeCheck("缩小药水常驻");
            flow.Controls.Add(MakeGroup("学生专用",
                MakeRow(_btnEscape),
                _chkAutoEscape,
                _chkInvis,
                _chkSpeedPotion,
                _chkShrink));

            // ---- 一键动作 ----
            _btnCatch = MakeButton("隔空抓最近的学生", (s, e) => DoCatch());
            _btnCall = MakeButton("全班点名", (s, e) => DoCallAll());
            _btnTrick100 = MakeButton("捣乱值 +100", (s, e) => DoTrick(100f));
            _btnTrick9999 = MakeButton("捣乱值 +9999（学生秒赢）", (s, e) => DoTrick(9999f));
            _btnTeacherWin = MakeButton("一键老师胜利（房主）", (s, e) => DoTeacherWin());
            flow.Controls.Add(MakeGroup("一键动作",
                MakeRow(_btnCatch, _btnCall, _btnTrick100),
                MakeRow(_btnTrick9999, _btnTeacherWin)));

            // ---- 鼠标 / 热键 ----
            _chkFreeMouse = MakeCheck("持续解放鼠标（把光标从游戏窗口里放出来）");
            var btnFreeMouse = MakeButton("解放鼠标（F11）", (s, e) => DoFreeMouse());
            flow.Controls.Add(MakeGroup("鼠标 / 热键（游戏锁鼠标时不用切窗口）",
                MakeRow(btnFreeMouse),
                _chkFreeMouse,
                MakeLabel("热键：F2 无限能量    F3 抓人距离    F4 冻结倒计时    F5 机关次数\n" +
                          "　　　F6 免疫/体力    F7 隔空抓人    F8 捣乱值+9999    F9 老师胜利\n" +
                          "　　　F10 一键脱困   F11 解放鼠标    F12 显示/隐藏本窗口", false, 8.5f)));

            // ---- 底部 ----
            var btnReset = MakeButton("全部还原", (s, e) => DoReset());
            var btnReconnect = MakeButton("重新连接", (s, e) => Reattach(true));
            _lblMsg = MakeLabel("提示：先启动游戏进到主菜单，再打开本修改器。");
            flow.Controls.Add(MakeRow(btnReset, btnReconnect));
            flow.Controls.Add(_lblMsg);

            flow.Controls.Add(MakeLabel("直接改内存，不修改游戏文件；抓人 / 点名 / 结算按正常网络消息发送。", false, 8f));

            foreach (var c in new CheckBox[] { _chkStun, _chkStamina, _chkEnergy, _chkReach, _chkFreeze, _chkMech,
                                               _chkRightNoCd, _chkNoFatigue, _chkTrickFreeze,
                                               _chkInvis, _chkSpeedPotion, _chkShrink, _chkAutoEscape })
                c.CheckedChanged += (s, e) => ApplyOnce();
            _numMove.ValueChanged += (s, e) => ApplyOnce();
            _numJump.ValueChanged += (s, e) => ApplyOnce();
        }

        // ---------------- 连接 ----------------

        private void Reattach(bool manual)
        {
            Cleanup();
            var p = FindGameProcess();
            if (p == null)
            {
                _lastError = "没找到游戏进程（" + ProcessName + "），请先启动游戏。";
                if (manual) Say(_lastError);
                return;
            }

            try
            {
                string exe = p.MainModule.FileName;
                string mono = Path.Combine(Path.GetDirectoryName(exe), @"MonoBleedingEdge\EmbedRuntime\mono-2.0-bdwgc.dll");

                _rp = RemoteProcess.Attach(p);
                _model = new GameModel(_rp, mono);
                _lastError = "";
                Say("已连接游戏（PID " + p.Id + "）。");
            }
            catch (Exception ex)
            {
                Cleanup();
                _lastError = ex.Message;
                if (manual) Say("连接失败：" + ex.Message);
            }
        }

        private static Process FindGameProcess()
        {
            foreach (var p in Process.GetProcessesByName(ProcessName))
            {
                try { if (!p.HasExited && p.MainModule != null) return p; } catch { }
            }
            return null;
        }

        private void Cleanup()
        {
            try { _model?.Dispose(); } catch { }
            try { _rp?.Dispose(); } catch { }
            _model = null;
            _rp = null;
        }

        // ---------------- 定时循环 ----------------

        private void Tick()
        {
            if (_model == null)
            {
                Reattach(false);
                if (_model == null)
                {
                    _lblState.Text = "状态：未连接\n" + _lastError;
                    SetCheatEnabled(false);
                    return;
                }
            }

            try
            {
                if (_rp != null && !_rp.IsAlive)
                {
                    Cleanup();
                    Say("游戏已退出。");
                    return;
                }

                _snap = _model.Snapshot();
                ApplyOnce();
                RefreshLabels();
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                Cleanup();
                Say("连接中断：" + ex.Message);
            }
        }

        private void ApplyOnce()
        {
            // 鼠标解锁不依赖游戏对象，先处理（这样没连上游戏时也能用）
            if (_chkFreeMouse.Checked) { Desktop.ReleaseClip(); Desktop.ShowMouse(); }

            if (_model == null) return;
            try
            {
                // 自动脱困：和「开关是否动过」无关，勾上就一直生效
                if (_chkAutoEscape.Checked && _model.IsHeldByTeacher()) _model.EscapeCapture();

                bool nonDefault = _numMove.Value != 1m || _numJump.Value != 1m ||
                                  _chkReach.Checked || _chkEnergy.Checked || _chkFreeze.Checked ||
                                  _chkMech.Checked || _chkStamina.Checked || _chkStun.Checked ||
                                  _chkRightNoCd.Checked || _chkNoFatigue.Checked || _chkTrickFreeze.Checked ||
                                  _chkInvis.Checked || _chkSpeedPotion.Checked || _chkShrink.Checked;
                if (nonDefault) _everApplied = true;
                if (!_everApplied) return;   // 用户没动过任何开关时不写内存，保持游戏原样

                _model.ApplyMovement((float)_numMove.Value, (float)_numJump.Value, _chkReach.Checked);
                _model.ApplyEnergyAndCooldown(_chkEnergy.Checked, _chkEnergy.Checked);
                _model.SetRightSkillNoCooldown(_chkRightNoCd.Checked);
                if (_chkStamina.Checked) _model.RefillAttributes();
                if (_chkStun.Checked) _model.ClearStun();
                _model.SetFreezeCountdown(_chkFreeze.Checked);
                _model.SetFreezeTrick(_chkTrickFreeze.Checked);
                _model.SetNoFatigue(_chkNoFatigue.Checked);
                if (_chkMech.Checked) _model.SetMechanismUses(9);
                if (_chkInvis.Checked || _chkSpeedPotion.Checked || _chkShrink.Checked)
                    _model.ApplyPotions(_chkInvis.Checked, _chkSpeedPotion.Checked, _chkShrink.Checked);
            }
            catch (Exception ex) { _lastError = ex.Message; }
        }

        private void RefreshLabels()
        {
            var s = _snap;
            bool teacher = s.IsTeacher;

            _chkEnergy.Enabled = teacher;
            _chkRightNoCd.Enabled = teacher;
            _chkReach.Enabled = teacher;
            _chkFreeze.Enabled = teacher;
            _chkTrickFreeze.Enabled = teacher;
            _chkMech.Enabled = teacher;
            _chkNoFatigue.Enabled = teacher;
            _btnCatch.Enabled = teacher;
            _btnCall.Enabled = teacher;
            _btnTeacherWin.Enabled = teacher;
            _btnTrick100.Enabled = s.InGame;
            _btnTrick9999.Enabled = s.InGame;
            _btnEscape.Enabled = s.InGame && s.IsStudent;
            _chkAutoEscape.Enabled = s.InGame && s.IsStudent;
            _chkInvis.Enabled = s.InGame && s.IsStudent;
            _chkSpeedPotion.Enabled = s.InGame && s.IsStudent;
            _chkShrink.Enabled = s.InGame && s.IsStudent;

            string held = s.Held ? "被老师抓着（F10 脱困）" : "自由";
            string txt = string.Format(
                "连接：已连接（PID {0}）  版本：{1}  角色：{2}  房主：{3}\n" +
                "课堂：{4}  剩余 {5:F0}s  已擒 {6}/{7}   状态：{8}\n" +
                "捣乱值 {9:F1} / 目标 {10:F0}   机关次数 {11}\n" +
                "技能能量：{12}",
                _rp != null ? _rp.Pid : 0,
                s.FullVersion ? "正式版" : "Demo",
                s.Role,
                _model != null && _model.IsHost ? "是" : "否",
                s.StateText, s.TimeLeft, s.Caught, s.Students, held,
                s.Trick, s.Target, s.MechanismUses,
                s.Energy < 0 ? "-" : s.Energy.ToString("F0"));

            if (!string.IsNullOrEmpty(_lastError)) txt += "\n错误：" + _lastError;
            _lblState.Text = txt;
        }

        private void SetCheatEnabled(bool on)
        {
            foreach (var c in new Control[] { _chkStun, _chkStamina, _chkEnergy, _chkReach, _chkFreeze, _chkMech,
                                              _chkRightNoCd, _chkNoFatigue, _chkTrickFreeze,
                                              _chkInvis, _chkSpeedPotion, _chkShrink,
                                              _btnCatch, _btnCall, _btnTrick100, _btnTrick9999, _btnTeacherWin,
                                              _btnEscape, _chkAutoEscape })
                c.Enabled = on;
            _numMove.Enabled = on;
            _numJump.Enabled = on;
        }

        private void Say(string msg) { _lblMsg.Text = msg; }

        private static void LogHotkey(string line)
        {
            try
            {
                string path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "hotkey.log");
                var fi = new System.IO.FileInfo(path);
                if (fi.Exists && fi.Length > 64 * 1024) System.IO.File.Delete(path);

                System.IO.File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + line + "\r\n");
            }
            catch { }
        }

        // ---------------- 全局热键（游戏锁鼠标时不用切窗口） ----------------

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private const int WM_HOTKEY = 0x0312;
        private const int HotkeyBase = 0x4A00;
        private const int HotkeyCount = 11;
        private const uint MOD_ALT = 0x1;
        private const uint MOD_CONTROL = 0x2;
        private int _hotkeyRegistered;
        private string _hotkeyNote = "";

        private static readonly string[] HotkeyName = { "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12" };
        // F2 F3 F4 F5 F6 F7 F8 F9 F10 F11 F12
        private static readonly uint[] HotkeyVk = { 0x71, 0x72, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7A, 0x7B };

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                _hotkeyRegistered = 0;
                var fallback = new System.Collections.Generic.List<string>();

                for (int i = 0; i < HotkeyCount; i++)
                {
                    if (RegisterHotKey(Handle, HotkeyBase + i, 0, HotkeyVk[i]))
                    {
                        _hotkeyRegistered++;
                        LogHotkey("reg " + HotkeyName[i] + " = ok");
                        continue;
                    }

                    // 被别的软件占用（截图工具、录屏、输入法都爱抢 F 键）→ 退一步用 Ctrl+Alt+Fx
                    if (RegisterHotKey(Handle, HotkeyBase + i, MOD_CONTROL | MOD_ALT, HotkeyVk[i]))
                    {
                        _hotkeyRegistered++;
                        fallback.Add("Ctrl+Alt+" + HotkeyName[i]);
                        LogHotkey("reg " + HotkeyName[i] + " = fallback ctrl+alt ok");
                    }
                    else
                    {
                        LogHotkey("reg " + HotkeyName[i] + " = FAILED (both)");
                    }
                }

                _hotkeyNote = fallback.Count == 0
                    ? "热键已就绪（F11 解放鼠标，F12 显示/隐藏）"
                    : "热键已就绪；这些被占用、已改用：" + string.Join("、", fallback);

                if (_lblMsg != null) Say(string.Format("{0}（{1}/{2}）", _hotkeyNote, _hotkeyRegistered, HotkeyCount));
            }
            catch { }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                try { OnHotkey(m.WParam.ToInt32() - HotkeyBase); } catch { }
                return;
            }
            base.WndProc(ref m);
        }

        private void OnHotkey(int index)
        {
            if (index < 0 || index >= HotkeyCount) return;
            LogHotkey(HotkeyName[index]);

            switch (index)
            {
                case 0: _chkEnergy.Checked = !_chkEnergy.Checked; Say(_chkEnergy.Checked ? "无限能量：开" : "无限能量：关"); break;
                case 1: _chkReach.Checked = !_chkReach.Checked; Say(_chkReach.Checked ? "抓人距离拉满：开" : "抓人距离：原版"); break;
                case 2: _chkFreeze.Checked = !_chkFreeze.Checked; Say(_chkFreeze.Checked ? "倒计时冻结：开" : "倒计时冻结：关"); break;
                case 3: _chkMech.Checked = !_chkMech.Checked; Say(_chkMech.Checked ? "机关次数无限：开" : "机关次数：关"); break;
                case 4:
                    {
                        bool on = !(_chkStun.Checked && _chkStamina.Checked);
                        _chkStun.Checked = on;
                        _chkStamina.Checked = on;
                        Say(on ? "免疫 / 无限体力：开" : "免疫 / 无限体力：关");
                        break;
                    }
                case 5: DoCatch(); break;
                case 6: DoTrick(9999f); break;
                case 7: DoTeacherWin(); break;
                case 8: DoEscape(); break;
                case 9: DoFreeMouse(); break;
                case 10:
                    {
                        if (Visible) { Hide(); }
                        else { Show(); WindowState = FormWindowState.Normal; Activate(); }
                        break;
                    }
            }
        }

        private void DoFreeMouse()
        {
            bool ok = Desktop.ReleaseClip();
            Desktop.ShowMouse();
            Say(ok ? "已解除鼠标锁定（F11 可再来一次）。" : "解除失败，试试 Alt+Tab 切出去。");
        }

        private void DoEscape()
        {
            if (_model == null) { Say("还没连上游戏。"); return; }
            Say(_model.EscapeCapture());
        }

        /// <summary>窗口按内容收缩，避免右侧/底部一大片空白。</summary>
        private void FitToContent()
        {
            if (_flow == null) return;
            try
            {
                var wa = Screen.PrimaryScreen.WorkingArea;
                int w = Math.Min(Math.Max(_contentWidth + S(40), S(460)), S(760));
                ClientSize = new Size(w, ClientSize.Height);

                // 会换行的说明文字要等宽度定下来才知道占几行，所以反复量几轮
                for (int i = 0; i < 4; i++)
                {
                    PerformLayout();
                    _flow.PerformLayout();
                    var pref = _flow.PreferredSize;

                    int tw = Math.Min(Math.Max(pref.Width + S(34), S(460)), S(760));
                    int th = Math.Min(pref.Height + S(36), wa.Height - S(30));
                    if (tw == ClientSize.Width && Math.Abs(th - ClientSize.Height) <= 2) break;

                    ClientSize = new Size(tw, Math.Max(th, S(280)));
                }
            }
            catch { }
        }

        // ---------------- 一键动作 ----------------

        private void DoCatch()
        {
            if (_model == null) return;
            var t = _model.NearestCatchableStudent();
            if (t == null) { Say("没有可抓的真人学生。"); return; }
            Say(_model.CatchTarget(t) ? "已隔空抓住 " + t : "抓人失败：" + _model.LastError);
        }

        private void DoCallAll()
        {
            if (_model == null) return;
            var students = _model.Students();
            if (students.Count == 0) { Say("本局没有真人学生。"); return; }
            int ok = 0;
            foreach (var s in students) if (_model.CallOrFocus(s, false)) ok++;
            Say("已对 " + ok + " 名学生点名。");
        }

        private void DoTrick(float amount)
        {
            if (_model == null) return;
            var me = _model.LocalRef;
            if (me == null) { Say("还没进游戏。"); return; }
            Say(_model.AddTrick(me.UID, amount)
                ? string.Format("捣乱值 +{0}（记在自己名下）。凑满目标分即学生胜利。", amount)
                : "失败：" + _model.LastError);
        }

        private void DoTeacherWin()
        {
            if (_model == null) return;
            Say(_model.EndClass(true)
                ? "已请求结算：老师胜利（需要房主身份 + 上课中）。"
                : "失败：需要房主身份 + 上课中。");
        }

        private void DoReset()
        {
            _chkEnergy.Checked = false;
            _chkRightNoCd.Checked = false;
            _chkReach.Checked = false;
            _chkFreeze.Checked = false;
            _chkTrickFreeze.Checked = false;
            _chkMech.Checked = false;
            _chkNoFatigue.Checked = false;
            _chkStun.Checked = false;
            _chkStamina.Checked = false;
            _chkFreeMouse.Checked = false;
            _chkAutoEscape.Checked = false;
            _chkInvis.Checked = false;
            _chkSpeedPotion.Checked = false;
            _chkShrink.Checked = false;
            _numMove.Value = 1m;
            _numJump.Value = 1m;

            if (_model != null)
            {
                try
                {
                    _model.SetFreezeCountdown(false);
                    _model.SetFreezeTrick(false);
                    _model.SetRightSkillNoCooldown(false);
                }
                catch { }
            }

            ApplyOnce();
            Say("已把数值改回原版。");
        }
    }
}

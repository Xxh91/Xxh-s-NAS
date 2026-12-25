// TrainerForm.cs - 修改器主界面
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace SchoolSimTrainer
{
    public class TrainerForm : Form
    {
        // ---- 控件 ----
        private TextBox txtGame, txtLog;
        private Button btnBrowse, btnApply, btnRestore, btnRefresh, btnOpenDir, btnReg, btnEgg, btnDaily;
        private CheckBox chkHp, chkDmg, chkPoints, chkDash, chkCenter, chkRes, chkScale, chkFar, chkShadow,
                         chkRoom, chkAdmin, chkEnhanced, chkRayTrace, chkLowClouds, chkSunset, chkInv;
        private ComboBox cmbQuality;
        private NumericUpDown numHp, numDmg, numPoints, numDash, numWinW, numWinH, numResW, numResH,
                              numScale, numFar, numFov, numUi;
        private Label lblStatus, lblLic, lblPts, lblDash;
        // 其余行的说明标签（暂时不需要单独改文字，保留引用避免警告）
        private Label _hpHint, _dmgHint, _scaleHint, _farHint, _resHint;
        private Panel eggHot;
        private Timer _eggTimer;
        private Icon _icoBig, _icoSmall;
        private bool _activated;

        public TrainerForm()
        {
            Text = "学校模拟器 · 搜打撤 修改器  v1.3 全功能版";
            ClientSize = new Size(680, 762);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            BackColor = Color.FromArgb(246, 247, 250);

            _activated = Lic.LoadActivated();

            BuildHeader();
            BuildTabs();
            BuildButtons();
            BuildLogAndEgg();
            ApplyEditionUi();

            Load += delegate
            {
                ApplyAppIcon();
                RefreshStatus();
                if (_activated) Log("全部功能可用。");
                else
                {
#if TRIAL
                    Log(new FeatureLimits(false).Summary());
                    Log("点右下角「输入注册码」可解锁全部功能。");
#else
                    Log("会员版需要激活后才能使用全部功能，正在打开激活窗口……");
                    OnRegister();
#endif
                }
            };
            Log("修改器已就绪。请先关闭游戏，再点「应用修改」。");
        }

        // ================================================================ 界面构建

        private void BuildHeader()
        {
            Label lblTitle = new Label();
            lblTitle.Text = "学校模拟器（搜打撤模组）修改器";
            lblTitle.Font = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold);
            lblTitle.Location = new Point(16, 12);
            lblTitle.Size = new Size(640, 28);
            Controls.Add(lblTitle);

            Label lblGame = new Label();
            lblGame.Text = "游戏目录:";
            lblGame.Location = new Point(16, 52);
            lblGame.Size = new Size(70, 22);
            Controls.Add(lblGame);

            txtGame = new TextBox();
            txtGame.Location = new Point(90, 50);
            txtGame.Size = new Size(470, 23);
            txtGame.Text = Game.DefaultDir();
            Controls.Add(txtGame);

            btnBrowse = new Button();
            btnBrowse.Text = "浏览...";
            btnBrowse.Location = new Point(568, 49);
            btnBrowse.Size = new Size(90, 25);
            btnBrowse.Click += delegate { OnBrowse(); };
            Controls.Add(btnBrowse);

            lblStatus = new Label();
            lblStatus.Location = new Point(16, 82);
            lblStatus.Size = new Size(642, 62);
            lblStatus.BorderStyle = BorderStyle.FixedSingle;
            lblStatus.BackColor = Color.White;
            lblStatus.Padding = new Padding(6);
            Controls.Add(lblStatus);
        }

        private void BuildTabs()
        {
            TabControl tabs = new TabControl();
            tabs.Location = new Point(12, 150);
            tabs.Size = new Size(656, 352);
            tabs.Font = new Font("Microsoft YaHei UI", 9F);
            Controls.Add(tabs);

            TabPage pgFight = NewPage(" 战斗 ");
            TabPage pgGfx = NewPage(" 画面 / 帧率 ");
            TabPage pgMisc = NewPage(" 存档 / 窗口 ");
            tabs.TabPages.Add(pgFight);
            tabs.TabPages.Add(pgGfx);
            tabs.TabPages.Add(pgMisc);

            BuildFightTab(pgFight);
            BuildGfxTab(pgGfx);
            BuildMiscTab(pgMisc);
        }

        private static TabPage NewPage(string text)
        {
            TabPage p = new TabPage(text);
            p.BackColor = Color.FromArgb(250, 250, 252);
            return p;
        }

        private readonly Color HintColor = Color.FromArgb(90, 90, 100);

        /// <summary>一行"勾选框 + 数值框 + 说明"。</summary>
        private CheckBox Row(Control parent, string checkText, int y, int checkW, int numLeft, int numW,
                             decimal min, decimal max, decimal inc, decimal val, int dp, string hint,
                             out NumericUpDown num, out Label hintLabel)
        {
            CheckBox chk = new CheckBox();
            chk.Text = checkText;
            chk.Location = new Point(16, y);
            chk.Size = new Size(checkW, 22);
            parent.Controls.Add(chk);

            num = new NumericUpDown();
            num.Location = new Point(numLeft, y - 2);
            num.Size = new Size(numW, 23);
            num.DecimalPlaces = dp;
            num.Minimum = min;
            num.Maximum = max;
            num.Increment = inc;
            num.Value = Math.Min(Math.Max(val, min), max);
            parent.Controls.Add(num);

            hintLabel = new Label();
            hintLabel.Text = hint;
            hintLabel.Location = new Point(numLeft + numW + 10, y);
            hintLabel.Size = new Size(656 - (numLeft + numW + 16), 22);
            hintLabel.ForeColor = HintColor;
            parent.Controls.Add(hintLabel);
            return chk;
        }

        private void BuildFightTab(TabPage pg)
        {
            chkHp = Row(pg, "血量上限", 26, 90, 112, 110, 1M, 10000000M, 100M, 500M, 1,
                        "原版 100.0（超高血量≈打不死）", out numHp, out _hpHint);
            chkHp.Checked = true;

            chkDmg = Row(pg, "武器伤害", 56, 90, 112, 110, 0.1M, 10000M, 0.5M, 5M, 1,
                         "倍率, 1.0 = 原版（对所有枪械/近战/手雷生效）", out numDmg, out _dmgHint);
            chkDmg.Checked = true;

            chkDash = Row(pg, "突进强化", 86, 90, 112, 110, 0M, 60M, 0.1M, 0M, 2,
                          "突进(Z)冷却秒数，0 = 无时间限制可连续突进", out numDash, out lblDash);

            chkRoom = new CheckBox();
            chkRoom.Text = "爽图";
            chkRoom.Location = new Point(16, 116);
            chkRoom.Size = new Size(90, 22);
            pg.Controls.Add(chkRoom);
            AddHint(pg, 112, 116, 516, "新增地图「爽图」：小房间、无敌人、全部高价值物品；后墙有撤离线");

            chkAdmin = new CheckBox();
            chkAdmin.Text = "管理员模式";
            chkAdmin.Location = new Point(16, 146);
            chkAdmin.Size = new Size(110, 22);
            pg.Controls.Add(chkAdmin);
            AddHint(pg, 130, 146, 498, "进游戏按 C 打开指令栏，免密码：/god /give /ammo /killbots /win /goto");

            chkInv = new CheckBox();
            chkInv.Text = "背包整理";
            chkInv.Location = new Point(16, 176);
            chkInv.Size = new Size(110, 22);
            chkInv.Checked = true;
            pg.Controls.Add(chkInv);
            AddHint(pg, 130, 176, 498, "按 R 一键整理背包（大件优先紧凑排列）；方向键移动高亮，Shift+方向键搬运物品");
        }

        private void AddHint(Control parent, int left, int top, int width, string text)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.Location = new Point(left, top);
            lbl.Size = new Size(width, 22);
            lbl.ForeColor = HintColor;
            parent.Controls.Add(lbl);
        }

        private void BuildGfxTab(TabPage pg)
        {
            chkScale = Row(pg, "限制渲染倍率", 12, 140, 162, 62, 0.25M, 1.5M, 0.05M, 0.45M, 2,
                           "3D 内部渲染分辨率上限：越低越糊、越流畅（原版低画质 = 0.60）", out numScale, out _scaleHint);
            chkScale.Checked = true;

            chkFar = Row(pg, "缩短视距", 42, 140, 162, 62, 300M, 8000M, 250M, 2000M, 0,
                         "超过这个距离的物体不画：调小更流畅，但远景会突然消失（原版 8000）", out numFar, out _farHint);
            chkFar.Checked = true;

            chkShadow = new CheckBox();
            chkShadow.Text = "强制关闭阳光阴影";
            chkShadow.Location = new Point(16, 72);
            chkShadow.Size = new Size(140, 22);
            chkShadow.Checked = true;
            pg.Controls.Add(chkShadow);
            AddHint(pg, 232, 74, 400, "物体不再往地面投影，画面发平、物体像浮着；省性能最明显");

            AddCombo(pg, "画质等级", 106, out cmbQuality);
            cmbQuality.Items.AddRange(new object[] { "不改", "低", "中", "高", "极高" });
            cmbQuality.SelectedIndex = 0;
            AddHint(pg, 232, 106, 400, "游戏自己的画质档位（同时决定渲染倍率 / 抗锯齿 / 阴影档）");

            chkEnhanced = new CheckBox();
            chkEnhanced.Text = "增强光照（阴影+SSAO+SSIL+SSR）";
            chkEnhanced.Location = new Point(16, 132);
            chkEnhanced.Size = new Size(214, 22);
            pg.Controls.Add(chkEnhanced);
            AddHint(pg, 232, 134, 400, "画面更立体、有墙角暗部；明显更卡（原版 关）");

            chkRayTrace = new CheckBox();
            chkRayTrace.Text = "光追包（SSAO/SSIL/SSR）";
            chkRayTrace.Location = new Point(16, 162);
            chkRayTrace.Size = new Size(214, 22);
            pg.Controls.Add(chkRayTrace);
            AddHint(pg, 232, 164, 400, "额外的环境光遮蔽和地面反射；很吃性能（原版 关）");

            chkLowClouds = new CheckBox();
            chkLowClouds.Text = "低空云（简易云层）";
            chkLowClouds.Location = new Point(16, 192);
            chkLowClouds.Size = new Size(214, 22);
            chkLowClouds.Checked = true;
            pg.Controls.Add(chkLowClouds);
            AddHint(pg, 232, 194, 400, "用简易云省性能；关掉=云更好看但更卡（原版 开）");

            chkSunset = new CheckBox();
            chkSunset.Text = "夕阳模式";
            chkSunset.Location = new Point(16, 222);
            chkSunset.Size = new Size(214, 22);
            pg.Controls.Add(chkSunset);
            AddHint(pg, 232, 224, 400, "夕阳光照 + 云海；好看但更卡（原版 关）");

            AddLabeledNumber(pg, "视野 FOV", 256, 60M, 140M, 5M, 75M, 0, out numFov);
            AddHint(pg, 232, 254, 400, "视野角度：调大看得更广但边缘变形、更吃性能（原版 75）");

            AddLabeledNumber(pg, "界面缩放", 286, 0.75M, 2.0M, 0.1M, 1.7M, 1, out numUi);
            AddHint(pg, 232, 284, 400, "界面（血条/背包/菜单）大小；1.0 = 原版默认");
        }

        private void AddCombo(Control parent, string label, int y, out ComboBox cmb)
        {
            Label lbl = new Label();
            lbl.Text = label;
            lbl.Location = new Point(16, y);
            lbl.Size = new Size(140, 20);
            parent.Controls.Add(lbl);

            cmb = new ComboBox();
            cmb.Location = new Point(162, y - 4);
            cmb.Size = new Size(62, 23);
            cmb.DropDownStyle = ComboBoxStyle.DropDownList;
            parent.Controls.Add(cmb);
        }

        private void AddLabeledNumber(Control parent, string label, int y, decimal min, decimal max,
                                      decimal inc, decimal val, int dp, out NumericUpDown num)
        {
            Label lbl = new Label();
            lbl.Text = label;
            lbl.Location = new Point(16, y);
            lbl.Size = new Size(140, 20);
            parent.Controls.Add(lbl);

            num = new NumericUpDown();
            num.Location = new Point(162, y - 6);
            num.Size = new Size(62, 23);
            num.DecimalPlaces = dp;
            num.Minimum = min; num.Maximum = max; num.Increment = inc;
            num.Value = Math.Min(Math.Max(val, min), max);
            parent.Controls.Add(num);
        }

        private void BuildMiscTab(TabPage pg)
        {
            chkPoints = Row(pg, "积分", 30, 90, 112, 110, 0M, 2000000000M, 10000M, 999999M, 0,
                            "直接改写本地存档 sodada_save.json（请先关闭游戏）", out numPoints, out lblPts);

            chkRes = Row(pg, "窗口分辨率", 80, 100, 130, 72, 640M, 10000M, 160M, 2560M, 0,
                         "", out numResW, out _resHint);
            _resHint.Text = "";   // 这一行的说明由下面自己拼（宽 × 高）
            // 分辨率这行要的是 "宽 × 高"，自己补 × 和第二个框
            Label lblX = new Label();
            lblX.Text = "×";
            lblX.Location = new Point(206, 82);
            lblX.Size = new Size(14, 20);
            pg.Controls.Add(lblX);

            numResH = new NumericUpDown();
            numResH.Location = new Point(222, 78);
            numResH.Size = new Size(72, 23);
            numResH.Maximum = 10000M; numResH.Minimum = 480M; numResH.Increment = 90M; numResH.Value = 1440M;
            pg.Controls.Add(numResH);

            _resHint.Text = "比屏幕小才是可拖动的窗口（你的屏幕 2880×1920）";
            _resHint.Location = new Point(302, 80);
            _resHint.Size = new Size(326, 22);

            chkCenter = new CheckBox();
            chkCenter.Text = "窗口居中";
            chkCenter.Location = new Point(16, 130);
            chkCenter.Size = new Size(100, 22);
            pg.Controls.Add(chkCenter);

            numWinW = new NumericUpDown();
            numWinW.Location = new Point(130, 128);
            numWinW.Size = new Size(72, 23);
            numWinW.Maximum = 10000M; numWinW.Increment = 160M;
            pg.Controls.Add(numWinW);

            Label lblX2 = new Label();
            lblX2.Text = "×";
            lblX2.Location = new Point(206, 132);
            lblX2.Size = new Size(14, 20);
            pg.Controls.Add(lblX2);

            numWinH = new NumericUpDown();
            numWinH.Location = new Point(222, 128);
            numWinH.Size = new Size(72, 23);
            numWinH.Maximum = 10000M; numWinH.Increment = 90M;
            pg.Controls.Add(numWinH);
            AddHint(pg, 302, 130, 326, "宽×高 填 0 = 只摆位置不改尺寸（推荐）");
        }

        private void BuildButtons()
        {
            btnApply = MakeButton("应用修改", 16, 512, 130, 34, Color.FromArgb(0, 120, 212), Color.White);
            btnApply.Click += delegate { OnApply(); };
            Controls.Add(btnApply);

            btnRestore = MakeButton("恢复原版", 156, 512, 130, 34, Color.Empty, Color.Empty);
            btnRestore.Click += delegate { OnRestore(); };
            Controls.Add(btnRestore);

            btnRefresh = MakeButton("刷新状态", 296, 512, 130, 34, Color.Empty, Color.Empty);
            btnRefresh.Click += delegate { RefreshStatus(); };
            Controls.Add(btnRefresh);

            btnOpenDir = MakeButton("打开游戏目录", 436, 512, 130, 34, Color.Empty, Color.Empty);
            btnOpenDir.Click += delegate { OnOpenDir(); };
            Controls.Add(btnOpenDir);

            lblLic = new Label();
            lblLic.Location = new Point(16, 552);
            lblLic.Size = new Size(424, 22);
            lblLic.ForeColor = Color.FromArgb(60, 60, 70);
            Controls.Add(lblLic);

            btnReg = MakeButton("输入注册码", 446, 548, 130, 26, Color.Empty, Color.Empty);
            btnReg.Click += delegate { OnRegister(); };
            Controls.Add(btnReg);

            // 未激活：积分改成每日领取，突进不可用，并加一个领取按钮
            btnDaily = new Button();
            btnDaily.Location = new Point(112, 28);
            btnDaily.Size = new Size(180, 25);
            btnDaily.BackColor = Color.FromArgb(0, 150, 90);
            btnDaily.ForeColor = Color.White;
            btnDaily.FlatStyle = FlatStyle.Flat;
            btnDaily.Visible = false;
            btnDaily.Click += delegate { OnDailyClaim(); };
            Controls.Add(btnDaily);
            btnDaily.BringToFront();
        }

        private static Button MakeButton(string text, int x, int y, int w, int h, Color back, Color fore)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, h);
            if (back != Color.Empty)
            {
                b.BackColor = back;
                b.ForeColor = fore;
                b.FlatStyle = FlatStyle.Flat;
            }
            return b;
        }

        private void BuildLogAndEgg()
        {
            Label lblLog = new Label();
            lblLog.Text = "操作日志:";
            lblLog.Location = new Point(16, 580);
            lblLog.Size = new Size(200, 22);
            Controls.Add(lblLog);

            txtLog = new TextBox();
            txtLog.Location = new Point(16, 604);
            txtLog.Size = new Size(648, 100);
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BackColor = Color.FromArgb(28, 30, 36);
            txtLog.ForeColor = Color.FromArgb(220, 224, 230);
            txtLog.Font = new Font("Consolas", 9F);
            Controls.Add(txtLog);

            // ---- 隐藏彩蛋：鼠标移到右下角才出现 ----
            eggHot = new Panel();
            eggHot.Location = new Point(16, 710);
            eggHot.Size = new Size(524, 32);
            eggHot.BackColor = Color.FromArgb(246, 247, 250);
            Controls.Add(eggHot);

            btnEgg = new Button();
            btnEgg.Text = "★ 彩蛋";
            btnEgg.Location = new Point(548, 714);
            btnEgg.Size = new Size(116, 30);
            btnEgg.Visible = false;
            btnEgg.FlatStyle = FlatStyle.Flat;
            btnEgg.BackColor = Color.FromArgb(255, 242, 204);
            btnEgg.ForeColor = Color.FromArgb(150, 88, 0);
            btnEgg.Click += delegate
            {
                using (EggForm ef = new EggForm()) ef.ShowDialog(this);
            };
            Controls.Add(btnEgg);
            btnEgg.BringToFront();

            eggHot.MouseEnter += delegate { UpdateEggVisibility(); };
            eggHot.MouseMove += delegate { UpdateEggVisibility(); };
            eggHot.BringToFront();
            txtLog.MouseMove += delegate { UpdateEggVisibility(); };
            MouseMove += delegate { UpdateEggVisibility(); };

            _eggTimer = new Timer();
            _eggTimer.Interval = 120;
            _eggTimer.Tick += delegate { UpdateEggVisibility(); };
            _eggTimer.Start();
        }

        // ================================================================ 版本 / 试用

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            try { if (_eggTimer != null) { _eggTimer.Stop(); _eggTimer.Dispose(); } } catch { }
            try { if (_icoBig != null) _icoBig.Dispose(); } catch { }
            try { if (_icoSmall != null) _icoSmall.Dispose(); } catch { }
            base.OnFormClosed(e);
        }

        private void ApplyEditionUi()
        {
            string ed = "全功能版";
            Text = "学校模拟器 · 搜打撤 修改器  v1.3  " + ed;
            lblLic.Text = "版本: " + ed;
            btnReg.Visible = false;

            bool trial = false;
            chkPoints.Enabled = !trial;
            numPoints.Enabled = !trial;
            btnDaily.Visible = trial;
            if (trial) lblPts.Text = "试用版：每天可领 " + Daily.TRIAL_COINS + " 金币（会员版可随意改）";

            chkDash.Enabled = !trial;
            numDash.Enabled = !trial;
            if (trial) lblDash.Text = "试用版不提供突进功能（会员版可设 0 秒 = 无限制）";

            RefreshDailyButton();
        }

        /// <summary>彩蛋按钮显隐：鼠标在热区内才显示，移开就藏起来。</summary>
        private void UpdateEggVisibility()
        {
            try
            {
                if (btnEgg == null) return;
                Point sp = Cursor.Position;
                bool show = InClientZone(sp) || InLogCorner(sp) || InHotPanel(sp) || OnEggButton(sp);
                if (btnEgg.Visible != show) btnEgg.Visible = show;
            }
            catch { }
        }

        private bool InClientZone(Point screenPt)
        {
            Point p = PointToClient(screenPt);
            return p.X >= ClientSize.Width - 180 && p.X <= ClientSize.Width
                && p.Y >= ClientSize.Height - 52 && p.Y <= ClientSize.Height;
        }

        private bool InLogCorner(Point screenPt)
        {
            if (txtLog == null || !txtLog.Visible) return false;
            Point lp = txtLog.PointToClient(screenPt);
            return lp.X >= 0 && lp.Y >= 0
                && lp.X <= txtLog.ClientSize.Width && lp.Y <= txtLog.ClientSize.Height
                && lp.X >= txtLog.ClientSize.Width - 180 && lp.Y >= txtLog.ClientSize.Height - 40;
        }

        private bool InHotPanel(Point screenPt)
        {
            if (eggHot == null || !eggHot.Visible) return false;
            Point hp = eggHot.PointToClient(screenPt);
            return hp.X >= 0 && hp.Y >= 0 && hp.X <= eggHot.ClientSize.Width && hp.Y <= eggHot.ClientSize.Height;
        }

        private bool OnEggButton(Point screenPt)
        {
            if (!btnEgg.Visible) return false;
            Point bp = btnEgg.PointToClient(screenPt);
            return bp.X >= 0 && bp.Y >= 0 && bp.X <= btnEgg.ClientSize.Width && bp.Y <= btnEgg.ClientSize.Height;
        }

        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        private const int WM_SETICON = 0x0080;
        private const int ICON_SMALL = 0, ICON_BIG = 1;

        /// <summary>把窗口图标(标题栏+任务栏)设成 exe 里嵌的游戏图标。</summary>
        private void ApplyAppIcon()
        {
            try
            {
                Icon src = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (src == null) return;
                _icoBig = new Icon(src, new Size(32, 32));
                _icoSmall = new Icon(src, new Size(16, 16));
                Icon = _icoBig;
                if (Handle != IntPtr.Zero)
                {
                    SendMessage(Handle, WM_SETICON, (IntPtr)ICON_BIG, _icoBig.Handle);
                    SendMessage(Handle, WM_SETICON, (IntPtr)ICON_SMALL, _icoSmall.Handle);
                }
                src.Dispose();
            }
            catch { }
        }

        private void RefreshDailyButton()
        {
            try
            {
                if (btnDaily == null || !btnDaily.Visible) return;
                if (Daily.CanClaimToday())
                {
                    btnDaily.Enabled = true;
                    btnDaily.Text = "领取今天的 " + Daily.TRIAL_COINS + " 金币";
                }
                else
                {
                    btnDaily.Enabled = false;
                    btnDaily.Text = "今天已领过，明天再来";
                }
            }
            catch { }
        }

        private void OnDailyClaim()
        {
            try
            {
                if (!Daily.CanClaimToday())
                {
                    Log("今天已经领过了（每天只能领 " + Daily.TRIAL_COINS + " 金币），明天再来。会员版可以随意修改积分。");
                    return;
                }
                if (!GuardClosed(true, "领取金币")) return;
                List<string> saves = Game.FindSaveFiles();
                if (saves.Count == 0) { Log("!! 没找到 sodada_save.json，先进游戏存一次档。"); return; }
                for (int i = 0; i < saves.Count; i++)
                {
                    long cur = ModsSettings.ReadPoints(saves[i]);
                    if (cur < 0) cur = 0;
                    string msg;
                    if (ModsSettings.SetSavePoints(saves[i], cur + Daily.TRIAL_COINS, out msg))
                    {
                        Log("每日金币 +" + Daily.TRIAL_COINS + "：" + msg);
                        Daily.MarkClaimed();
                    }
                    else Log("!! 领取失败: " + msg);
                }
                RefreshDailyButton();
                RefreshStatus();
            }
            catch (Exception ex) { Log("!! 领取出错: " + ex.Message); }
        }

        private void OnRegister()
        {
            using (RegForm rf = new RegForm())
            {
                if (rf.ShowDialog(this) != DialogResult.OK) return;
                Lic.Save(rf.KeyText);
                _activated = Lic.LoadActivated();
                Log(_activated ? "激活成功，已解锁全部功能，谢谢支持！" : "!! 注册码不正确，请核对机器码是否复制完整。");
                ApplyEditionUi();
            }
        }

        /// <summary>激活对话框：显示机器码 + 填注册码 + 购买入口。</summary>
        private class RegForm : Form
        {
            private TextBox txtKey;
            public string KeyText { get { return txtKey.Text; } }

            public RegForm()
            {
                Text = "激活会员版";
                ClientSize = new Size(470, 220);
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterParent;
                MaximizeBox = false;
                MinimizeBox = false;
                Font = new Font("Microsoft YaHei UI", 9F);
                BackColor = Color.FromArgb(248, 249, 251);
                try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

                Label l1 = new Label();
                l1.Text = "把这台电脑的「机器码」发给作者，拿到注册码后填在下面：";
                l1.Location = new Point(14, 12);
                l1.Size = new Size(440, 20);
                Controls.Add(l1);

                TextBox mc = new TextBox();
                mc.Text = Lic.MachineCode();
                mc.ReadOnly = true;
                mc.Location = new Point(14, 38);
                mc.Size = new Size(440, 25);
                mc.Font = new Font("Consolas", 11F, FontStyle.Bold);
                mc.BackColor = Color.White;
                Controls.Add(mc);

                Label l2 = new Label();
                l2.Text = "注册码：";
                l2.Location = new Point(14, 76);
                l2.Size = new Size(120, 20);
                Controls.Add(l2);

                txtKey = new TextBox();
                txtKey.Location = new Point(14, 98);
                txtKey.Size = new Size(440, 25);
                txtKey.Font = new Font("Consolas", 11F);
                Controls.Add(txtKey);

                Button buy = new Button();
                buy.Text = "购买 / 联系作者";
                buy.Location = new Point(14, 150);
                buy.Size = new Size(140, 32);
                buy.Click += delegate { OpenBuyInfo(this); };
                Controls.Add(buy);

                Button ok = new Button();
                ok.Text = "确定激活";
                ok.Location = new Point(274, 150);
                ok.Size = new Size(100, 32);
                ok.DialogResult = DialogResult.OK;
                ok.BackColor = Color.FromArgb(0, 120, 212);
                ok.ForeColor = Color.White;
                ok.FlatStyle = FlatStyle.Flat;
                Controls.Add(ok);

                Button no = new Button();
                no.Text = "取消";
                no.Location = new Point(384, 150);
                no.Size = new Size(70, 32);
                no.DialogResult = DialogResult.Cancel;
                Controls.Add(no);

                AcceptButton = ok;
                CancelButton = no;
            }
        }

        private static void OpenBuyInfo(IWin32Window owner)
        {
            try
            {
                string f = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "购买说明.txt");
                if (File.Exists(f)) Process.Start("notepad.exe", "\"" + f + "\"");
                else MessageBox.Show(owner, "同目录下没有找到「购买说明.txt」。", "购买 / 联系作者",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch { }
        }

        // ================================================================ 状态

        private void Log(string s)
        {
            txtLog.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + s + "\r\n");
        }

        private string GameDir { get { return txtGame.Text.Trim().TrimEnd('\\'); } }

        private void OnBrowse()
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "选择含有「学校模拟器.exe」的文件夹";
                if (Directory.Exists(GameDir)) d.SelectedPath = GameDir;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                txtGame.Text = d.SelectedPath;
                RefreshStatus();
            }
        }

        private void OnOpenDir()
        {
            try { Process.Start("explorer.exe", "\"" + GameDir + "\""); }
            catch (Exception ex) { Log("打开目录失败: " + ex.Message); }
        }

        private void RefreshStatus()
        {
            StringBuilder sb = new StringBuilder();
            string dir = GameDir;
            bool dirOk = Directory.Exists(dir);

            sb.Append("游戏目录: ");
            sb.Append(dirOk ? "正常" : "不存在");
            if (dirOk && !File.Exists(Path.Combine(dir, Game.ExeName)))
                sb.Append("  (未找到 " + Game.ExeName + ")");

            sb.Append("\r\n游戏进程: ");
            bool running = dirOk && Game.IsGameRunning(dir);
            sb.Append(running ? "运行中（改完需重启游戏生效）" : "未运行");

            sb.Append("\r\n覆盖包: ");
            string op = Path.Combine(dir, Game.OverridePack);
            if (File.Exists(op)) sb.Append("已安装 (" + (new FileInfo(op).Length / 1024) + " KB)");
            else sb.Append("未安装（原版状态）");

            List<string> saves = Game.FindSaveFiles();
            sb.Append("\r\n存档: ");
            if (saves.Count == 0) sb.Append("未找到");
            else sb.Append(saves[0]);

            lblStatus.Text = sb.ToString();
            SyncGfxFromSettings();
        }

        /// <summary>把 settings.cfg 里现在的画面设置读回界面，方便对照修改。</summary>
        private void SyncGfxFromSettings()
        {
            try
            {
                string cfg = Game.FindSettingsFile();
                if (cfg == null) return;
                string q = ModsSettings.GetSetting(cfg, "graphics_quality");
                int qi;
                if (q != null && int.TryParse(q, NumberStyles.Integer, CultureInfo.InvariantCulture, out qi) && qi >= 0 && qi <= 3)
                    cmbQuality.SelectedIndex = qi + 1;
                string en = ModsSettings.GetSetting(cfg, "enhanced_lighting");
                if (en != null) chkEnhanced.Checked = (en == "true");
                string rt = ModsSettings.GetSetting(cfg, "ray_tracing_pack");
                if (rt != null) chkRayTrace.Checked = (rt == "true");
                string lc = ModsSettings.GetSetting(cfg, "low_clouds");
                if (lc != null) chkLowClouds.Checked = (lc == "true");
                string ss = ModsSettings.GetSetting(cfg, "sunset_mode");
                if (ss != null) chkSunset.Checked = (ss == "true");
                string fv = ModsSettings.GetSetting(cfg, "fov");
                decimal fvd;
                if (fv != null && decimal.TryParse(fv, NumberStyles.Float, CultureInfo.InvariantCulture, out fvd)
                    && fvd >= numFov.Minimum && fvd <= numFov.Maximum) numFov.Value = fvd;
                string us = ModsSettings.GetSetting(cfg, "ui_scale");
                decimal usd;
                if (us != null && decimal.TryParse(us, NumberStyles.Float, CultureInfo.InvariantCulture, out usd)
                    && usd >= numUi.Minimum && usd <= numUi.Maximum) numUi.Value = usd;
            }
            catch { }
        }

        private bool GuardClosed(bool needClose, string what)
        {
            if (needClose && Game.IsGameRunning(GameDir))
            {
                Log("!! 游戏正在运行，" + what + "需要先完全退出游戏（否则会被覆盖）。");
                return false;
            }
            return true;
        }

        // ================================================================ 应用 / 恢复

        /// <summary>按界面状态组装请求，并套用试用版限制。返回 null 表示用户没勾任何项。</summary>
        private PatchRequest CollectRequest()
        {
            FeatureLimits lim = new FeatureLimits(_activated);
            bool clipped = false;

            if (!lim.CanDash && chkDash.Checked) { chkDash.Checked = false; clipped = true; }
            if (!lim.CanEditPoints && chkPoints.Checked) { chkPoints.Checked = false; clipped = true; }
            if (!lim.CanUseRoom && chkRoom.Checked) { chkRoom.Checked = false; clipped = true; }
            if (!lim.CanUseAdmin && chkAdmin.Checked) { chkAdmin.Checked = false; clipped = true; }
            if (!lim.CanDisableShadow && chkShadow.Checked) { chkShadow.Checked = false; clipped = true; }
            if (numHp.Value > (decimal)lim.MaxHp) { numHp.Value = (decimal)lim.MaxHp; clipped = true; }
            if (numDmg.Value > (decimal)lim.MaxDmg) { numDmg.Value = (decimal)lim.MaxDmg; clipped = true; }
            if (numScale.Value < (decimal)lim.MinRenderScale) { numScale.Value = (decimal)lim.MinRenderScale; clipped = true; }
            if (numFar.Value < lim.MinFarDist) { numFar.Value = lim.MinFarDist; clipped = true; }
            if (clipped) Log(lim.Summary());

            bool doScale = chkScale.Checked;
            bool doFar = chkFar.Checked;
            bool doGfx = doScale || doFar || chkShadow.Checked;

            PatchRequest req = new PatchRequest();
            req.GameDir = GameDir;
            req.Log = Log;
            req.DoHp = chkHp.Checked;
            req.Hp = (double)numHp.Value;
            req.DoDmg = chkDmg.Checked;
            req.Dmg = (double)numDmg.Value;
            req.DoDash = chkDash.Checked;
            req.DashCd = (double)numDash.Value;
            req.DoCenter = chkCenter.Checked;
            req.WinW = (int)numWinW.Value;
            req.WinH = (int)numWinH.Value;
            req.DoScriptGfx = doGfx;
            req.RenderScale = doScale ? (double)numScale.Value : 1.5;
            req.NoShadow = chkShadow.Checked;
            req.FarDist = doFar ? (int)numFar.Value : 0;
            req.DoRoom = chkRoom.Checked;
            req.DoAdmin = chkAdmin.Checked;
            req.DoInventory = chkInv.Checked;
            return req;
        }

        private void OnApply()
        {
            try
            {
                string dir = GameDir;
                if (!Directory.Exists(dir)) { Log("!! 游戏目录不存在: " + dir); return; }

                PatchRequest req = CollectRequest();
                bool doPts = chkPoints.Checked;
                bool doRes = chkRes.Checked;
                if (!req.AnyScriptChange && !doPts && !doRes) { Log("!! 至少勾选一项。"); return; }

                if (req.AnyScriptChange)
                {
                    if (!GuardClosed(true, "修改脚本")) return;
                    Core.BuildOverridePack(req);
                }

                if (doRes)
                {
                    if (!GuardClosed(true, "修改窗口分辨率")) return;
                    string rmsg;
                    if (ModsSettings.SetGameResolution(Game.FindSettingsFile(), (int)numResW.Value, (int)numResH.Value, out rmsg))
                        Log("窗口分辨率: " + rmsg);
                    else Log("!! 窗口分辨率设置失败: " + rmsg);
                }

                if (doPts)
                {
                    if (!GuardClosed(true, "写入积分")) return;
                    WritePoints((long)numPoints.Value);
                }

                ApplyGfxSettings();

                Log("完成。血量/伤害/突进/窗口居中的改动会在下次启动游戏时生效。");
                RefreshStatus();
            }
            catch (Exception ex)
            {
                Log("!! 出错: " + ex.Message);
            }
        }

        private void WritePoints(long points)
        {
            List<string> saves = Game.FindSaveFiles();
            if (saves.Count == 0) { Log("!! 没找到 sodada_save.json，先进游戏存一次档。"); return; }
            for (int i = 0; i < saves.Count; i++)
            {
                string msg;
                if (ModsSettings.SetSavePoints(saves[i], points, out msg))
                    Log("存档 " + Path.GetFileName(Path.GetDirectoryName(saves[i])) + ": " + msg + "（原文件已备份为 .trainer_bak）");
                else Log("!! 存档写入失败: " + msg);
            }
        }

        /// <summary>把画面/窗口那几项写进 settings.cfg（需要游戏已关闭）。</summary>
        private void ApplyGfxSettings()
        {
            string cfg = Game.FindSettingsFile();
            if (Game.IsGameRunning(GameDir))
            {
                Log("!! 游戏在运行：画面设置写不进 settings.cfg，请先关掉游戏再点一次。");
                return;
            }
            List<string> k = new List<string>();
            List<string> v = new List<string>();
            if (cmbQuality.SelectedIndex > 0) { k.Add("graphics_quality"); v.Add((cmbQuality.SelectedIndex - 1).ToString(CultureInfo.InvariantCulture)); }
            k.Add("enhanced_lighting"); v.Add(chkEnhanced.Checked ? "true" : "false");
            k.Add("ray_tracing_pack"); v.Add(chkRayTrace.Checked ? "true" : "false");
            k.Add("low_clouds"); v.Add(chkLowClouds.Checked ? "true" : "false");
            k.Add("sunset_mode"); v.Add(chkSunset.Checked ? "true" : "false");
            k.Add("fov"); v.Add(numFov.Value.ToString("F1", CultureInfo.InvariantCulture));
            k.Add("ui_scale"); v.Add(numUi.Value.ToString("F1", CultureInfo.InvariantCulture));
            string gmsg;
            if (ModsSettings.ApplyGameSettings(cfg, k, v, out gmsg)) Log("画面设置: " + gmsg + "  文件=" + cfg);
            else Log("画面设置: " + gmsg);
        }

        private void OnRestore()
        {
            try
            {
                string dir = GameDir;
                // 先确认游戏已关闭，再动文件（原实现先删包后检查，顺序反了）
                if (!GuardClosed(true, "恢复原版")) return;

                string op = Path.Combine(dir, Game.OverridePack);
                if (File.Exists(op)) { File.Delete(op); Log("已删除覆盖包 " + Game.OverridePack + "，脚本恢复原版。"); }
                else Log("覆盖包本来就不存在，脚本已是原版。");

                List<string> saves = Game.FindSaveFiles();
                for (int i = 0; i < saves.Count; i++)
                {
                    string bak = saves[i] + ".trainer_bak";
                    if (!File.Exists(bak)) continue;

                    long nowPts = ModsSettings.ReadPoints(saves[i]);
                    long bakPts = ModsSettings.ReadPoints(bak);
                    string q = "检测到积分备份，是否连积分一起还原？\r\n\r\n"
                             + "当前积分: " + (nowPts < 0 ? "?" : nowPts.ToString(CultureInfo.InvariantCulture)) + "\r\n"
                             + "备份积分: " + (bakPts < 0 ? "?" : bakPts.ToString(CultureInfo.InvariantCulture)) + "\r\n\r\n"
                             + "选「否」= 只恢复脚本，保留你现在的积分。";
                    DialogResult dr = MessageBox.Show(this, q, "恢复原版",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                    if (dr == DialogResult.Yes)
                    {
                        File.Copy(bak, saves[i], true);
                        Log("已还原存档: " + saves[i]);
                    }
                    else Log("已保留当前存档（积分未还原）。");
                }
                Log("恢复完成，重启游戏即可。");
                RefreshStatus();
            }
            catch (Exception ex)
            {
                Log("!! 恢复出错: " + ex.Message);
            }
        }
    }
}

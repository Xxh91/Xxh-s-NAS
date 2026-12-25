using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using VoiceChanger.Audio;

namespace VoiceChanger
{
    public partial class MainWindow : Window
    {
        private sealed class ParamRow
        {
            public Func<VoiceSettings, double> Get;
            public Action<VoiceSettings, double> Set;
            public Slider Slider;
            public TextBlock Value;
            public string Format = "0.0";
            public string Suffix = "";
        }

        private readonly ObservableCollection<Preset> _presets = new ObservableCollection<Preset>();
        private readonly List<ParamRow> _rows = new List<ParamRow>();
        private readonly DispatcherTimer _timer;

        private AudioEngine _engine;
        private VoiceSettings _settings = new VoiceSettings();

        private List<AudioDevice> _inputs = new List<AudioDevice>();
        private List<AudioDevice> _outputs = new List<AudioDevice>();

        private bool _suppress;
        private bool _running;
        private bool _ready;
        private int _fftSize = 1024;
        private int _infoToken;

        private readonly Brush _okBrush;
        private readonly Brush _warnBrush;
        private readonly Brush _dangerBrush;
        private readonly Brush _accentBrush;
        private readonly Brush _dimBrush;

        public MainWindow()
        {
            InitializeComponent();

            _okBrush = (Brush)FindResource("OkBrush");
            _warnBrush = (Brush)FindResource("WarnBrush");
            _dangerBrush = (Brush)FindResource("DangerBrush");
            _accentBrush = (Brush)FindResource("AccentBrush");
            _dimBrush = (Brush)FindResource("TextDimBrush");

            QualityCombo.Items.Add("低延迟 · 512");
            QualityCombo.Items.Add("平衡 · 1024");
            QualityCombo.Items.Add("高质量 · 2048");
            QualityCombo.SelectedIndex = 1;

            BuildParamPanel();
            LoadPresets();
            RefreshDevices();

            InputCombo.SelectionChanged += Device_SelectionChanged;
            OutputCombo.SelectionChanged += Device_SelectionChanged;
            MonitorCombo.SelectionChanged += Device_SelectionChanged;

            ApplySettingsToUi();

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
            _timer.Tick += (s, e) => UpdateMeters();
            _timer.Start();

            Closing += (s, e) =>
            {
                _timer.Stop();
                try { _engine?.Dispose(); } catch { }
            };

            _ready = true;
        }

        // =====================================================================
        // 参数面板
        // =====================================================================

        private void BuildParamPanel()
        {
            AddGroup("变声核心（决定像谁）");
            AddParam("音调", -12, 12, 0.1, s => s.PitchSemitones, (s, v) => s.PitchSemitones = (float)v, "0.0", " 半音");
            AddParam("共振峰", -50, 50, 1, s => s.FormantPercent, (s, v) => s.FormantPercent = (float)v, "0", "%");
            AddParam("干湿比", 0, 100, 1, s => s.DryWet * 100.0, (s, v) => s.DryWet = (float)(v / 100.0), "0", "%");
            AddParam("倒谱阶数", 20, 160, 2, s => s.EnvelopeOrder, (s, v) => s.EnvelopeOrder = (int)Math.Round(v), "0");

            AddGroup("音色均衡");
            AddParam("低频", -12, 12, 0.5, s => s.BassDb, (s, v) => s.BassDb = (float)v, "0.0", " dB");
            AddParam("临场感", -12, 12, 0.5, s => s.PresenceDb, (s, v) => s.PresenceDb = (float)v, "0.0", " dB");
            AddParam("高频", -12, 12, 0.5, s => s.TrebleDb, (s, v) => s.TrebleDb = (float)v, "0.0", " dB");

            AddGroup("空间与特效");
            AddParam("混响", 0, 100, 1, s => s.ReverbMix * 100.0, (s, v) => s.ReverbMix = (float)(v / 100.0), "0", "%");
            AddParam("混响空间", 0, 100, 1, s => s.ReverbSize * 100.0, (s, v) => s.ReverbSize = (float)(v / 100.0), "0", "%");
            AddParam("回声", 0, 100, 1, s => s.EchoMix * 100.0, (s, v) => s.EchoMix = (float)(v / 100.0), "0", "%");
            AddParam("回声延时", 40, 600, 5, s => s.EchoDelayMs, (s, v) => s.EchoDelayMs = (float)v, "0", " ms");
            AddParam("机器人", 0, 100, 1, s => s.RingModMix * 100.0, (s, v) => s.RingModMix = (float)(v / 100.0), "0", "%");
            AddParam("机器人频率", 10, 200, 1, s => s.RingModFreq, (s, v) => s.RingModFreq = (float)v, "0", " Hz");
            AddParam("沙哑失真", 0, 100, 1, s => s.Drive * 100.0, (s, v) => s.Drive = (float)(v / 100.0), "0", "%");

            AddGroup("动态与输出");
            AddParam("压缩", 0, 100, 1, s => s.Compressor * 100.0, (s, v) => s.Compressor = (float)(v / 100.0), "0", "%");
            AddParam("噪声门", -90, -30, 1, s => s.GateThresholdDb, (s, v) => s.GateThresholdDb = (float)v, "0", " dB");
            AddParam("输出音量", -24, 24, 0.5, s => s.OutputGainDb, (s, v) => s.OutputGainDb = (float)v, "0.0", " dB");

            AddGroup("开关");
            AddCheck("电话 / 对讲机音效（300–3400Hz 带通）", s => s.Telephone, (s, v) => s.Telephone = v);
            AddCheck("相位锁定（减少金属感，推荐开启）", s => s.PhaseLocking, (s, v) => s.PhaseLocking = v);
        }

        private void AddGroup(string title)
        {
            ParamPanel.Children.Add(new TextBlock
            {
                Text = title,
                Style = (Style)FindResource("SectionHeader")
            });
        }

        private void AddParam(string label, double min, double max, double step,
                              Func<VoiceSettings, double> get, Action<VoiceSettings, double> set,
                              string format, string suffix = "")
        {
            var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });

            var lbl = new TextBlock
            {
                Text = label,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(lbl, 0);
            grid.Children.Add(lbl);

            var slider = new Slider
            {
                Minimum = min,
                Maximum = max,
                SmallChange = step,
                LargeChange = step * 5,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(slider, 1);
            grid.Children.Add(slider);

            var value = new TextBlock
            {
                Text = "-",
                FontSize = 12,
                Foreground = _dimBrush,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(value, 2);
            grid.Children.Add(value);

            var row = new ParamRow
            {
                Get = get,
                Set = set,
                Slider = slider,
                Value = value,
                Format = format,
                Suffix = suffix
            };

            slider.ValueChanged += (s, e) =>
            {
                if (_suppress) return;
                row.Set(_settings, slider.Value);
                UpdateRowText(row);
                PushSettings();
            };

            _rows.Add(row);
            ParamPanel.Children.Add(grid);
        }

        private void AddCheck(string label, Func<VoiceSettings, bool> get, Action<VoiceSettings, bool> set)
        {
            var cb = new CheckBox
            {
                Content = label,
                Margin = new Thickness(0, 5, 0, 3),
                Tag = new object[] { get, set }
            };
            cb.Checked += Check_Changed;
            cb.Unchecked += Check_Changed;
            cb.IsChecked = get(_settings);
            ParamPanel.Children.Add(cb);
        }

        private void Check_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppress) return;
            var cb = (CheckBox)sender;
            var pair = (object[])cb.Tag;
            ((Action<VoiceSettings, bool>)pair[1])(_settings, cb.IsChecked == true);
            PushSettings();
        }

        private void UpdateRowText(ParamRow row)
        {
            row.Value.Text = row.Get(_settings).ToString(row.Format) + row.Suffix;
        }

        private void PushSettings()
        {
            _engine?.UpdateSettings(_settings);
        }

        private void ApplySettingsToUi()
        {
            _suppress = true;
            try
            {
                foreach (var row in _rows)
                {
                    double v = row.Get(_settings);
                    if (v < row.Slider.Minimum) v = row.Slider.Minimum;
                    if (v > row.Slider.Maximum) v = row.Slider.Maximum;
                    row.Slider.Value = v;
                    UpdateRowText(row);
                }

                foreach (var child in ParamPanel.Children)
                {
                    if (child is CheckBox cb)
                    {
                        var pair = (object[])cb.Tag;
                        cb.IsChecked = ((Func<VoiceSettings, bool>)pair[0])(_settings);
                    }
                }
            }
            finally
            {
                _suppress = false;
            }
            PushSettings();
        }

        // =====================================================================
        // 设备
        // =====================================================================

        private void RefreshDevices()
        {
            string prevIn = (InputCombo.SelectedItem as AudioDevice)?.Id;
            string prevOut = (OutputCombo.SelectedItem as AudioDevice)?.Id;
            string prevMon = (MonitorCombo.SelectedItem as AudioDevice)?.Id;

            _inputs = DeviceManager.Inputs();
            _outputs = DeviceManager.Outputs();

            InputCombo.ItemsSource = _inputs;
            OutputCombo.ItemsSource = _outputs;

            var monList = new List<AudioDevice> { AudioDevice.None("（不使用，推荐耳机时才开）") };
            monList.AddRange(_outputs.Where(d => !d.IsVirtualCable));
            MonitorCombo.ItemsSource = monList;

            InputCombo.SelectedItem = _inputs.FirstOrDefault(d => d.Id == prevIn)
                                      ?? DeviceManager.FindDefaultMicrophone(_inputs);

            OutputCombo.SelectedItem = _outputs.FirstOrDefault(d => d.Id == prevOut)
                                       ?? DeviceManager.FindCableInput(_outputs)
                                       ?? DeviceManager.FindDefaultSpeaker(_outputs);

            MonitorCombo.SelectedItem = monList.FirstOrDefault(d => d.Id == prevMon) ?? monList[0];

            UpdateCableStatus();
            UpdateDeviceInfo();
        }

        private void UpdateCableStatus()
        {
            var cableOut = DeviceManager.FindCableOutput(_inputs);
            var cableIn = DeviceManager.FindCableInput(_outputs);
            bool ok = cableOut != null && cableIn != null;

            if (ok)
            {
                CablePill.Background = new SolidColorBrush(Color.FromArgb(0x33, 0x3F, 0xC0, 0x8A));
                CablePill.BorderBrush = _okBrush;
                CableText.Text = "● 虚拟声卡就绪  (CABLE Output)";
                InstallCableBtn.Visibility = Visibility.Collapsed;
            }
            else
            {
                CablePill.Background = new SolidColorBrush(Color.FromArgb(0x33, 0xE0, 0x60, 0x5A));
                CablePill.BorderBrush = _dangerBrush;
                CableText.Text = "● 未检测到虚拟声卡 — 点「安装虚拟声卡」";
                InstallCableBtn.Visibility = Visibility.Visible;
            }
        }

        /// <summary>
        /// 后台线程读取设备格式再回填。device.AudioClient.MixFormat 是 COM 调用，
        /// 某些声卡驱动上要 2~3 秒，绝对不能放在 UI 线程上同步读。
        /// </summary>
        private void UpdateDeviceInfo()
        {
            int token = ++_infoToken;

            var inp = InputCombo.SelectedItem as AudioDevice;
            var outp = OutputCombo.SelectedItem as AudioDevice;
            var mon = MonitorCombo.SelectedItem as AudioDevice;

            InputInfo.Text = inp == null ? "" : "读取中…";
            OutputInfo.Text = outp == null ? "" : "读取中…";
            MonitorInfo.Text = (mon == null || mon.IsNone) ? "不监听" : "读取中…";

            System.Threading.Tasks.Task.Run(() =>
            {
                string a = Describe(inp), b = Describe(outp), c = Describe(mon);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (token != _infoToken) return;   // 已经切到别的设备了
                    InputInfo.Text = a;
                    OutputInfo.Text = b;
                    MonitorInfo.Text = c;
                }));
            });
        }

        private static string Describe(AudioDevice d)
            => d == null ? "" : d.IsNone ? "不监听" : d.Info.ToString();

        private void Device_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateDeviceInfo();
            if (!_ready || !_running) return;

            // 运行中热切换设备
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try { StartAudio(); }
                catch (Exception ex) { SetStatus("切换设备失败：" + ex.Message); }
            }), DispatcherPriority.Background);
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            bool wasRunning = _running;
            if (wasRunning) StopAudio();
            RefreshDevices();
            SetStatus(wasRunning
                ? "设备已刷新，点「开始变声」重新启动。"
                : "设备列表已刷新。");
        }

        private void InstallCable_Click(object sender, RoutedEventArgs e)
        {
            var candidates = new List<string>
            {
                Path.Combine(AppContext.BaseDirectory, "安装虚拟声卡.bat"),
                Path.Combine(AppContext.BaseDirectory, "tools", "安装虚拟声卡.bat"),
                Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "安装虚拟声卡.bat"))
            };

            foreach (var c in candidates)
            {
                if (File.Exists(c))
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = c,
                            UseShellExecute = true,
                            Verb = "runas",
                            WorkingDirectory = Path.GetDirectoryName(c) ?? AppContext.BaseDirectory
                        });
                        SetStatus("已启动虚拟声卡安装程序，装完请重启电脑，再回来点「刷新设备」。");
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("启动安装脚本失败：\n\n" + ex.Message +
                                        "\n\n请手动双击运行「安装虚拟声卡.bat」。",
                            "实时变声器", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                    return;
                }
            }

            MessageBox.Show("找不到「安装虚拟声卡.bat」。\n\n请到项目目录手动运行它，或到 vb-audio.com 下载 VB-CABLE。",
                "实时变声器", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // =====================================================================
        // 预设
        // =====================================================================

        private void LoadPresets()
        {
            _presets.Clear();
            foreach (var p in PresetStore.LoadAll()) _presets.Add(p);
            PresetList.ItemsSource = _presets;
            PresetList.SelectedIndex = 0;
        }

        private void PresetList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!(PresetList.SelectedItem is Preset p)) return;
            _settings = p.Settings.Clone();
            ApplySettingsToUi();
            SetStatus($"已应用预设「{p.Name}」。点「开始变声」生效。");
        }

        private void SavePreset_Click(object sender, RoutedEventArgs e)
        {
            string name = Prompt.Show(this, "另存为预设", "给这个音色起个名字：", "我的音色");
            if (string.IsNullOrWhiteSpace(name)) return;

            name = name.Trim();
            var existing = _presets.FirstOrDefault(p => !p.BuiltIn && p.Name == name);
            if (existing != null)
            {
                existing.Settings = _settings.Clone();
                PresetList.Items.Refresh();
                SetStatus("已覆盖预设：" + name);
            }
            else
            {
                var p = new Preset(name, _settings.Clone(), false);
                _presets.Add(p);
                PresetList.SelectedItem = p;
                SetStatus("已保存预设：" + name);
            }

            try { PresetStore.SaveUser(_presets); }
            catch (Exception ex) { MessageBox.Show("保存预设失败：" + ex.Message, "实时变声器"); }
        }

        private void DeletePreset_Click(object sender, RoutedEventArgs e)
        {
            if (!(PresetList.SelectedItem is Preset p)) return;
            if (p.BuiltIn)
            {
                MessageBox.Show("内置预设不能删除。\n你可以先「另存为」一个新预设再改。",
                    "实时变声器", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _presets.Remove(p);
            try { PresetStore.SaveUser(_presets); }
            catch (Exception ex) { MessageBox.Show("保存失败：" + ex.Message, "实时变声器"); }
            SetStatus("已删除预设：" + p.Name);
        }

        private void Reset_Click(object sender, RoutedEventArgs e)
        {
            _settings = new VoiceSettings();
            ApplySettingsToUi();
            SetStatus("参数已恢复默认。");
        }

        private void Help_Click(object sender, RoutedEventArgs e)
        {
            HelpWindow.Show(this);
        }

        // =====================================================================
        // 启动 / 停止
        // =====================================================================

        private void Quality_Changed(object sender, SelectionChangedEventArgs e)
        {
            int size = QualityCombo.SelectedIndex == 0 ? 512
                     : QualityCombo.SelectedIndex == 2 ? 2048 : 1024;
            if (size == _fftSize) return;

            _fftSize = size;
            if (_running)
            {
                StopAudio();
                SetStatus("音质已切换为 " + size + " 点 FFT，请重新点「开始变声」。");
            }
        }

        private void Toggle_Click(object sender, RoutedEventArgs e)
        {
            if (_running) StopAudio();
            else
            {
                try { StartAudio(); }
                catch (Exception ex) { ShowStartError(ex); }
            }
        }

        private void StartAudio()
        {
            var input = InputCombo.SelectedItem as AudioDevice;
            var output = OutputCombo.SelectedItem as AudioDevice;
            var mon = MonitorCombo.SelectedItem as AudioDevice;

            if (input == null) { SetStatus("请先选择麦克风。"); return; }
            if (output == null) { SetStatus("请先选择变声输出设备。"); return; }

            if (mon != null && mon.IsNone) mon = null;
            if (mon != null && mon.Id == output.Id)
            {
                SetStatus("监听设备不能和虚拟声卡输出相同，已自动关闭监听。");
                mon = null;
            }

            StopAudio();

            _engine = new AudioEngine(_fftSize);
            _engine.Message += msg => Dispatcher.BeginInvoke(new Action(() => SetStatus(msg)));
            _engine.UpdateSettings(_settings);
            _engine.Start(input, output, mon);

            _running = true;
            ToggleBtn.Content = "停止变声";
            ToggleBtn.Style = (Style)FindResource("StopButton");

            string warn = output.IsVirtualCable
                ? ""
                : "  ⚠ 输出设备不是虚拟声卡，微信/腾讯会议读不到变声后的声音！";

            SetStatus($"正在变声（算法延迟约 {_engine.LatencyMs} ms）。" +
                      "现在到微信 / 腾讯会议里把麦克风选成 “CABLE Output (VB-Audio Virtual Cable)”。" + warn);
        }

        private void StopAudio()
        {
            try { _engine?.Dispose(); } catch { }
            _engine = null;
            _running = false;

            ToggleBtn.Content = "开始变声";
            ToggleBtn.Style = (Style)FindResource("AccentButton");

            InLevelFill.Width = 0;
            OutLevelFill.Width = 0;
        }

        private void ShowStartError(Exception ex)
        {
            StopAudio();
            string msg =
                "启动音频失败：\n\n" + ex.Message + "\n\n" +
                "常见原因：\n" +
                "· 麦克风被其它程序独占 —— 关掉正在占用麦克风的软件再试\n" +
                "· 虚拟声卡采样率不匹配 —— 到「声音设置 → 更多声音设置 → CABLE Input → 属性 → 高级」\n" +
                "  把采样率设成「2 声道, 48000 Hz」\n" +
                "· 麦克风权限未开启 —— 设置 → 隐私和安全性 → 麦克风 → 允许桌面应用访问\n" +
                "· 设备已被拔掉 —— 点「刷新设备」";

            MessageBox.Show(msg, "实时变声器", MessageBoxButton.OK, MessageBoxImage.Warning);
            SetStatus("启动失败，详见弹窗提示。");
        }

        // =====================================================================
        // 电平表 / 状态
        // =====================================================================

        private void UpdateMeters()
        {
            float inLv = _engine?.InputLevel ?? 0f;
            float outLv = _engine?.OutputLevel ?? 0f;

            SetBar(InLevelTrack, InLevelFill, inLv, _okBrush);
            SetBar(OutLevelTrack, OutLevelFill, outLv, _accentBrush);
        }

        private void SetBar(Border track, Border fill, float level, Brush normal)
        {
            double w = track.ActualWidth;
            if (w <= 0) return;

            double norm = Math.Sqrt(Math.Clamp(level, 0f, 1f));
            fill.Width = Math.Max(0, Math.Min(w, norm * w));

            fill.Background = level >= 0.99f ? _dangerBrush
                            : level >= 0.80f ? _warnBrush
                            : normal;
        }

        private void SetStatus(string text)
        {
            StatusText.Text = text;
        }
    }
}

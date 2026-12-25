using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VoiceChanger
{
    /// <summary>简易输入框（WPF 没有内置 InputBox）。</summary>
    public static class Prompt
    {
        public static string Show(Window owner, string title, string label, string defaultValue)
        {
            var win = new Window
            {
                Title = title,
                Width = 400,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = owner,
                ResizeMode = ResizeMode.NoResize,
                Background = (Brush)Application.Current.FindResource("PanelBrush"),
                Foreground = (Brush)Application.Current.FindResource("TextBrush"),
                ShowInTaskbar = false
            };

            var root = new StackPanel { Margin = new Thickness(18) };

            root.Children.Add(new TextBlock
            {
                Text = label,
                Margin = new Thickness(0, 0, 0, 8),
                Foreground = (Brush)Application.Current.FindResource("TextBrush")
            });

            var box = new TextBox
            {
                Text = defaultValue,
                Height = 30,
                FontSize = 13,
                Padding = new Thickness(8, 4, 8, 4),
                Background = (Brush)Application.Current.FindResource("PanelAltBrush"),
                Foreground = (Brush)Application.Current.FindResource("TextBrush"),
                BorderBrush = (Brush)Application.Current.FindResource("BorderLineBrush"),
                CaretBrush = (Brush)Application.Current.FindResource("TextBrush"),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            root.Children.Add(box);

            string result = null;

            var ok = new Button
            {
                Content = "确定",
                Width = 84,
                Margin = new Thickness(0, 16, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Right
            };
            ok.Click += (s, e) => { result = box.Text; win.DialogResult = true; };
            ok.IsDefault = true;

            var cancel = new Button
            {
                Content = "取消",
                Width = 84,
                Margin = new Thickness(8, 16, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Right
            };
            cancel.IsCancel = true;

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            root.Children.Add(buttons);

            win.Content = root;
            win.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };

            return win.ShowDialog() == true ? result : null;
        }
    }

    /// <summary>接入教程窗口。</summary>
    public static class HelpWindow
    {
        public static void Show(Window owner)
        {
            var win = new Window
            {
                Title = "接入微信 / 腾讯会议 · 教程",
                Width = 720,
                Height = 640,
                Owner = owner,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = (Brush)Application.Current.FindResource("PanelBrush"),
                Foreground = (Brush)Application.Current.FindResource("TextBrush"),
                ShowInTaskbar = false
            };

            var grid = new Grid { Margin = new Thickness(16) };
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var box = new TextBox
            {
                Text = Text,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new FontFamily("Microsoft YaHei UI, Consolas"),
                FontSize = 12.5,
                Padding = new Thickness(14),
                Background = (Brush)Application.Current.FindResource("BgBrush"),
                Foreground = (Brush)Application.Current.FindResource("TextBrush"),
                BorderBrush = (Brush)Application.Current.FindResource("BorderLineBrush"),
                BorderThickness = new Thickness(1)
            };
            Grid.SetRow(box, 0);
            grid.Children.Add(box);

            var close = new Button
            {
                Content = "知道了",
                Width = 96,
                Margin = new Thickness(0, 14, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Right
            };
            close.Click += (s, e) => win.Close();
            close.IsDefault = true;
            close.IsCancel = true;
            Grid.SetRow(close, 1);
            grid.Children.Add(close);

            win.Content = grid;
            win.ShowDialog();
        }

        public const string Text = @"【实时变声器 · 接入微信 / 腾讯会议 完整教程】

────────────────────────────────
第一步：确认虚拟声卡已安装
────────────────────────────────
1. 双击运行本目录下的「安装虚拟声卡.bat」，弹出的 UAC 窗口点「是」。
2. 安装程序里点 “Install Driver”。
3. **重启电脑**（驱动必须重启后才生效）。
4. 重启后回到本程序，点「刷新设备」，右上角的状态应变成绿色的
   “虚拟声卡就绪”。

────────────────────────────────
第二步：启动变声
────────────────────────────────
1. 「① 麦克风」选你的真实麦克风（例如 麦克风阵列 (Realtek)）。
2. 「② 变声输出」选 “CABLE Input (VB-Audio Virtual Cable)”。
3. 「③ 监听耳机」建议选你的耳机 —— 这样你能实时听到变声效果。
   ⚠ 千万别选扬声器，会啸叫。
4. 左侧挑一个预设音色（温柔女声 / 磁性大叔 / 机器人…），
   再点右下角「开始变声」。
5. 对着麦克风说话，「输入 / 输出」两条电平条应该都在跳。

────────────────────────────────
第三步：在微信 / 腾讯会议里选麦克风
────────────────────────────────
变声后的声音是通过虚拟声卡“CABLE Output”这个录音设备暴露出来的，
所以只要把软件里的麦克风切成它就行：

▶ 腾讯会议
   会议中 点「麦克风」右侧的 ▾ → 「选择其他设备」→
   选中 “CABLE Output (VB-Audio Virtual Cable)”。
   （设置 → 音频 → 麦克风 里也能改）

▶ 微信（语音/视频通话）
   通话窗口里 点麦克风图标旁的 ▾ → 「麦克风」→
   选 “CABLE Output (VB-Audio Virtual Cable)”。

▶ 钉钉 / QQ / Zoom / OBS 同理，凡是能选麦克风的地方都选 CABLE Output。

────────────────────────────────
常见问题
────────────────────────────────
Q: 对方听不到声音？
   · 确认本程序的状态是「正在变声」，且输出电平条在跳。
   · 确认微信/腾讯会议里麦克风选的是 CABLE Output，不是你的真实麦克风。
   · 检查 Windows 设置 → 隐私和安全性 → 麦克风 → 允许桌面应用访问麦克风。

Q: 有回声 / 啸叫？
   · 监听设备必须用耳机，不要用扬声器。
   · 「③ 监听耳机」直接选「（不使用）」即可关掉监听。

Q: 声音断断续续 / 有爆音？
   · 右键任务栏音量图标 → 声音设置 → 更多声音设置 →
     找到 “CABLE Input” → 属性 → 高级 → 采样率选 “2 声道, 48000 Hz”。
   · 在「参数调节」右上角把音质从「高质量」调成「平衡」或「低延迟」。

Q: 变声后不像目标性别？
   · 「音调」只改变音高，「共振峰」才决定音色粗细。
     想要女声：音调 +5、共振峰 +20 左右。
     想要男声：音调 -5、共振峰 -18 左右。
   · 共振峰绝对值给大了会有“电子味”，±35 以内比较自然。

Q: 想听到自己的原声做对比？
   · 把「干湿比」调到 50%，原声和变声各一半。
";
    }
}

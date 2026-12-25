namespace ScreenGuard.Core;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Ctrl = 1,
    Alt = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>
/// 把 "Ctrl+Shift+Alt+Win+M" 之类的字符串解析成键码 + 修饰键。
/// 大屏端用它装键盘钩子，教师端用它校验老师填的热键格式。
/// </summary>
public static class HotkeyParser
{
    /// <summary>解析。VirtualKey 为 0 表示无法识别。</summary>
    public static (int VirtualKey, HotkeyModifiers Modifiers) Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (0, HotkeyModifiers.None);

        var mods = HotkeyModifiers.None;
        var key = 0;

        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var part = raw.ToUpperInvariant();
            switch (part)
            {
                case "CTRL":
                case "CONTROL": mods |= HotkeyModifiers.Ctrl; continue;
                case "ALT": mods |= HotkeyModifiers.Alt; continue;
                case "SHIFT": mods |= HotkeyModifiers.Shift; continue;
                case "WIN":
                case "WINDOWS": mods |= HotkeyModifiers.Win; continue;
                case "META": mods |= HotkeyModifiers.Win; continue;
            }

            if (part.Length == 1 && part[0] is >= 'A' and <= 'Z') { key = part[0]; continue; }
            if (part.Length == 1 && part[0] is >= '0' and <= '9') { key = part[0]; continue; }

            if (part.StartsWith('F') && int.TryParse(part[1..], out var fn) && fn is >= 1 and <= 24)
            {
                key = 0x70 + (fn - 1);
                continue;
            }

            switch (part)
            {
                case "ESC":
                case "ESCAPE": key = 0x1B; continue;
                case "SPACE": key = 0x20; continue;
                case "ENTER": key = 0x0D; continue;
                case "TAB": key = 0x09; continue;
                case "INS":
                case "INSERT": key = 0x2D; continue;
                case "DEL":
                case "DELETE": key = 0x2E; continue;
                case "HOME": key = 0x24; continue;
                case "END": key = 0x23; continue;
            }
        }

        return (key, mods);
    }

    /// <summary>把解析结果还原成规范写法，用于显示。</summary>
    public static string Format(int virtualKey, HotkeyModifiers mods)
    {
        if (virtualKey == 0) return "";

        var parts = new List<string>();
        if (mods.HasFlag(HotkeyModifiers.Ctrl)) parts.Add("Ctrl");
        if (mods.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (mods.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (mods.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");

        if (virtualKey is >= 'A' and <= 'Z' or >= '0' and <= '9')
            parts.Add(((char)virtualKey).ToString());
        else if (virtualKey is >= 0x70 and <= 0x87)
            parts.Add("F" + (virtualKey - 0x70 + 1));
        else
            parts.Add("0x" + virtualKey.ToString("X2"));

        return string.Join("+", parts);
    }
}

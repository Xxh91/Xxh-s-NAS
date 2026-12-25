namespace ScreenGuard.Core;

/// <summary>
/// 「秘密解锁序列」——在锁屏界面上按一串按键直接解锁（上上下下左左右右）。
///
/// ⚠ 安全提醒（一定要看）：
///   这是一个**固定不变、而且全世界都知道**的序列（Konami Code，游戏圈几乎人人会背）。
///   一旦启用且不附加任何条件，知道这个梗的学生在锁屏界面上按一遍就能直接进系统。
///   所以它只适合当「老师的兜底后门」，不能当主要解锁方式（主要方式应该是 U 盘密钥）。
///
///   想降低风险，两种办法（配置里都留了开关）：
///     · RequireCtrl/Alt/Shift —— 要求按住修饰键才算（学生不会去试 Ctrl+上上下下…）
///     · RequirePassword        —— 序列对了之后再弹口令框，还是要输口令
/// </summary>
public sealed class SecretUnlockConfig
{
    /// <summary>是否启用秘密解锁序列。</summary>
    public bool Enabled { get; set; } = false;

    /// <summary>
    /// 按键序列。支持中文箭头 ↑↓←→，也支持英文单词 Up/Down/Left/Right（逗号分隔）。
    /// 默认就是你说的「上上下下左左右右」。
    /// </summary>
    public string Sequence { get; set; } = "Up,Up,Down,Down,Left,Right,Left,Right";

    /// <summary>必须按住 Ctrl 才算。</summary>
    public bool RequireCtrl { get; set; } = false;

    /// <summary>必须按住 Alt 才算。</summary>
    public bool RequireAlt { get; set; } = false;

    /// <summary>必须按住 Shift 才算。</summary>
    public bool RequireShift { get; set; } = false;

    /// <summary>
    /// true  = 序列按对了之后弹出口令框，还要输口令才解锁（更安全）
    /// false = 序列按对了直接解锁（就是你要的效果）
    /// </summary>
    public bool RequirePassword { get; set; } = false;

    /// <summary>整串按键要在多少毫秒内按完，超时重新计算。0 = 不限时。</summary>
    public int TimeoutMs { get; set; } = 5000;

    public SecretUnlockConfig Clone() => new()
    {
        Enabled = Enabled,
        Sequence = Sequence,
        RequireCtrl = RequireCtrl,
        RequireAlt = RequireAlt,
        RequireShift = RequireShift,
        RequirePassword = RequirePassword,
        TimeoutMs = TimeoutMs,
    };

    /// <summary>解析成虚拟键码数组。无法识别时返回空数组。</summary>
    public int[] ParsePattern() => SecretSequence.Parse(Sequence);

    /// <summary>给人看的写法，例如「↑ ↑ ↓ ↓ ← → ← →」。</summary>
    public string Describe() => SecretSequence.Describe(ParsePattern());

    /// <summary>是否配置得能用。</summary>
    public bool IsUsable => Enabled && ParsePattern().Length >= 2;
}

/// <summary>秘密解锁序列的解析与匹配。</summary>
public static class SecretSequence
{
    public const int VkLeft = 0x25;
    public const int VkUp = 0x26;
    public const int VkRight = 0x27;
    public const int VkDown = 0x28;

    private static readonly Dictionary<string, int> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["UP"] = VkUp,
        ["DOWN"] = VkDown,
        ["LEFT"] = VkLeft,
        ["RIGHT"] = VkRight,
        ["上"] = VkUp,
        ["下"] = VkDown,
        ["左"] = VkLeft,
        ["右"] = VkRight,
        ["ENTER"] = 0x0D,
        ["RETURN"] = 0x0D,
        ["SPACE"] = 0x20,
        ["TAB"] = 0x09,
        ["ESC"] = 0x1B,
        ["ESCAPE"] = 0x1B,
    };

    /// <summary>
    /// 解析序列文本。分隔符可以是逗号、空格、加号、顿号、箭头；
    /// 也直接接受连写的「↑↑↓↓←→←→」。
    /// </summary>
    public static int[] Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<int>();

        var result = new List<int>();
        var token = new System.Text.StringBuilder();

        void Flush()
        {
            var t = token.ToString().Trim();
            token.Clear();
            if (t.Length == 0) return;
            if (TryParseToken(t, out var vk)) result.Add(vk);
        }

        foreach (var ch in text)
        {
            switch (ch)
            {
                // 箭头直接当单个按键
                case '↑': Flush(); result.Add(VkUp); continue;
                case '↓': Flush(); result.Add(VkDown); continue;
                case '←': Flush(); result.Add(VkLeft); continue;
                case '→': Flush(); result.Add(VkRight); continue;

                case ',':
                case '，':
                case ' ':
                case '+':
                case '、':
                case ';':
                case '；':
                case '|':
                    Flush();
                    continue;

                default:
                    token.Append(ch);
                    continue;
            }
        }
        Flush();

        return result.ToArray();
    }

    private static bool TryParseToken(string t, out int vk)
    {
        vk = 0;
        if (Named.TryGetValue(t, out var named)) { vk = named; return true; }

        if (t.Length == 1)
        {
            var c = char.ToUpperInvariant(t[0]);
            if (c is >= 'A' and <= 'Z') { vk = c; return true; }
            if (c is >= '0' and <= '9') { vk = c; return true; }
            switch (c)
            {
                case '↑': vk = VkUp; return true;
                case '↓': vk = VkDown; return true;
                case '←': vk = VkLeft; return true;
                case '→': vk = VkRight; return true;
            }
        }

        if (t.Length is >= 2 and <= 3 && (t[0] == 'F' || t[0] == 'f') &&
            int.TryParse(t.AsSpan(1), out var fn) && fn is >= 1 and <= 24)
        {
            vk = 0x70 + (fn - 1);
            return true;
        }

        return false;
    }

    /// <summary>把键码数组还原成箭头写法，给界面显示用。</summary>
    public static string Describe(IReadOnlyList<int> pattern)
    {
        if (pattern.Count == 0) return "（未配置）";

        var parts = new List<string>(pattern.Count);
        foreach (var vk in pattern)
        {
            parts.Add(vk switch
            {
                VkUp => "↑",
                VkDown => "↓",
                VkLeft => "←",
                VkRight => "→",
                0x0D => "回车",
                0x20 => "空格",
                0x09 => "Tab",
                0x1B => "Esc",
                >= 'A' and <= 'Z' => ((char)vk).ToString(),
                >= '0' and <= '9' => ((char)vk).ToString(),
                >= 0x70 and <= 0x87 => "F" + (vk - 0x70 + 1),
                _ => "0x" + vk.ToString("X2"),
            });
        }
        return string.Join(" ", parts);
    }
}

/// <summary>
/// 滚动窗口式的序列匹配器。
///
/// 为什么用「滚动窗口」而不是「逐位比对 + 不匹配就重来」：
///   对于 ↑↑↓↓ 这种**前缀本身重复**的序列，逐位比对的朴素写法会漏判。
///   例：输入 ↑↑↑↓↓，最后四个键正好是 ↑↑↓↓，应该算匹配成功，
///       但朴素写法在第三个 ↑ 处会重置计数，导致漏判。
///   滚动窗口只比较「最近 N 个键」，永远和「最后 N 个键是否等于模式」等价，不会漏。
/// </summary>
public sealed class SecretSequenceMatcher
{
    private readonly int[] _pattern;
    private readonly (int Vk, DateTime At)[] _window;
    private int _head;   // 下一个写入位置
    private int _count;  // 已填充数量（最多等于 pattern 长度）

    public SecretSequenceMatcher(IReadOnlyList<int> pattern)
    {
        _pattern = pattern?.ToArray() ?? Array.Empty<int>();
        _window = new (int, DateTime)[Math.Max(1, _pattern.Length)];
    }

    public int Length => _pattern.Length;
    public bool IsConfigured => _pattern.Length >= 2;

    public void Reset()
    {
        _head = 0;
        _count = 0;
    }

    /// <summary>喂一个按键。返回 true 表示刚凑齐完整序列。</summary>
    public bool Feed(int vk, DateTime now, int timeoutMs)
    {
        if (!IsConfigured) return false;

        // 超时：整串按键必须在一段时间内按完
        if (timeoutMs > 0 && _count > 0 && (now - OldestAt()).TotalMilliseconds > timeoutMs)
            Reset();

        _window[_head] = (vk, now);
        _head = (_head + 1) % _pattern.Length;
        if (_count < _pattern.Length) _count++;

        if (_count < _pattern.Length) return false;

        // 窗口已满：按时间顺序比较（最老的一个正好在 _head）
        for (var i = 0; i < _pattern.Length; i++)
        {
            var idx = (_head + i) % _pattern.Length;
            if (_window[idx].Vk != _pattern[i]) return false;
        }

        Reset();
        return true;
    }

    private DateTime OldestAt()
    {
        if (_count == 0) return DateTime.MinValue;
        // 没写满时最老的在索引 0；写满后最老的就是 _head 指向的位置
        return _count == _pattern.Length ? _window[_head].At : _window[0].At;
    }
}

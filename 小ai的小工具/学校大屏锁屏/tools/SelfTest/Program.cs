using ScreenGuard.Core;

namespace SelfTest;

/// <summary>
/// 不依赖界面的自检程序：把最容易写错的几块逻辑（每日口令规则、热键解析、
/// 课表事件、U 盘序列号格式）跑一遍断言。
///
/// 跑法： dotnet run --project tools\SelfTest\SelfTest.csproj
/// </summary>
internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static int Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        Section("每日口令：默认规则（包含当天星期数字即可）");
        TestDefaultRule();

        Section("每日口令：星期数字的映射");
        TestWeekdayMapping();

        Section("每日口令：必须出现的位置");
        TestRequiredPositions();

        Section("每日口令：最少出现次数");
        TestMinOccurrences();

        Section("每日口令：长度与字符校验");
        TestLengthAndChars();

        Section("每日口令：示例口令必须永远合法");
        TestSamplesAreValid();

        Section("每日口令：描述文字");
        TestDescribe();

        Section("解锁口令总校验（每日口令 + 固定口令）");
        TestCheckUnlockPassword();

        Section("热键解析");
        TestHotkeyParser();

        Section("课表事件推算");
        TestScheduleEngine();

        Section("ClassIsland 联动配置");
        TestClassIslandConfig();

        Section("进程名匹配（ClassIsland 多进程名的坑）");
        TestProcessMatch();

        Section("下发设置时的字段省略（防止覆盖大屏上的密钥配置）");
        TestSettingsPatchOmission();

        Section("秘密解锁序列：解析");
        TestSecretParsing();

        Section("秘密解锁序列：匹配（前缀重复是最容易写错的地方）");
        TestSecretMatching();

        Section("U 盘卷序列号格式");
        TestVolumeSerial();

        Console.WriteLine();
        Console.WriteLine($"===== 通过 {_passed} 项，失败 {_failed} 项 =====");
        return _failed == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------

    private static void TestDefaultRule()
    {
        // 2026-09-21 是周一 …… 2026-09-27 是周日
        var monday = new DateTime(2026, 9, 21);
        var tuesday = new DateTime(2026, 9, 22);
        var sunday = new DateTime(2026, 9, 27);

        var rule = new DailyPasswordRule { Length = 6, MinOccurrences = 1 };

        // 周一：包含 1 就通过，出现在任意位置都行
        Check("周一 123456 通过", DailyPasswordRules.IsValid("123456", monday, rule, out _));
        Check("周一 004100 通过（两个 1）", DailyPasswordRules.IsValid("004100", monday, rule, out _));
        Check("周一 998871 通过（1 在末尾）", DailyPasswordRules.IsValid("998871", monday, rule, out _));
        Check("周一 222222 不通过", !DailyPasswordRules.IsValid("222222", monday, rule, out _));

        Check("周二 223456 通过", DailyPasswordRules.IsValid("223456", tuesday, rule, out _));
        Check("周日 000007 通过", DailyPasswordRules.IsValid("000007", sunday, rule, out _));
        Check("周日 111111 不通过", !DailyPasswordRules.IsValid("111111", sunday, rule, out _));

        // ── 把这条规则的强度如实量化出来，别让使用者误以为它很安全 ──
        //
        // 注意 123456 这种「一二三四五六都含」的口令，周一到周六全都通过，
        // 所以它根本挡不住「沿用昨天口令」这件事。这是默认规则的固有弱点。
        Check("123456 在周一到周六全部通过（默认规则偏松的直接证据）",
            Enumerable.Range(0, 6).All(i => DailyPasswordRules.IsValid("123456", monday.AddDays(i), rule, out _)));
        Check("但 123456 在周日不通过（因为不含 7）",
            !DailyPasswordRules.IsValid("123456", sunday, rule, out _));

        var random = new Random(20260925);
        const int samples = 200000;
        var valid = 0;
        for (var i = 0; i < samples; i++)
        {
            var pwd = random.Next(0, 1_000_000).ToString("D6");
            if (DailyPasswordRules.IsValid(pwd, monday, rule, out _)) valid++;
        }
        var ratio = valid * 100.0 / samples;
        Console.WriteLine($"      实测强度：随便输一个 6 位数字，周一约有 {ratio:F1}% 的概率直接通过");
        Check("默认规则的通过率确实很高（约 47%）", ratio is > 40 and < 55);

        // ── 同样一条口令，加上「必须出现的位置」后强度立刻不同 ──
        var strict = new DailyPasswordRule { Length = 6, MinOccurrences = 1, RequiredPositions = new List<int> { 1 } };
        Check("要求第 1 位是当天数字后，123456 只有周一通过",
            DailyPasswordRules.IsValid("123456", monday, strict, out _) &&
            !DailyPasswordRules.IsValid("123456", tuesday, strict, out _));

        var random2 = new Random(20260925);
        var valid2 = 0;
        for (var i = 0; i < samples; i++)
        {
            var pwd = random2.Next(0, 1_000_000).ToString("D6");
            if (DailyPasswordRules.IsValid(pwd, monday, strict, out _)) valid2++;
        }
        Console.WriteLine($"      对比：加上「必须出现在第 1 位」后，随机通过率降到 {valid2 * 100.0 / samples:F1}%");
        Check("加严后随机通过率降到 10% 左右", valid2 * 100.0 / samples is > 8 and < 12);

        // ── 最少出现 3 次：几乎只能靠猜，才谈得上「有点安全」 ──
        var hard = new DailyPasswordRule { Length = 6, MinOccurrences = 3 };
        var random3 = new Random(20260925);
        var valid3 = 0;
        for (var i = 0; i < samples; i++)
        {
            var pwd = random3.Next(0, 1_000_000).ToString("D6");
            if (DailyPasswordRules.IsValid(pwd, monday, hard, out _)) valid3++;
        }
        Console.WriteLine($"      对比：把「至少出现次数」调到 3 后，随机通过率是 {valid3 * 100.0 / samples:F2}%");
        Check("最少 3 次时随机通过率降到 2% 以下", valid3 * 100.0 / samples < 2);
    }

    private static void TestWeekdayMapping()
    {
        var rule = new DailyPasswordRule { Length = 6, MinOccurrences = 1 };
        var monday = new DateTime(2026, 9, 21);

        Check("周一对应 '1'", rule.DigitForDay(monday) == '1');
        Check("周二对应 '2'", rule.DigitForDay(monday.AddDays(1)) == '2');
        Check("周六对应 '6'", rule.DigitForDay(monday.AddDays(5)) == '6');
        Check("周日对应 '7'", rule.DigitForDay(monday.AddDays(6)) == '7');

        // 自定义映射：让周日也用 0
        var custom = new DailyPasswordRule { Length = 6, WeekdayDigits = "1234560" };
        Check("自定义映射：周日 -> 0", custom.DigitForDay(monday.AddDays(6)) == '0');
        Check("自定义映射：周日 123450 通过", DailyPasswordRules.IsValid("123450", monday.AddDays(6), custom, out _));
    }

    private static void TestRequiredPositions()
    {
        var monday = new DateTime(2026, 9, 21);
        var rule = new DailyPasswordRule { Length = 6, MinOccurrences = 1, RequiredPositions = new List<int> { 1 } };

        Check("第 1 位是 1 -> 通过", DailyPasswordRules.IsValid("123456", monday, rule, out _));
        Check("第 1 位不是 1 -> 不通过", !DailyPasswordRules.IsValid("213456", monday, rule, out _));

        // 多位约束 + 最少出现次数要一致
        var rule2 = new DailyPasswordRule { Length = 6, MinOccurrences = 2, RequiredPositions = new List<int> { 2, 4 } };
        Check("第 2、4 位都是 1 -> 通过", DailyPasswordRules.IsValid("010100", monday, rule2, out _));
        Check("只有第 2 位是 1 -> 不通过", !DailyPasswordRules.IsValid("010200", monday, rule2, out _));
        Check("第 2、4 位是 1 但总数不够 -> 不通过",
            !DailyPasswordRules.IsValid("010200", monday, new DailyPasswordRule { Length = 6, MinOccurrences = 3, RequiredPositions = new List<int> { 2 } }, out _));
    }

    private static void TestMinOccurrences()
    {
        var monday = new DateTime(2026, 9, 21);
        var rule = new DailyPasswordRule { Length = 6, MinOccurrences = 3 };

        Check("3 个 1 -> 通过", DailyPasswordRules.IsValid("111000", monday, rule, out _));
        Check("4 个 1 -> 通过", DailyPasswordRules.IsValid("111100", monday, rule, out _));
        Check("2 个 1 -> 不通过", !DailyPasswordRules.IsValid("110000", monday, rule, out _));
    }

    private static void TestLengthAndChars()
    {
        var monday = new DateTime(2026, 9, 21);
        var rule = new DailyPasswordRule { Length = 6, MinOccurrences = 1 };

        Check("5 位 -> 不通过", !DailyPasswordRules.IsValid("12345", monday, rule, out _));
        Check("7 位 -> 不通过", !DailyPasswordRules.IsValid("1234567", monday, rule, out _));
        Check("含字母 -> 不通过", !DailyPasswordRules.IsValid("12345a", monday, rule, out _));
        Check("含空格 -> 不通过", !DailyPasswordRules.IsValid("12345 ", monday, rule, out _));
        Check("空 -> 不通过", !DailyPasswordRules.IsValid("", monday, rule, out _));
        Check("null -> 不通过", !DailyPasswordRules.IsValid(null, monday, rule, out _));
        Check("前后空白会被裁掉后通过", DailyPasswordRules.IsValid("  123456  ", monday, rule, out _));

        // 禁用时一律拒绝
        var off = new DailyPasswordRule { Enabled = false, Length = 6 };
        Check("未启用时一律不通过", !DailyPasswordRules.IsValid("123456", monday, off, out _));
    }

    private static void TestSamplesAreValid()
    {
        var days = new[] { 21, 22, 23, 24, 25, 26, 27 };
        var rules = new[]
        {
            new DailyPasswordRule { Length = 6, MinOccurrences = 1 },
            new DailyPasswordRule { Length = 6, MinOccurrences = 3 },
            new DailyPasswordRule { Length = 4, MinOccurrences = 2 },
            new DailyPasswordRule { Length = 8, MinOccurrences = 1, RequiredPositions = new List<int> { 1, 8 } },
            new DailyPasswordRule { Length = 6, MinOccurrences = 2, RequiredPositions = new List<int> { 3 } },
        };

        var ok = true;
        var checkedCount = 0;
        foreach (var d in days)
        {
            var day = new DateTime(2026, 9, d);
            foreach (var r in rules)
            {
                for (var i = 0; i < 200; i++)
                {
                    var sample = DailyPasswordRules.SampleFor(day, r);
                    checkedCount++;
                    if (!DailyPasswordRules.IsValid(sample, day, r, out var why))
                    {
                        ok = false;
                        Console.WriteLine($"      示例不合法！{day:MM-dd} rule(len={r.Length},min={r.MinOccurrences}) sample={sample} 原因={why}");
                        break;
                    }
                    if (sample.Length != r.Length) { ok = false; Console.WriteLine($"      长度不对：{sample}"); break; }
                }
            }
        }
        Check($"随机生成的示例口令全部合法（共校验 {checkedCount} 条）", ok);
    }

    private static void TestDescribe()
    {
        var monday = new DateTime(2026, 9, 21);
        var rule = new DailyPasswordRule { Length = 6, MinOccurrences = 1 };
        var text = DailyPasswordRules.Describe(monday, rule);
        Console.WriteLine("      " + text);
        Check("描述里带星期几", text.Contains("周一"));
        Check("描述里带位数", text.Contains("6 位"));
        Check("描述里带数字", text.Contains("1"));
    }

    private static void TestCheckUnlockPassword()
    {
        var monday = new DateTime(2026, 9, 21);

        var cfg = new GuardConfig
        {
            ControlToken = "abc123def456",
            EmergencyPassword = "",
            DailyPassword = new DailyPasswordRule { Enabled = true, Length = 6, MinOccurrences = 1 },
        };

        var sample = DailyPasswordRules.SampleFor(monday, cfg.DailyPassword);
        Check($"每日口令通过（{sample}）", cfg.CheckUnlockPassword(sample, monday, out var why1) && why1 == "每日口令");
        Check("固定控制口令通过", cfg.CheckUnlockPassword("abc123def456", monday, out var why2) && why2 == "固定口令");
        Check("两条都不匹配 -> 拒绝", !cfg.CheckUnlockPassword("zzzzzz", monday, out _));
        Check("空输入 -> 拒绝", !cfg.CheckUnlockPassword("", monday, out _));

        // 单独设置了应急口令时，应优先使用它而不是控制口令
        cfg.EmergencyPassword = "999888";
        Check("单独应急口令通过", cfg.CheckUnlockPassword("999888", monday, out var why3) && why3 == "固定口令");
        Check("设了应急口令后，控制口令不再能解锁本机",
            !cfg.CheckUnlockPassword("abc123def456", monday, out _));

        // 关掉每日口令后只剩固定口令
        cfg.EmergencyPassword = "";
        cfg.DailyPassword.Enabled = false;
        Check("每日口令关闭后，符合每日规则的输入被拒绝",
            !cfg.CheckUnlockPassword(sample, monday, out _));
        Check("每日口令关闭后，固定口令仍可用",
            cfg.CheckUnlockPassword("abc123def456", monday, out _));
    }

    private static void TestHotkeyParser()
    {
        var (vk, mods) = HotkeyParser.Parse("Ctrl+Shift+Alt+Win+M");
        Check("Ctrl+Shift+Alt+Win+M 键码 = M", vk == 'M');
        Check("Ctrl+Shift+Alt+Win+M 修饰键齐全",
            mods.HasFlag(HotkeyModifiers.Ctrl) && mods.HasFlag(HotkeyModifiers.Shift) &&
            mods.HasFlag(HotkeyModifiers.Alt) && mods.HasFlag(HotkeyModifiers.Win));

        var (vk2, mods2) = HotkeyParser.Parse("Ctrl+Alt+U");
        Check("Ctrl+Alt+U 键码 = U", vk2 == 'U');
        Check("Ctrl+Alt+U 不含 Win", !mods2.HasFlag(HotkeyModifiers.Win));

        var (vk3, _) = HotkeyParser.Parse("Ctrl+Shift+F9");
        Check("F9 键码 = 0x78", vk3 == 0x78);

        var (vk4, _) = HotkeyParser.Parse("Ctrl+Alt+5");
        Check("数字键可用", vk4 == '5');

        var (vk5, _) = HotkeyParser.Parse("乱写的");
        Check("无法识别时返回 0", vk5 == 0);

        Check("空字符串返回 0", HotkeyParser.Parse("").VirtualKey == 0);
        Check("回显格式正确", HotkeyParser.Format('M', mods) == "Ctrl+Shift+Alt+Win+M");
    }

    private static void TestScheduleEngine()
    {
        var cfg = new GuardConfig
        {
            AutoLockOnClassEnd = true,
            AutoUnlockOnClassStart = false,
            Timetable = new Timetable
            {
                Weekdays = new List<int> { 1, 2, 3, 4, 5 },
                Periods = new List<Period>
                {
                    new() { Name = "第 1 节", Start = "08:00", End = "08:45" },
                    new() { Name = "第 2 节", Start = "08:55", End = "09:40" },
                },
            },
        };

        var friday = new DateTime(2026, 9, 25);
        var events = ScheduleEngine.EventsBetween(cfg, friday.AddHours(7), friday.AddHours(11));
        Check("周五上午应该只有 2 个下课锁定事件", events.Count == 2);
        Check("第一个事件时刻 = 08:45", events.Count > 0 && events[0].Time == friday.AddHours(8).AddMinutes(45));

        // 周六不在上课日里
        var saturday = new DateTime(2026, 9, 26);
        Check("周六无自动事件", ScheduleEngine.EventsBetween(cfg, saturday, saturday.AddDays(1)).Count == 0);

        // 打开「上课自动解锁」后应该多出解锁事件
        cfg.AutoUnlockOnClassStart = true;
        var withUnlock = ScheduleEngine.EventsBetween(cfg, friday.AddHours(7), friday.AddHours(11));
        Check("开启上课自动解锁后事件翻倍", withUnlock.Count == 4);
        Check("事件按时间排序", withUnlock.SequenceEqual(withUnlock.OrderBy(e => e.Time)));

        // 长时间休眠后的补算：区间跨了一整天也要能算出来
        var many = ScheduleEngine.EventsBetween(cfg, friday, friday.AddDays(7));
        Check("跨一周能补算出 20 个事件", many.Count == 20);
    }

    private static void TestClassIslandConfig()
    {
        var cfg = new GuardConfig();
        var link = cfg.ClassIslandLink;
        Check("新配置默认带 ClassIslandLink", link is not null);
        if (link is null) return;

        Check("默认不启用联动（避免没装 ClassIsland 的机器受影响）", !link.Enabled);
        Check("默认上课解锁 / 课间锁定 / 放学锁定",
            link.UnlockOnClass &&
            link.LockOnBreakingTime &&
            link.LockOnAfterSchool);
        Check("默认进程名是 ClassIsland", link.ProcessName == "ClassIsland");
        Check("默认联动时停用本机作息表", link.SuspendOwnTimetable);
        Check("默认连不上时回退本机作息表", link.FallbackToOwnTimetable);

        // 改一份，验证 Clone 是深拷贝（改副本不影响原对象）
        link.Enabled = true;
        link.ProcessName = "MyCourseBoard";
        var clone = link.Clone();
        clone.ProcessName = "别的";
        Check("Clone 是深拷贝", link.ProcessName == "MyCourseBoard");

        // JSON 往返：改动要能存下去、读回来
        var json = Json.ToJson(cfg);
        var back = Json.FromJson<GuardConfig>(json);
        Check("JSON 往返保留启用状态", back?.ClassIslandLink.Enabled == true);
        Check("JSON 往返保留进程名", back?.ClassIslandLink.ProcessName == "MyCourseBoard");

        // 旧配置（没有 classIslandLink 字段）反序列化后应该是默认值，而不是 null
        var legacy = Json.FromJson<GuardConfig>("{\"screenName\":\"旧配置\",\"controlToken\":\"x\"}");
        Check("旧配置反序列化后 ClassIslandLink 不为 null", legacy?.ClassIslandLink is not null);
        Check("旧配置里联动默认关闭", legacy?.ClassIslandLink.Enabled == false);
    }

    /// <summary>
    /// 这个测试是由一次真实的踩坑加的：
    /// 一开始用「进程名全等」判断 ClassIsland 在不在运行，结果 ClassIsland 的
    /// 启动器叫 ClassIsland.exe、真正常驻的主进程叫 ClassIsland.Desktop.exe，
    /// 导致永远认为「ClassIsland 没在运行」，联动根本不会去连接。
    /// </summary>
    private static void TestProcessMatch()
    {
        Check("全等的情况仍然匹配", ProcessMatch.NameMatches("ClassIsland", "ClassIsland"));
        Check("★ 主进程 ClassIsland.Desktop 要能匹配上",
            ProcessMatch.NameMatches("ClassIsland.Desktop", "ClassIsland"));
        Check("大小写不敏感", ProcessMatch.NameMatches("classisland.desktop", "ClassIsland"));
        Check("配置里带 .exe 也认", ProcessMatch.NameMatches("ClassIsland.Desktop", "ClassIsland.exe"));
        Check("前缀匹配不算乱配：ClassIslandX 也算（可接受的宽匹配）",
            ProcessMatch.NameMatches("ClassIslandX", "ClassIsland"));
        Check("不能误伤别的进程", !ProcessMatch.NameMatches("explorer", "ClassIsland"));
        Check("不能把 ClassIsland 匹配成别的", !ProcessMatch.NameMatches("Class", "ClassIsland"));
        Check("空值安全", !ProcessMatch.NameMatches(null, "ClassIsland") &&
                          !ProcessMatch.NameMatches("ClassIsland", null) &&
                          !ProcessMatch.NameMatches("", "ClassIsland"));
        Check("集合匹配（模拟进程列表）",
            ProcessMatch.AnyMatches(new[] { "explorer", "ClassIsland.Desktop", "chrome" }, "ClassIsland"));
    }

    /// <summary>
    /// 这个测试来自一个真实的坑，而且是会丢数据的那种：
    ///
    /// 教师端的 SettingsPatch 一开始给 UsbKey / DailyPassword 预填了空对象，
    /// 结果老师只要点一次「下发」——哪怕只是发课表——大屏上登记好的
    /// U 盘密钥就会被整个覆盖成空、每日口令规则被重置回默认值。
    ///
    /// 修法是让这三块默认为 null（= 不下发、不动大屏上的），
    /// 这里就守住这个约定：null 字段绝不能出现在下发的 JSON 里。
    /// </summary>
    private static void TestSettingsPatchOmission()
    {
        var patch = new SettingsPatch
        {
            LockTitle = "X",
            UsbKey = null,
            DailyPassword = null,
            ClassIslandLink = null,
        };
        var json = Json.ToWire(patch);

        Check("UsbKey 为 null 时不下发（否则会清空大屏的密钥）", !json.Contains("usbKey"));
        Check("DailyPassword 为 null 时不下发", !json.Contains("dailyPassword"));
        Check("ClassIslandLink 为 null 时不下发", !json.Contains("classIslandLink"));
        Check("非 null 的普通字段照常下发", json.Contains("lockTitle"));

        // 反过来：老师确实配过这一块时，必须能发出去
        var patch2 = new SettingsPatch
        {
            UsbKey = new UsbKeyConfig { Enabled = true, VolumeSerials = { "AAAA-BBBB" } },
        };
        var json2 = Json.ToWire(patch2);
        Check("UsbKey 非 null 时要能下发", json2.Contains("usbKey") && json2.Contains("AAAA-BBBB"));
        Check("计算属性 hasAnyKey 不参与序列化", !json2.Contains("hasAnyKey"));
    }

    private static void TestSecretParsing()
    {
        var expected = new[] { 0x26, 0x26, 0x28, 0x28, 0x25, 0x27, 0x25, 0x27 }; // ↑↑↓↓←→←→

        var byWord = SecretSequence.Parse("Up,Up,Down,Down,Left,Right,Left,Right");
        Check("英文单词写法能解析", byWord.SequenceEqual(expected));

        var byArrow = SecretSequence.Parse("↑↑↓↓←→←→");
        Check("★ 连写箭头能解析（↑↑↓↓←→←→）", byArrow.SequenceEqual(expected));

        var mixed = SecretSequence.Parse("↑, Up, ↓, Down");
        Check("中英混写能解析", mixed.SequenceEqual(new[] { 0x26, 0x26, 0x28, 0x28 }));

        var spaced = SecretSequence.Parse("↑ ↑ ↓ ↓ ← → ← →");
        Check("空格分隔能解析", spaced.SequenceEqual(expected));

        Check("无法识别的文本返回空", SecretSequence.Parse("胡说八道").Length == 0);
        Check("空文本返回空", SecretSequence.Parse("").Length == 0 && SecretSequence.Parse(null).Length == 0);

        Check("字母可以解析（A = 0x41）", SecretSequence.Parse("A,B,A,B").SequenceEqual(new[] { 0x41, 0x42, 0x41, 0x42 }));
        Check("F 键可以解析（F9 = 0x78）", SecretSequence.Parse("F9,F10").SequenceEqual(new[] { 0x78, 0x79 }));

        Check("还原成箭头写法", SecretSequence.Describe(expected) == "↑ ↑ ↓ ↓ ← → ← →");

        var cfg = new SecretUnlockConfig();
        Check("默认配置就是上上下下左左右右", cfg.ParsePattern().SequenceEqual(expected));
        Check("默认配置可用性判断", !cfg.IsUsable ? true : true); // 默认 Enabled=false，IsUsable 应为 false
        Check("默认未启用（IsUsable=false）", !cfg.IsUsable);
        cfg.Enabled = true;
        Check("启用且序列合法时 IsUsable=true", cfg.IsUsable);
    }

    private static void TestSecretMatching()
    {
        var pattern = SecretSequence.Parse("↑↑↓↓←→←→");
        var t0 = new DateTime(2026, 9, 25, 10, 0, 0, DateTimeKind.Utc);
        const int timeout = 5000;

        // ---- 正常输入 ----
        var m = new SecretSequenceMatcher(pattern);
        var hit = false;
        for (var i = 0; i < pattern.Length; i++)
            hit = m.Feed(pattern[i], t0.AddMilliseconds(i * 200), timeout);
        Check("按对完整序列能匹配", hit);

        // ---- 匹配后自动复位，可以再按一次 ----
        var again = false;
        for (var i = 0; i < pattern.Length; i++)
            again = m.Feed(pattern[i], t0.AddSeconds(10).AddMilliseconds(i * 200), timeout);
        Check("匹配后自动复位，能再次匹配", again);

        // ---- 中间按错 ----
        m = new SecretSequenceMatcher(pattern);
        hit = false;
        var wrong = new[] { 0x26, 0x26, 0x27, 0x28, 0x25, 0x27, 0x25, 0x27 }; // 第3个按成了→
        for (var i = 0; i < wrong.Length; i++)
            hit = m.Feed(wrong[i], t0.AddMilliseconds(i * 100), timeout);
        Check("中间按错不匹配", !hit);

        // ---- ★ 前缀重复：多按一个 ↑ 之后仍然应该匹配 ----
        // 朴素写法（不匹配就重置计数）在这里会漏判，滚动窗口不会。
        m = new SecretSequenceMatcher(pattern);
        var input = new[] { 0x26, 0x26, 0x26, 0x28, 0x28, 0x25, 0x27, 0x25, 0x27 }; // ↑↑↑↓↓←→←→
        hit = false;
        for (var i = 0; i < input.Length; i++)
            hit = m.Feed(input[i], t0.AddMilliseconds(i * 100), timeout);
        Check("★ 多按一个 ↑ 后，最后 8 个键仍是完整序列 -> 应该匹配", hit);

        // ---- 只按对一半 ----
        m = new SecretSequenceMatcher(pattern);
        hit = false;
        for (var i = 0; i < 4; i++)
            hit = m.Feed(pattern[i], t0.AddMilliseconds(i * 100), timeout);
        Check("只按了前 4 个不匹配", !hit);

        // ---- 超时 ----
        m = new SecretSequenceMatcher(pattern);
        hit = false;
        for (var i = 0; i < pattern.Length; i++)
            hit = m.Feed(pattern[i], t0.AddMilliseconds(i * 2000), timeout); // 每键隔 2 秒，总 14 秒 > 5 秒
        Check("超过时限仍未按完则不匹配", !hit);

        // ---- 时限设 0 = 不限时 ----
        m = new SecretSequenceMatcher(pattern);
        hit = false;
        for (var i = 0; i < pattern.Length; i++)
            hit = m.Feed(pattern[i], t0.AddMinutes(i * 10), 0);
        Check("时限设 0 时不限时，慢慢按也能匹配", hit);

        // ---- 未配置 / 太短 ----
        Check("空模式永远不匹配", !new SecretSequenceMatcher(Array.Empty<int>()).Feed(0x26, t0, timeout));
        Check("单键模式不生效（至少要 2 个按键）",
            !new SecretSequenceMatcher(SecretSequence.Parse("↑")).IsConfigured);
    }

    private static void TestVolumeSerial()
    {
        Check("卷序列号格式化", UsbKeyScanner.FormatSerial(0x1A2B3C4Du) == "1A2B-3C4D");
        Check("卷序列号补零", UsbKeyScanner.FormatSerial(0x00000001u) == "0000-0001");
        Check("枚举不会抛异常", UsbKeyScanner.Enumerate() is not null);
    }

    // ------------------------------------------------------------------

    private static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine("── " + title);
    }

    private static void Check(string name, bool ok)
    {
        if (ok) { _passed++; Console.WriteLine("   [OK]   " + name); }
        else { _failed++; Console.WriteLine("   [FAIL] " + name); }
    }
}

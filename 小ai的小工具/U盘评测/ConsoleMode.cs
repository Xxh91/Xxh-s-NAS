using System.Text;

namespace UsbBench;

/// <summary>控制台自检模式：不开窗口，直接对指定盘跑一遍完整评测并打印报告。</summary>
internal static class ConsoleMode
{
    private static int _lastPct = -1;

    public static int Run(string[] args)
    {
        char letter = args.Length > 0 && args[0].Length > 0 ? char.ToUpperInvariant(args[0][0]) : 'E';
        bool quick = args.Contains("--quick") || args.Length == 0 ? true : !args.Contains("--full");

        var targets = DriveScanner.Scan();
        var t = targets.FirstOrDefault(x => x.Letter == letter);
        if (t == null)
        {
            Console.WriteLine("找不到盘符 " + letter + "，可用: " + string.Join(",", targets.Select(x => x.Letter)));
            return 2;
        }
        DriveScanner.ResolveBus(t, out _, out _, out _);

        var plan = Runner.MakePlan(t.FreeBytes, quick);
        var runner = new Runner(
            (pct, msg) => { if (pct != _lastPct) { _lastPct = pct; Console.Write($"\r[{pct,3}%] {msg,-46}"); } },
            m => { Console.Write("\r" + new string(' ', 66) + "\r"); Console.WriteLine(m); });

        Console.WriteLine($"=== 自检模式  目标 {letter}:  {(quick ? "快速" : "完整")} ===");
        var rep = runner.Run(t, plan, quick);
        Console.WriteLine();
        Console.WriteLine(Report.ToText(rep));
        return rep.Verdict != null ? 0 : 1;
    }
}

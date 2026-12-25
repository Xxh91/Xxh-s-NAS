using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using NahTrainer.Core;

namespace WceProbe
{
    internal static class Probe
    {
        private static int Main()
        {
            Console.OutputEncoding = Encoding.UTF8;
            Process game = null;
            foreach (var p in Process.GetProcessesByName("Worst Class Ever"))
            {
                try { if (!p.HasExited && p.MainModule != null && p.MainModule.FileName != null) { game = p; break; } } catch { }
            }
            if (game == null) { Console.WriteLine("没找到游戏进程"); return 2; }

            string exe = game.MainModule.FileName;
            string mono = Path.Combine(Path.GetDirectoryName(exe), @"MonoBleedingEdge\EmbedRuntime\mono-2.0-bdwgc.dll");
            Console.WriteLine("目标: " + exe + " (PID " + game.Id + ")");
            Console.WriteLine("Mono: " + mono);

            RemoteProcess rp = null;
            WceTrainer.GameModel model = null;
            try
            {
                rp = RemoteProcess.Attach(game);
                Console.WriteLine("已打开进程，开始解析 Mono…");
                model = new WceTrainer.GameModel(rp, mono);
                Console.WriteLine();
                Console.WriteLine(model.Diagnostics());

                var snap = model.Snapshot();
                Console.WriteLine("状态：角色={0} 课堂={1} 剩余={2:F0}s 捣乱={3:F1}/{4:F0} 能量={5:F0} 已擒={6} 学生数={7} 房主={8}",
                    snap.Role, snap.StateText, snap.TimeLeft, snap.Trick, snap.Target, snap.Energy,
                    snap.Caught, snap.Students, model.IsHost);

                Console.WriteLine();
                Console.WriteLine("远程调用自检：" + model.SafeInvokeTest());

                if (Environment.GetCommandLineArgs().Length > 1 &&
                    Environment.GetCommandLineArgs()[1] == "--writetest")
                {
                    Console.WriteLine();
                    Console.WriteLine("写入-读回自检：");
                    Console.WriteLine(model.SelfTestWrites());
                }

                Console.WriteLine("自检后进程存活：" + rp.IsAlive);
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("失败：" + ex.GetType().Name + " " + ex.Message);
                Console.WriteLine(ex.StackTrace);
                return 1;
            }
            finally
            {
                try { model?.Dispose(); } catch { }
                try { rp?.Dispose(); } catch { }
            }
        }
    }
}

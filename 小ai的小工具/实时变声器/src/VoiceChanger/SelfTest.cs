using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VoiceChanger.Audio;
using VoiceChanger.Dsp;

namespace VoiceChanger
{
    /// <summary>
    /// 无界面自检：用合成信号实测 DSP 是否真的在工作（变调量、共振峰搬移、
    /// 效果链稳定性），并对主窗口做离屏渲染后统计像素分布，验证深色主题确实生效。
    /// 运行： VoiceChanger.exe --selftest
    /// </summary>
    internal static class SelfTest
    {
        private const int Sr = 48000;
        private static int _pass, _fail;

        public static int Run(string logPath, Window probeWindow)
        {
            var sb = new StringBuilder();
            sb.AppendLine("==================================================");
            sb.AppendLine(" 实时变声器 · 自检报告");
            sb.AppendLine(" " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("==================================================");
            sb.AppendLine();

            DeviceReport(sb);
            PitchDiagnostic(sb);
            PitchTest(sb, 512);
            PitchTest(sb, 1024);
            PitchTest(sb, 2048);
            FormantTest(sb);
            ChainStressTest(sb);
            IoTest(sb);
            UiRenderTest(sb, probeWindow);

            sb.AppendLine();
            sb.AppendLine("==================================================");
            sb.AppendLine($" 结果：通过 {_pass} 项，失败 {_fail} 项");
            sb.AppendLine("==================================================");

            File.WriteAllText(logPath, sb.ToString(), new UTF8Encoding(false));
            return _fail == 0 ? 0 : 1;
        }

        private static void Check(StringBuilder sb, string name, bool ok, string detail)
        {
            if (ok) _pass++; else _fail++;
            sb.AppendLine($"  [{(ok ? "通过" : "失败")}] {name}");
            sb.AppendLine($"         {detail}");
        }

        // ---------------------------------------------------------------
        // 1. 设备枚举
        // ---------------------------------------------------------------
        private static void DeviceReport(StringBuilder sb)
        {
            sb.AppendLine("【1】音频设备枚举");
            try
            {
                var inputs = DeviceManager.Inputs();
                var outputs = DeviceManager.Outputs();

                sb.AppendLine($"  录音设备 {inputs.Count} 个：");
                foreach (var d in inputs)
                    sb.AppendLine($"     {(d.IsVirtualCable ? "[虚拟]" : "      ")} {d.Name}   ({d.Info})");

                sb.AppendLine($"  播放设备 {outputs.Count} 个：");
                foreach (var d in outputs)
                    sb.AppendLine($"     {(d.IsVirtualCable ? "[虚拟]" : "      ")} {d.Name}   ({d.Info})");

                var cableIn = DeviceManager.FindCableInput(outputs);
                var cableOut = DeviceManager.FindCableOutput(inputs);
                var mic = DeviceManager.FindDefaultMicrophone(inputs);

                sb.AppendLine($"  推荐麦克风      : {mic?.Name ?? "（无）"}");
                sb.AppendLine($"  虚拟声卡(写)    : {cableIn?.Name ?? "（未安装）"}");
                sb.AppendLine($"  虚拟声卡(读)    : {cableOut?.Name ?? "（未安装）"}");
                sb.AppendLine();

                Check(sb, "设备枚举可用", inputs.Count > 0 && outputs.Count > 0,
                    $"录音 {inputs.Count} / 播放 {outputs.Count}");

                Check(sb, "检测到虚拟声卡", cableIn != null && cableOut != null,
                    cableIn != null && cableOut != null
                        ? "CABLE Input / CABLE Output 都在，微信和腾讯会议可以选到 CABLE Output"
                        : "未安装 VB-CABLE —— 需要先装虚拟声卡，微信/腾讯会议才能读到变声后的声音");
            }
            catch (Exception ex)
            {
                Check(sb, "设备枚举可用", false, "异常: " + ex.Message);
            }
            sb.AppendLine();
        }

        // ---------------------------------------------------------------
        // 2. 变调精度（用纯音测基频）
        // ---------------------------------------------------------------
        private static void PitchTest(StringBuilder sb, int fftSize)
        {
            const double inFreq = 220.0;
            double[] semis = { 7.0, -5.0, 12.0, -12.0 };

            sb.AppendLine($"【2】变调精度测试   FFT={fftSize}  ({fftSize * 1000.0 / Sr:0.#} ms 窗)");

            foreach (double semi in semis)
            {
                double expected = inFreq * Math.Pow(2.0, semi / 12.0);
                double actual = RunPitch(fftSize, inFreq, semi);
                double cents = 1200.0 * Math.Log(actual / expected, 2.0);

                bool ok = Math.Abs(cents) < 25.0;
                sb.AppendLine($"     输入 {inFreq:0} Hz，变调 {semi,5:+0.0;-0.0;0} 半音" +
                              $" -> 期望 {expected,7:0.0} Hz，实测 {actual,7:0.0} Hz" +
                              $"  偏差 {cents,6:+0.0;-0.0;0.0} 音分  {(ok ? "OK" : "偏差过大")}");
                if (!ok) _fail++; else _pass++;
            }
            sb.AppendLine();
        }

        /// <summary>按 20ms 块跑一遍相位声码器，返回输出信号。</summary>
        private static float[] RunTransformer(SpectralVoiceTransformer t, float[] src)
        {
            var dst = new float[src.Length];
            const int block = 960;
            var scratch = new float[block];
            for (int off = 0; off + block <= src.Length; off += block)
            {
                Array.Copy(src, off, scratch, 0, block);
                t.Process(scratch, block);
                Array.Copy(scratch, 0, dst, off, block);
            }
            return dst;
        }

        private static double RunPitch(int fftSize, double freq, double semitones)
        {
            var t = new SpectralVoiceTransformer(fftSize)
            {
                Enabled = true,
                PitchRatio = (float)Math.Pow(2.0, semitones / 12.0),
                FormantRatio = 1f,
                PhaseLocking = true
            };

            var src = Tone(freq, 3.0);
            var dst = RunTransformer(t, src);

            int start = dst.Length - Sr;
            if (Rms(dst, start, Sr) < 1e-5) return 0.0;
            return DominantFrequency(dst, start, Sr);
        }

        /// <summary>把输入/输出的前 8 个谱峰打出来，用于定位变调异常。</summary>
        private static void PitchDiagnostic(StringBuilder sb)
        {
            const double f0 = 220.0;
            const double semi = 7.0;
            double pr = Math.Pow(2.0, semi / 12.0);

            sb.AppendLine("【1.5】变调频谱诊断   输入 220Hz 纯音，目标 +7 半音 (x1.4983)");

            var src = Tone(f0, 3.0);
            int start = src.Length - Sr;

            sb.AppendLine("     输入谱峰: " + PeakList(src, start, Sr));

            foreach (bool lockPhase in new[] { true, false })
            {
                var t = new SpectralVoiceTransformer(1024)
                {
                    Enabled = true,
                    PitchRatio = (float)pr,
                    FormantRatio = 1f,
                    PhaseLocking = lockPhase
                };
                var dst = RunTransformer(t, src);
                sb.AppendLine($"     输出谱峰 (相位锁定={lockPhase,-5}): " + PeakList(dst, start, Sr) +
                              $"   RMS={Rms(dst, start, Sr):0.0000}");
            }
            sb.AppendLine();
        }

        private static string PeakList(float[] x, int off, int count)
        {
            int n = 32768;
            var re = new float[n];
            var im = new float[n];
            for (int i = 0; i < n && i < count; i++)
            {
                double w = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / n));
                re[i] = (float)(x[off + i] * w);
            }
            new Fft(n).Forward(re, im);

            int half = n / 2;
            double maxM = 0;
            for (int k = 1; k < half; k++)
            {
                double m = Math.Sqrt((double)re[k] * re[k] + (double)im[k] * im[k]);
                if (m > maxM) maxM = m;
            }
            if (maxM <= 0) return "(静音)";

            var peaks = new List<(double f, double db)>();
            for (int k = 3; k < half - 3; k++)
            {
                double m = Math.Sqrt((double)re[k] * re[k] + (double)im[k] * im[k]);
                double ml = Math.Sqrt((double)re[k - 1] * re[k - 1] + (double)im[k - 1] * im[k - 1]);
                double mr = Math.Sqrt((double)re[k + 1] * re[k + 1] + (double)im[k + 1] * im[k + 1]);
                if (m > ml && m >= mr && m > maxM * 0.02)
                    peaks.Add((k * (double)Sr / n, 20 * Math.Log10(m / maxM)));
            }
            peaks.Sort((a, b) => b.db.CompareTo(a.db));

            var parts = new List<string>();
            for (int i = 0; i < Math.Min(8, peaks.Count); i++)
                parts.Add($"{peaks[i].f:0.0}Hz({peaks[i].db:0.0}dB)");

            return parts.Count == 0 ? "(无显著峰)" : string.Join("  ", parts);
        }


        // ---------------------------------------------------------------
        // 3. 共振峰搬移（基频不动，谱包络峰移动）
        // ---------------------------------------------------------------
        private static void FormantTest(StringBuilder sb)
        {
            const double f0 = 50.0;
            const double formant = 1500.0;
            const double shift = 1.4;

            sb.AppendLine("【3】共振峰搬移测试   (50Hz 谐波簇，高斯共振峰 1500Hz/σ400，看谱质心是否线性)");

            var src = HarmonicWithFormant(f0, formant, 400.0, 3.0);
            double c0 = Centroid(src, src.Length - Sr, Sr, 200, 8000);

            sb.AppendLine($"     源谱质心 = {c0:0} Hz");
            foreach (double sh in new[] { 0.6, 0.8, 1.0, 1.25, 1.4, 1.6 })
            {
                var ts = new SpectralVoiceTransformer(1024)
                {
                    Enabled = true,
                    PitchRatio = 1f,
                    FormantRatio = (float)sh,
                    PhaseLocking = true
                };
                var ds = RunTransformer(ts, src);
                double c = Centroid(ds, ds.Length - Sr, Sr, 200, 8000);
                sb.AppendLine($"        位移 x{sh:0.00}  ->  谱质心 {c,5:0} Hz   实测倍数 {c / c0:0.000}x   (期望 {sh:0.000}x)");
            }
            sb.AppendLine();

            var t = new SpectralVoiceTransformer(1024)
            {
                Enabled = true,
                PitchRatio = 1f,
                FormantRatio = (float)shift,
                PhaseLocking = true
            };
            var dst = RunTransformer(t, src);

            double afterC = Centroid(dst, dst.Length - Sr, Sr, 200, 8000);
            double ratio = afterC / c0;

            // 基频检查单独用一条 1/h 衰减的自然谐波（基频最强），
            // 前面那个高斯共振峰源在 50Hz 处几乎没有能量，测基频没有意义。
            var srcP = HarmonicSeries(120.0, 3.0);
            var tP = new SpectralVoiceTransformer(1024)
            {
                Enabled = true,
                PitchRatio = 1f,
                FormantRatio = (float)shift,
                PhaseLocking = true
            };
            var dstP = RunTransformer(tP, srcP);
            double beforeF0 = DominantFrequency(srcP, srcP.Length - Sr, Sr, 80, 200);
            double afterF0 = DominantFrequency(dstP, dstP.Length - Sr, Sr, 80, 200);

            Check(sb, "共振峰位移线性（谱质心倍数）",
                Math.Abs(ratio - shift) < 0.12,
                $"源质心 {c0:0} Hz，x{shift:0.00} 后 {afterC:0} Hz，实测倍数 {ratio:0.000}x（允许 ±0.12）");

            Check(sb, "共振峰搬移不改变基频",
                Math.Abs(afterF0 - beforeF0) < 4,
                $"原始基频 {beforeF0:0.0} Hz，搬移后 {afterF0:0.0} Hz");
            sb.AppendLine();
        }

        /// <summary>自然谐波序列（1/h 衰减，基频最强），用于测基频。</summary>
        private static float[] HarmonicSeries(double f0, double seconds)
        {
            int n = (int)(seconds * Sr);
            var x = new float[n];
            int maxH = (int)(Sr / 2.0 / f0);
            for (int h = 1; h <= maxH; h++)
            {
                double f = h * f0;
                if (f > 6000) break;
                double amp = 1.0 / h;
                double w = 2 * Math.PI * f / Sr;
                for (int i = 0; i < n; i++) x[i] += (float)(amp * Math.Sin(w * i));
            }
            float peak = 0f;
            for (int i = 0; i < n; i++) peak = Math.Max(peak, Math.Abs(x[i]));
            if (peak > 0) for (int i = 0; i < n; i++) x[i] = x[i] / peak * 0.6f;
            return x;
        }

        /// <summary>幅度加权谱质心，比"找峰"稳健得多。</summary>
        private static double Centroid(float[] x, int off, int count, double loHz, double hiHz)
        {
            int n = 32768;
            var re = new float[n];
            var im = new float[n];
            for (int i = 0; i < n && i < count; i++)
            {
                double w = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / n));
                re[i] = (float)(x[off + i] * w);
            }
            new Fft(n).Forward(re, im);

            int lo = Math.Max(1, (int)(loHz * n / Sr));
            int hi = Math.Min(n / 2 - 1, (int)(hiHz * n / Sr));
            double num = 0, den = 0;
            for (int k = lo; k <= hi; k++)
            {
                double p = (double)re[k] * re[k] + (double)im[k] * im[k];
                num += p * (k * (double)Sr / n);
                den += p;
            }
            return den <= 0 ? 0 : num / den;
        }

        // ---------------------------------------------------------------
        // 4. 完整效果链压力测试
        // ---------------------------------------------------------------
        private static void ChainStressTest(StringBuilder sb)
        {
            sb.AppendLine("【4】完整效果链压力测试（逐个内置预设跑 2 秒）");

            var presets = PresetStore.BuiltIn();
            int bad = 0;
            var failures = new List<string>();

            foreach (var p in presets)
            {
                var chain = new EffectChain(1024) { Settings = p.Settings.Clone() };
                var buf = Tone(180, 2.0);
                const int block = 960;
                var scratch = new float[block];
                float peak = 0f;          // 全程峰值（含启动瞬态）
                float steadyPeak = 0f;    // 只统计后半段
                float lastRms = 0f;
                bool finite = true;
                int peakBlock = -1;

                int totalBlocks = buf.Length / block;
                int bi = 0;
                for (int off = 0; off + block <= buf.Length; off += block, bi++)
                {
                    Array.Copy(buf, off, scratch, 0, block);
                    chain.Process(scratch, block);

                    for (int i = 0; i < block; i++)
                    {
                        if (float.IsNaN(scratch[i]) || float.IsInfinity(scratch[i])) { finite = false; break; }
                        float a = Math.Abs(scratch[i]);
                        if (a > peak) { peak = a; peakBlock = bi; }
                        if (bi >= totalBlocks / 2 && a > steadyPeak) steadyPeak = a;
                    }
                    if (!finite) break;

                    lastRms = (float)Rms(scratch, 0, block);   // 只保留最后一块
                }

                float rms = lastRms;

                bool ok = finite && peak < 1.001f && steadyPeak < 1.001f && rms > 1e-4f;
                if (!ok) { bad++; failures.Add(p.Name); }

                sb.AppendLine($"     {(ok ? "OK  " : "异常")} {p.Name,-10} 启动峰 {peak:0.000}(第{peakBlock}块/共{totalBlocks})  稳态峰 {steadyPeak:0.000}  末块 RMS {rms:0.0000}");
            }

            Check(sb, "所有预设输出有限且不削顶", bad == 0,
                bad == 0 ? $"{presets.Count} 个预设全部正常，输出峰值均 < 1.0"
                         : "以下预设异常: " + string.Join(", ", failures));
            sb.AppendLine();
        }

        // ---------------------------------------------------------------
        // 5. 真实 WASAPI 全双工链路测试
        // ---------------------------------------------------------------
        private static void IoTest(StringBuilder sb)
        {
            sb.AppendLine("【5】真实音频链路测试（麦克风 → 效果链 → 播放设备，约 2.5 秒）");

            AudioEngine engine = null;
            try
            {
                var inputs = DeviceManager.Inputs();
                var outputs = DeviceManager.Outputs();
                var mic = DeviceManager.FindDefaultMicrophone(inputs);
                // 没有虚拟声卡时退回默认扬声器，用很低的输出音量避免啸叫
                var outDev = DeviceManager.FindCableInput(outputs) ?? DeviceManager.FindDefaultSpeaker(outputs);

                if (mic == null || outDev == null)
                {
                    Check(sb, "全双工链路可用", false, "找不到可用的输入或输出设备");
                    sb.AppendLine();
                    return;
                }

                sb.AppendLine($"     采集: {mic.Name}");
                sb.AppendLine($"     输出: {outDev.Name}{(outDev.IsVirtualCable ? "" : "  (非虚拟声卡，音量已压低)")}");

                var settings = new VoiceSettings
                {
                    PitchSemitones = 5f,
                    FormantPercent = 18f,
                    DryWet = 1f,
                    Compressor = 0.4f,
                    GateThresholdDb = -60f,
                    OutputGainDb = outDev.IsVirtualCable ? 0f : -14f
                };

                engine = new AudioEngine(1024);
                engine.UpdateSettings(settings);
                engine.Start(mic, outDev, null);

                // 跑 2.5 秒，期间采样电平
                float maxIn = 0f, maxOut = 0f;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 2500)
                {
                    if (engine.InputLevel > maxIn) maxIn = engine.InputLevel;
                    if (engine.OutputLevel > maxOut) maxOut = engine.OutputLevel;
                    System.Threading.Thread.Sleep(50);
                }

                long blocks = engine.BlocksProcessed;
                long bytes = engine.OutputBytesWritten;
                long underruns = engine.SpectralUnderruns;
                long drift = engine.DriftResets;
                double peakBuf = engine.PeakBufferedMs;
                int latency = engine.LatencyMs;

                engine.Stop();
                engine.Dispose();
                engine = null;

                sb.AppendLine($"     采集回调 {blocks} 次   写入输出 {bytes} 字节   算法延迟 {latency} ms");
                sb.AppendLine($"     输入峰值 {maxIn:0.000}   输出峰值 {maxOut:0.000}");
                sb.AppendLine($"     相位声码器下溢 {underruns} 次   时钟漂移重置 {drift} 次   输出缓冲峰值 {peakBuf:0} ms");

                // 预期在 2.5 秒内以 20ms 一块，约 125 次
                Check(sb, "麦克风采集回调正常",
                    blocks >= 90,
                    $"2.5 秒收到 {blocks} 次回调（20ms 一块，预期约 125 次）");

                Check(sb, "数据已送达输出设备",
                    bytes > 48000 * 2 * 2,
                    $"写入 {bytes} 字节（48kHz/双声道/16bit 下 2.5 秒约 480000 字节）");

                Check(sb, "相位声码器无下溢",
                    underruns == 0,
                    $"下溢 {underruns} 次（0 表示缓冲深度足够，不会爆音）");

                Check(sb, "采集与播放时钟未漂移",
                    drift == 0 && peakBuf < 140,
                    $"漂移重置 {drift} 次，输出缓冲峰值 {peakBuf:0} ms");
            }
            catch (Exception ex)
            {
                try { engine?.Dispose(); } catch { }
                Check(sb, "全双工链路可用", false, "异常: " + ex.Message);
            }
            sb.AppendLine();
        }

        // ---------------------------------------------------------------
        // 6. 界面离屏渲染 + 像素分析
        // ---------------------------------------------------------------
        private static void UiRenderTest(StringBuilder sb, Window win)
        {
            sb.AppendLine("【5】界面渲染测试（离屏渲染主窗口并统计像素）");
            try
            {
                if (win == null) { Check(sb, "主窗口可渲染", false, "窗口未创建"); return; }

                int w = 1080, h = 760;
                win.Width = w;
                win.Height = h;
                win.Measure(new Size(w, h));
                win.Arrange(new Rect(0, 0, w, h));
                win.UpdateLayout();

                var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(win);

                int stride = w * 4;
                var px = new byte[stride * h];
                rtb.CopyPixels(px, stride, 0);

                int total = 0, darkCount = 0, lightCount = 0, accent = 0;
                long sumR = 0, sumG = 0, sumB = 0;

                for (int y = 0; y < h; y += 2)
                {
                    for (int x = 0; x < w; x += 2)
                    {
                        int i = y * stride + x * 4;
                        byte b = px[i], g = px[i + 1], r = px[i + 2], a = px[i + 3];
                        total++;
                        sumR += r; sumG += g; sumB += b;

                        if (a > 200)
                        {
                            if (r < 80 && g < 80 && b < 95) darkCount++;
                            if (r > 200 && g > 200 && b > 200) lightCount++;
                            // 主题蓝 #4C8DFF
                            if (Math.Abs(r - 0x4C) < 40 && Math.Abs(g - 0x8D) < 40 && b > 200) accent++;
                        }
                    }
                }

                double avgR = (double)sumR / total, avgG = (double)sumG / total, avgB = (double)sumB / total;
                double darkPct = 100.0 * darkCount / total;
                double lightPct = 100.0 * lightCount / total;
                double accentPct = 100.0 * accent / total;

                sb.AppendLine($"     采样像素 {total}，平均色 RGB({avgR:0},{avgG:0},{avgB:0})");
                sb.AppendLine($"     深色像素 {darkPct:0.0}%   近白像素 {lightPct:0.00}%   主题蓝像素 {accentPct:0.00}%");

                // 保存一份供人工查看
                try
                {
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(rtb));
                    string png = Path.Combine(Path.GetDirectoryName(Path.GetFullPath("x")), "ui-render.png");
                    png = Path.Combine(AppContext.BaseDirectory, "ui-render.png");
                    using (var fs = File.Create(png)) enc.Save(fs);
                    sb.AppendLine($"     界面截图已保存: {png}");
                }
                catch { }

                Check(sb, "深色主题生效", darkPct > 45.0,
                    $"深色像素占比 {darkPct:0.0}%（深色主题预期 > 45%）");

                Check(sb, "没有整片浅色底（未回退到默认浅色主题）",
                    lightPct < 8.0,
                    $"近白像素占比 {lightPct:0.00}%（若接近 100% 说明渲染成了白底）");

                Check(sb, "强调色 / 控件已绘制",
                    accentPct > 0.02 && avgB > avgR,
                    $"主题蓝像素 {accentPct:0.00}%，平均色偏冷 (B {avgB:0} > R {avgR:0})");
            }
            catch (Exception ex)
            {
                Check(sb, "主窗口可渲染", false, "异常: " + ex.Message);
            }
            sb.AppendLine();
        }

        // ---------------------------------------------------------------
        // 信号工具
        // ---------------------------------------------------------------

        private static float[] Tone(double freq, double seconds)
        {
            int n = (int)(seconds * Sr);
            var x = new float[n];
            double w = 2 * Math.PI * freq / Sr;
            for (int i = 0; i < n; i++) x[i] = 0.5f * (float)Math.Sin(w * i);
            return x;
        }

        /// <summary>基频 f0 的等幅谐波簇，幅度按以 formantHz 为中心的高斯包络塑形。</summary>
        private static float[] HarmonicWithFormant(double f0, double formantHz, double bw, double seconds)
        {
            int n = (int)(seconds * Sr);
            var x = new float[n];
            int maxH = (int)(Sr / 2.0 / f0);
            for (int h = 1; h <= maxH; h++)
            {
                double f = h * f0;
                double amp = Math.Exp(-0.5 * Math.Pow((f - formantHz) / bw, 2.0)) + 0.05;
                if (amp < 1e-3) continue;
                double w = 2 * Math.PI * f / Sr;
                for (int i = 0; i < n; i++) x[i] += (float)(amp * Math.Sin(w * i));
            }
            float peak = 0f;
            for (int i = 0; i < n; i++) peak = Math.Max(peak, Math.Abs(x[i]));
            if (peak > 0) for (int i = 0; i < n; i++) x[i] = x[i] / peak * 0.6f;
            return x;
        }

        private static double Rms(float[] x, int off, int count)
        {
            double s = 0;
            for (int i = 0; i < count; i++) s += (double)x[off + i] * x[off + i];
            return Math.Sqrt(s / count);
        }

        private static double DominantFrequency(float[] x, int off, int count)
            => DominantFrequency(x, off, count, 60, 4000);

        private static double DominantFrequency(float[] x, int off, int count, double loHz, double hiHz)
        {
            int n = 1;
            while (n < count) n <<= 1;
            if (n > 32768) n = 32768;

            var re = new float[n];
            var im = new float[n];
            for (int i = 0; i < n && i < count; i++)
            {
                double w = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / n));
                re[i] = (float)(x[off + i] * w);
            }

            new Fft(n).Forward(re, im);

            int lo = Math.Max(1, (int)(loHz * n / Sr));
            int hi = Math.Min(n / 2 - 2, (int)(hiHz * n / Sr));

            int best = lo;
            double bestM = -1;
            for (int k = lo; k <= hi; k++)
            {
                double m = (double)re[k] * re[k] + (double)im[k] * im[k];
                if (m > bestM) { bestM = m; best = k; }
            }

            double a = Mag(re, im, best - 1), b = Mag(re, im, best), c = Mag(re, im, best + 1);
            double denom = a - 2 * b + c;
            double delta = Math.Abs(denom) < 1e-12 ? 0 : 0.5 * (a - c) / denom;

            return (best + delta) * Sr / (double)n;
        }

        private static double Mag(float[] re, float[] im, int k)
        {
            if (k < 0) k = 0;
            if (k >= re.Length) k = re.Length - 1;
            return Math.Sqrt((double)re[k] * re[k] + (double)im[k] * im[k]);
        }

        /// <summary>在给定频段内找"谱包络峰"：对数谱做移动平均后取最大值。</summary>
        private static double EnvelopePeak(float[] x, int off, int count, double loHz, double hiHz,
                                           double smoothHz = 260)
        {
            int n = 1;
            while (n < count) n <<= 1;
            if (n > 32768) n = 32768;

            var re = new float[n];
            var im = new float[n];
            for (int i = 0; i < n && i < count; i++)
            {
                double w = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / n));
                re[i] = (float)(x[off + i] * w);
            }
            new Fft(n).Forward(re, im);

            int half = n / 2;
            var db = new double[half];
            for (int k = 1; k < half; k++)
                db[k] = 20.0 * Math.Log10(Math.Sqrt((double)re[k] * re[k] + (double)im[k] * im[k]) + 1e-12);

            int win = Math.Max(3, (int)(smoothHz * n / Sr));
            int lo = Math.Max(win, (int)(loHz * n / Sr));
            int hi = Math.Min(half - win - 1, (int)(hiHz * n / Sr));

            int best = lo;
            double bestV = double.MinValue;
            for (int k = lo; k <= hi; k++)
            {
                double s = 0;
                for (int j = -win; j <= win; j++) s += db[k + j];
                s /= (2 * win + 1);
                if (s > bestV) { bestV = s; best = k; }
            }
            return best * (double)Sr / n;
        }
    }
}

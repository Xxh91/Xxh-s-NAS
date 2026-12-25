using System;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using VoiceChanger.Dsp;

namespace VoiceChanger.Audio
{
    /// <summary>
    /// 全双工音频引擎：
    ///   麦克风(WASAPI 共享模式) -> 48kHz 单声道 float -> 效果链
    ///     -> 虚拟声卡 CABLE Input（微信/腾讯会议从这里读到"麦克风"）
    ///     -> 可选监听耳机
    /// </summary>
    public sealed class AudioEngine : IDisposable
    {
        private const int CaptureBufferMs = 20;
        private const int RenderLatencyMs = 25;

        private readonly object _lock = new object();

        private WasapiCapture _capture;
        private WasapiOut _render;
        private WasapiOut _monitor;
        private BufferedWaveProvider _outBuffer;
        private BufferedWaveProvider _monBuffer;

        private InputBridge _inBridge;
        private OutputBridge _outBridge;
        private OutputBridge _monBridge;

        private float[] _mono;
        private byte[] _outScratch;
        private byte[] _monScratch;

        private EffectChain _chain;

        private long _blocks;
        private long _driftResets;

        public event Action<string> Message;

        public int SampleRate => PcmUtil.CanonicalRate;
        public int FftSize { get; private set; } = 1024;
        public bool IsRunning => _capture != null;

        public string InputName { get; private set; } = "";
        public string OutputName { get; private set; } = "";
        public string MonitorName { get; private set; } = "";

        /// <summary>输入峰值 0~1（原子读写，UI 线程直接读）。</summary>
        public volatile float InputLevel;
        public volatile float OutputLevel;

        public long DriftResets => _driftResets;
        public long SpectralUnderruns => _chain?.SpectralUnderruns ?? 0;
        public int LatencyMs => _chain == null ? 0 : (int)Math.Round(_chain.LatencySamples * 1000.0 / PcmUtil.CanonicalRate);

        /// <summary>已处理的采集回调块数（诊断用）。</summary>
        public long BlocksProcessed => _blocks;

        /// <summary>已写入输出设备的字节数（诊断用）。</summary>
        public long OutputBytesWritten => _outBytes;

        /// <summary>输出缓冲曾达到的最大深度（毫秒），过大说明采样时钟漂移（诊断用）。</summary>
        public double PeakBufferedMs { get; private set; }

        private long _outBytes;

        public AudioEngine(int fftSize)
        {
            FftSize = fftSize;
            _chain = new EffectChain(fftSize);
        }

        public void UpdateSettings(VoiceSettings settings)
        {
            lock (_lock)
            {
                _chain.Settings = settings;
            }
        }

        public void Start(AudioDevice input, AudioDevice output, AudioDevice monitor)
        {
            Stop();

            if (input == null) throw new InvalidOperationException("请选择麦克风");
            if (output == null) throw new InvalidOperationException("请选择变声输出设备（虚拟声卡 CABLE Input）");

            lock (_lock)
            {
                try
                {
                    _chain.Reset();

                    // ---- 采集 ----
                    _capture = new WasapiCapture(input.Device, true, CaptureBufferMs);
                    var inFmt = _capture.WaveFormat;
                    _inBridge = new InputBridge(inFmt);

                    _mono = new float[16384];
                    _outScratch = new byte[1 << 19];
                    _monScratch = new byte[1 << 19];

                    // ---- 主输出（虚拟声卡）----
                    var outFmt = output.Device.AudioClient.MixFormat;
                    _outBridge = new OutputBridge(outFmt);
                    _outBuffer = new BufferedWaveProvider(outFmt)
                    {
                        BufferDuration = TimeSpan.FromMilliseconds(250),
                        DiscardOnBufferOverflow = true,
                        ReadFully = true
                    };
                    _render = new WasapiOut(output.Device, AudioClientShareMode.Shared, true, RenderLatencyMs);
                    _render.Init(_outBuffer);

                    // ---- 监听输出（可选）----
                    if (monitor != null)
                    {
                        var monFmt = monitor.Device.AudioClient.MixFormat;
                        _monBridge = new OutputBridge(monFmt);
                        _monBuffer = new BufferedWaveProvider(monFmt)
                        {
                            BufferDuration = TimeSpan.FromMilliseconds(300),
                            DiscardOnBufferOverflow = true,
                            ReadFully = true
                        };
                        _monitor = new WasapiOut(monitor.Device, AudioClientShareMode.Shared, true, RenderLatencyMs + 15);
                        _monitor.Init(_monBuffer);
                    }

                    InputName = input.Name;
                    OutputName = output.Name;
                    MonitorName = monitor?.Name ?? "";

                    _capture.DataAvailable += OnDataAvailable;
                    _capture.RecordingStopped += OnCaptureStopped;

                    _render.Play();
                    _monitor?.Play();
                    _capture.StartRecording();

                    _blocks = 0;
                    _driftResets = 0;

                    Message?.Invoke($"已启动：采集 {inFmt.SampleRate}Hz/{inFmt.Channels}ch -> 输出 {outFmt.SampleRate}Hz/{outFmt.Channels}ch");
                }
                catch
                {
                    Stop_NoLock();
                    throw;
                }
            }
        }

        public void Stop()
        {
            lock (_lock) Stop_NoLock();
        }

        private void Stop_NoLock()
        {
            try
            {
                if (_capture != null)
                {
                    _capture.DataAvailable -= OnDataAvailable;
                    _capture.RecordingStopped -= OnCaptureStopped;
                    try { _capture.StopRecording(); } catch { }
                    try { _capture.Dispose(); } catch { }
                    _capture = null;
                }

                try { _render?.Stop(); } catch { }
                try { _render?.Dispose(); } catch { }
                _render = null;

                try { _monitor?.Stop(); } catch { }
                try { _monitor?.Dispose(); } catch { }
                _monitor = null;

                _outBuffer = null;
                _monBuffer = null;
                _inBridge = null;
                _outBridge = null;
                _monBridge = null;
                _mono = null;
                _outScratch = null;
                _monScratch = null;

                InputLevel = 0f;
                OutputLevel = 0f;
            }
            catch
            {
                // 停止过程中的异常不应影响界面状态
            }
        }

        private void OnCaptureStopped(object sender, StoppedEventArgs e)
        {
            if (e.Exception != null)
                Message?.Invoke("采集已停止：" + e.Exception.Message);
        }

        private void OnDataAvailable(object sender, WaveInEventArgs e)
        {
            try
            {
                lock (_lock)
                {
                    if (_capture == null || _inBridge == null) return;

                    int n = _inBridge.Convert(e.Buffer, e.BytesRecorded, _mono);
                    if (n <= 0) return;

                    InputLevel = Peak(_mono, n);

                    _chain.Process(_mono, n);

                    OutputLevel = Peak(_mono, n);

                    int written = _outBridge.Convert(_mono, n, _outScratch, _outScratch.Length);
                    if (written > 0)
                    {
                        double buffered = _outBuffer.BufferedDuration.TotalMilliseconds;
                        if (buffered > PeakBufferedMs) PeakBufferedMs = buffered;

                        if (buffered > 140)
                        {
                            _outBuffer.ClearBuffer();
                            _driftResets++;
                        }
                        _outBuffer.AddSamples(_outScratch, 0, written);
                        _outBytes += written;
                    }

                    if (_monBuffer != null && _monBridge != null)
                    {
                        int mw = _monBridge.Convert(_mono, n, _monScratch, _monScratch.Length);
                        if (mw > 0)
                        {
                            if (_monBuffer.BufferedDuration.TotalMilliseconds > 160)
                                _monBuffer.ClearBuffer();
                            _monBuffer.AddSamples(_monScratch, 0, mw);
                        }
                    }

                    _blocks++;
                }
            }
            catch
            {
                // 音频回调里绝不能抛出异常
            }
        }

        private static float Peak(float[] buf, int count)
        {
            float p = 0f;
            for (int i = 0; i < count; i++)
            {
                float a = Math.Abs(buf[i]);
                if (a > p) p = a;
            }
            return p;
        }

        public void Dispose()
        {
            Stop();
        }
    }
}

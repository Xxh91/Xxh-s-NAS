using System;

namespace VoiceChanger.Dsp
{
    /// <summary>
    /// 完整效果链。设置对象通过引用原子替换（volatile），
    /// 音频回调里读到的永远是某个完整一致的快照，因此 UI 改动不需要加锁。
    /// </summary>
    public sealed class EffectChain
    {
        public const int SampleRate = 48000;

        private readonly SpectralVoiceTransformer _spectral;
        private readonly NoiseGate _gate;
        private readonly Compressor _comp;
        private readonly RingModulator _ring;
        private readonly DelayEffect _delay;
        private readonly Reverb _reverb;

        private readonly Biquad _teleHp = new Biquad();
        private readonly Biquad _teleLp = new Biquad();
        private readonly Biquad _lowShelf = new Biquad();
        private readonly Biquad _peak = new Biquad();
        private readonly Biquad _highShelf = new Biquad();
        private readonly Biquad _dcBlock = new Biquad();

        private readonly float[] _dry;

        private volatile VoiceSettings _settings;

        /// <summary>启动淡入长度。声码器输出的前几十毫秒只有一帧参与重叠相加
        /// （没有更早的帧可以叠加），归一化后电平会明显高于稳态，
        /// 听起来是一声"噗"。淡入必须长到能盖住它（约 2048+1024 个样本）。</summary>
        private const int FadeSamples = 4096;   // ≈85ms @48kHz
        private int _fadeRemaining = FadeSamples;

        private float _lastBass = float.NaN, _lastTreble = float.NaN, _lastPresence = float.NaN;
        private bool _lastTele;

        public EffectChain(int fftSize)
        {
            _spectral = new SpectralVoiceTransformer(fftSize);
            _gate = new NoiseGate(SampleRate);
            _comp = new Compressor(SampleRate);
            _ring = new RingModulator { SampleRate = SampleRate };
            _delay = new DelayEffect(SampleRate);
            _reverb = new Reverb(SampleRate);
            _dry = new float[8192];

            _dcBlock.HighPass(SampleRate, 25.0, 0.707);
            _settings = new VoiceSettings();
        }

        public int FftSize => _spectral.FftSize;

        public int LatencySamples => _spectral.LatencySamples;

        public long SpectralUnderruns => _spectral.Underruns;

        /// <summary>DSP 是否处于工作状态（用于诊断）。</summary>
        public bool SpectralActive => _spectral.Enabled;

        public VoiceSettings Settings
        {
            get => _settings;
            set
            {
                if (value == null) return;
                bool wasOn = _spectral.Enabled;
                var s = value;
                _spectral.Enabled = s.SpectralEnabled;
                if (s.SpectralEnabled && !wasOn)
                {
                    _spectral.Reset();
                    _fadeRemaining = FadeSamples;
                }
                _settings = s;
            }
        }

        public void Reset()
        {
            _spectral.Reset();
            _gate.Reset();
            _comp.Reset();
            _ring.Reset();
            _delay.Reset();
            _reverb.Reset();
            _teleHp.Reset(); _teleLp.Reset();
            _lowShelf.Reset(); _peak.Reset(); _highShelf.Reset(); _dcBlock.Reset();
            _lastBass = _lastTreble = _lastPresence = float.NaN;
            _fadeRemaining = FadeSamples;
        }

        public void Process(float[] buffer, int count)
        {
            var s = _settings;
            if (count > _dry.Length) count = _dry.Length;

            // 保存干信号（用于 Dry/Wet）
            float dryWet = Math.Clamp(s.DryWet, 0f, 1f);
            bool needDry = dryWet < 0.999f;
            if (needDry)
                Array.Copy(buffer, _dry, count);

            // 1) 去直流
            for (int i = 0; i < count; i++) buffer[i] = _dcBlock.Process(buffer[i]);

            // 2) 噪声门
            _gate.ThresholdDb = s.GateThresholdDb;
            if (s.GateEnabled) _gate.Process(buffer, count);

            // 3) 电话 / 无线电带通
            if (s.Telephone != _lastTele)
            {
                _lastTele = s.Telephone;
                if (s.Telephone)
                {
                    _teleHp.HighPass(SampleRate, 320.0, 0.8);
                    _teleLp.LowPass(SampleRate, 3300.0, 0.8);
                }
                else { _teleHp.Bypass(); _teleLp.Bypass(); }
            }
            if (s.Telephone)
                for (int i = 0; i < count; i++) buffer[i] = _teleLp.Process(_teleHp.Process(buffer[i]));

            // 4) 变调 + 共振峰（核心）
            _spectral.PitchRatio = s.PitchRatio;
            _spectral.FormantRatio = s.FormantRatio;
            _spectral.EnvelopeOrder = s.EnvelopeOrder;
            _spectral.PhaseLocking = s.PhaseLocking;
            _spectral.Process(buffer, count);

            // 5) EQ
            if (s.BassDb != _lastBass)
            {
                _lastBass = s.BassDb;
                _lowShelf.LowShelf(SampleRate, 220.0, s.BassDb);
            }
            if (s.PresenceDb != _lastPresence)
            {
                _lastPresence = s.PresenceDb;
                _peak.Peaking(SampleRate, 2800.0, s.PresenceDb, 0.9);
            }
            if (s.TrebleDb != _lastTreble)
            {
                _lastTreble = s.TrebleDb;
                _highShelf.HighShelf(SampleRate, 4500.0, s.TrebleDb);
            }
            if (s.BassDb != 0 || s.PresenceDb != 0 || s.TrebleDb != 0)
            {
                for (int i = 0; i < count; i++)
                {
                    float v = buffer[i];
                    if (s.BassDb != 0) v = _lowShelf.Process(v);
                    if (s.PresenceDb != 0) v = _peak.Process(v);
                    if (s.TrebleDb != 0) v = _highShelf.Process(v);
                    buffer[i] = v;
                }
            }

            // 6) 失真
            if (s.Drive > 0.001f) Distortion.Process(buffer, count, s.Drive);

            // 7) 环形调制（机器人）
            _ring.Frequency = s.RingModFreq;
            _ring.Mix = s.RingModMix;
            _ring.Process(buffer, count);

            // 8) 压缩
            _comp.Amount = s.Compressor;
            _comp.Process(buffer, count);

            // 9) 回声
            _delay.DelayMs = s.EchoDelayMs;
            _delay.Feedback = s.EchoFeedback;
            _delay.Mix = s.EchoMix;
            _delay.Process(buffer, count);

            // 10) 混响
            _reverb.RoomSize = s.ReverbSize;
            _reverb.Damping = s.ReverbDamping;
            _reverb.Mix = s.ReverbMix;
            _reverb.Process(buffer, count);

            // 11) Dry/Wet + 输出增益 + 软限幅
            float outGain = (float)Math.Pow(10.0, s.OutputGainDb / 20.0);
            for (int i = 0; i < count; i++)
            {
                float v = buffer[i];
                if (needDry) v = _dry[i] * (1f - dryWet) + v * dryWet;
                v *= outGain;
                // 软限幅，避免削顶爆音
                if (v > 0.98f) v = 0.98f + (float)Math.Tanh((v - 0.98f) * 3f) * 0.02f;
                else if (v < -0.98f) v = -0.98f + (float)Math.Tanh((v + 0.98f) * 3f) * 0.02f;

                // 启动淡入
                if (_fadeRemaining > 0)
                {
                    v *= (FadeSamples - _fadeRemaining) / (float)FadeSamples;
                    _fadeRemaining--;
                }

                buffer[i] = v;
            }
        }
    }
}

using System;

namespace VoiceChanger.Dsp
{
    /// <summary>
    /// 实时相位声码器，采用教科书式的「变速 + 重采样」结构：
    ///
    ///   分析 hop  Ha = N/4 固定  →  合成 hop  Hs = round(r·Ha)
    ///   帧按 Hs 做加权重叠相加（WOLA，除以滑动窗和 → 任意 hop 都能完美重构）
    ///   再从合成流里按 Hs/Ha 的比例重采样回去
    ///
    /// 为什么不直接在固定 hop 上缩放相位增量？因为那样重叠相加时相邻帧会带上
    /// Θ=(r−1)·ω_k·Ha 的相位失配，帧间互相抵消，输出会退化成
    /// 「正确频率 ± 帧率」的边带（+7 半音时 329.6−187.5=142.1Hz 会盖过主音）。
    /// 变速+重采样则让 Θ 只剩「瞬时频率偏离 bin 中心」这一小项，因此干净得多。
    ///
    /// 变调与共振峰搬移在同一遍 STFT 内完成，输入输出样本数严格守恒。
    /// </summary>
    public sealed class SpectralVoiceTransformer
    {
        private readonly int _n;
        private readonly int _half;
        private readonly int _hop;        // 分析 hop = N/4
        private readonly int _inMask, _olaMask, _tsmMask, _fifoMask;
        private readonly Fft _fft;

        private readonly float[] _win;    // Hann 分析窗
        private readonly float[] _inRing;
        private readonly float[] _ola, _olaW;   // 重叠相加缓冲 + 滑动窗和
        private readonly float[] _tsm;          // 变速后的样本流
        private readonly float[] _fifo;         // 最终输出 FIFO

        private readonly float[] _re, _im;
        private readonly float[] _mag, _phase, _lastPhase, _sumPhase, _adv;
        private readonly float[] _logMag, _cepRe, _cepIm;
        private readonly bool[] _peakFlag;
        private readonly int[] _peakIdx;

        private long _inWrite;       // 累计写入输入环的样本数
        private long _frameStart;    // 当前分析帧的绝对起始位置
        private long _tsmWrite;      // 变速流已产生样本数
        private double _rsPos;       // 重采样读位置（变速流坐标）
        private int _olaPos;         // 重叠相加环读/写位置（按合成 hop 前进）
        private int _fifoRead, _fifoCount;
        private readonly int _prime;

        private float _pitch = 1f;
        private float _formant = 1f;
        private bool _enabled;
        private int _envOrder = 80;
        private int _synHop;
        private double _ratio = 1.0;
        private bool _firstFrame = true;

        public SpectralVoiceTransformer(int fftSize)
        {
            if (fftSize < 128) fftSize = 128;
            _n = fftSize;
            _half = _n / 2;
            _hop = _n / 4;
            _fft = new Fft(_n);

            int inSize = 8 * _n;
            int olaSize = 4 * _n;
            int tsmSize = 8 * _n;
            _inMask = inSize - 1;
            _olaMask = olaSize - 1;
            _tsmMask = tsmSize - 1;

            // 输入需要 N 个样本的前瞻才能出第一帧，输出 FIFO 必须预填等量静音，
            // 再留出余量吸收采集回调块大小的抖动，否则会周期性下溢。
            _prime = _n + 1024;
            int fifoSize = 1;
            while (fifoSize < 4 * _prime) fifoSize <<= 1;
            _fifoMask = fifoSize - 1;

            _win = new float[_n];
            for (int i = 0; i < _n; i++)
                _win[i] = 0.5f * (1f - (float)Math.Cos(2.0 * Math.PI * i / _n));

            _inRing = new float[inSize];
            _ola = new float[olaSize];
            _olaW = new float[olaSize];
            _tsm = new float[tsmSize];
            _fifo = new float[fifoSize];

            _re = new float[_n];
            _im = new float[_n];
            _mag = new float[_half + 1];
            _phase = new float[_half + 1];
            _lastPhase = new float[_half + 1];
            _sumPhase = new float[_half + 1];
            _adv = new float[_half + 1];
            _logMag = new float[_n];
            _cepRe = new float[_n];
            _cepIm = new float[_n];
            _peakFlag = new bool[_half + 1];
            _peakIdx = new int[_half + 1];

            _synHop = _hop;
            _fifoCount = _prime;
            _fifoRead = 0;
        }

        public float PitchRatio
        {
            get => _pitch;
            set => _pitch = Math.Clamp(value, 0.25f, 4f);
        }

        public float FormantRatio
        {
            get => _formant;
            set => _formant = Math.Clamp(value, 0.5f, 2f);
        }

        public bool Enabled { get => _enabled; set => _enabled = value; }

        public bool PhaseLocking { get; set; } = true;

        /// <summary>倒谱 lifter 长度：越小谱包络越平滑。48k 下分辨率约为 48000/order Hz。</summary>
        public int EnvelopeOrder
        {
            get => _envOrder;
            set => _envOrder = Math.Clamp(value, 8, Math.Max(9, _half - 2));
        }

        public long Underruns { get; private set; }

        /// <summary>最近一帧估计出的对数谱包络（诊断用）。</summary>
        public float[] LastEnvelope { get; private set; }

        /// <summary>算法固有延迟（样本）。</summary>
        public int LatencySamples => _prime;

        public int FftSize => _n;

        public int HopSize => _hop;

        public void Reset()
        {
            Array.Clear(_inRing, 0, _inRing.Length);
            Array.Clear(_ola, 0, _ola.Length);
            Array.Clear(_olaW, 0, _olaW.Length);
            Array.Clear(_tsm, 0, _tsm.Length);
            Array.Clear(_fifo, 0, _fifo.Length);
            Array.Clear(_lastPhase, 0, _lastPhase.Length);
            Array.Clear(_sumPhase, 0, _sumPhase.Length);

            _inWrite = 0;
            _frameStart = 0;
            _tsmWrite = 0;
            _rsPos = 0;
            _olaPos = 0;
            _fifoRead = 0;
            _fifoCount = _prime;
            _synHop = _hop;
            _ratio = 1.0;
            _firstFrame = true;
            Underruns = 0;
        }

        /// <summary>就地处理 count 个单声道样本（48kHz float）。</summary>
        public void Process(float[] buffer, int count)
        {
            if (count <= 0) return;

            bool needWork = _enabled &&
                            (Math.Abs(_pitch - 1f) > 1e-4f || Math.Abs(_formant - 1f) > 1e-3f);
            if (!needWork) return;

            int mask = _inMask;
            for (int i = 0; i < count; i++)
                _inRing[(int)((_inWrite + i) & mask)] = buffer[i];
            _inWrite += count;

            int olaMask = _olaMask;
            int tsmMask = _tsmMask;

            while (_inWrite - _frameStart >= _n)
            {
                ProcessFrame();

                int synHop = _synHop;

                // 1) 从重叠相加环取出 synHop 个样本并归一化
                for (int i = 0; i < synHop; i++)
                {
                    int idx = (_olaPos + i) & olaMask;
                    float w = _olaW[idx];
                    // 必须给分母设下限。窗和在小 hop 下最低约 0.3（hop=N/2 时恒 ≥0.5），
                    // 而起始第一帧只有一帧贡献、窗和为 w²，会趋近 0。
                    if (w < 0.15f) w = 0.15f;
                    _tsm[(int)((_tsmWrite + i) & tsmMask)] = _ola[idx] / w;
                    _ola[idx] = 0f;
                    _olaW[idx] = 0f;
                }

                // 插值需要右邻居，补一个哨兵样本，避免读到尚未写入的槽位
                _tsm[(int)((_tsmWrite + synHop) & tsmMask)] = _tsm[(int)((_tsmWrite + synHop - 1) & tsmMask)];
                _tsmWrite += synHop;
                _olaPos = (_olaPos + synHop) & olaMask;
                _frameStart += _hop;

                // 2) 重采样回原速率：每帧产出恰好 _hop 个样本（synHop / ratio == _hop）
                double ratio = _ratio;
                for (int i = 0; i < _hop; i++)
                {
                    long i0 = (long)_rsPos;
                    float a = _tsm[(int)(i0 & tsmMask)];
                    float b = _tsm[(int)((i0 + 1) & tsmMask)];
                    float frac = (float)(_rsPos - i0);
                    _fifo[(_fifoRead + _fifoCount) & _fifoMask] = a + (b - a) * frac;
                    _fifoCount++;
                    _rsPos += ratio;
                }

                // 消除浮点累积误差：每帧结束读位置必然正好等于已产生样本数
                _rsPos = _tsmWrite;
            }

            // 3) 取走 count 个样本
            if (_fifoCount >= count)
            {
                for (int i = 0; i < count; i++)
                    buffer[i] = _fifo[(_fifoRead + i) & _fifoMask];
                _fifoRead = (_fifoRead + count) & _fifoMask;
                _fifoCount -= count;
            }
            else
            {
                Underruns++;
                int got = _fifoCount;
                for (int i = 0; i < got; i++)
                    buffer[i] = _fifo[(_fifoRead + i) & _fifoMask];
                for (int i = got; i < count; i++)
                    buffer[i] = 0f;
                _fifoRead = (_fifoRead + got) & _fifoMask;
                _fifoCount = 0;
            }
        }

        private void ProcessFrame()
        {
            int n = _n, half = _half;
            int inMask = _inMask;

            // ---- 合成 hop：按变调比例决定（同时决定重采样比例）----
            double ratio = _pitch;
            int synHop = (int)Math.Round(ratio * _hop);
            int lo = Math.Max(1, _n / 8);
            int hi = _n / 2;
            if (synHop < lo) synHop = lo;
            else if (synHop > hi) synHop = hi;
            _synHop = synHop;
            _ratio = (double)synHop / _hop;

            // ---- 取窗 + 前向 FFT ----
            for (int i = 0; i < n; i++)
            {
                _re[i] = _inRing[(int)((_frameStart + i) & inMask)] * _win[i];
                _im[i] = 0f;
            }
            _fft.Forward(_re, _im);

            // ---- 幅度 / 相位 ----
            for (int k = 0; k <= half; k++)
            {
                float r = _re[k], im = _im[k];
                _mag[k] = (float)Math.Sqrt(r * r + im * im);
                _phase[k] = (float)Math.Atan2(im, r);
            }

            const float twoPi = 2f * MathF.PI;
            float binAdv = twoPi * _hop / n;    // 每分析 hop 的期望相位增量（每 bin）

            if (_firstFrame)
            {
                // 第一帧没有"上一帧相位"，直接套用普通公式会把 Δφ 当成整段相位差，
                // 得到乱七八糟的瞬时频率，在输出开头炸出一声闷响。
                // 这里退化为"频率正好落在 bin 中心"，起步干净。
                for (int k = 0; k <= half; k++)
                {
                    _lastPhase[k] = _phase[k];
                    _adv[k] = k * binAdv;
                }
                _firstFrame = false;
            }
            else
            {
                for (int k = 0; k <= half; k++)
                {
                    // 先减去该 bin 的期望增量，再对偏差做 princarg，最后加回期望增量。
                    // 顺序不能颠倒：先折叠 Δφ 会让瞬时频率估计全错。
                    float d = _phase[k] - _lastPhase[k] - k * binAdv;
                    _lastPhase[k] = _phase[k];
                    d -= twoPi * (float)Math.Round(d / twoPi);
                    _adv[k] = k * binAdv + d;       // = ω_k · Ha
                }
            }

            // ---- 共振峰搬移（对原始幅度谱做谱包络频率轴弯折）----
            ApplyFormantWarp();

            // ---- 抗混叠：重采样提速后超过 Nyquist 的分量必须丢掉 ----
            float killBin = (half - 1) / (float)_ratio;
            for (int k = 0; k <= half; k++)
                if (k > killBin) _mag[k] = 0f;

            // ---- 合成相位：相位增量按合成 hop 缩放 ----
            double hopScale = _ratio;
            if (PhaseLocking) AccumulateLocked(hopScale);
            else
                for (int k = 0; k <= half; k++) _sumPhase[k] += (float)(_adv[k] * hopScale);

            // ---- 组装合成谱（共轭对称，保证输出为实信号）----
            for (int k = 0; k <= half; k++)
            {
                float m = _mag[k];
                float ph = _sumPhase[k];
                _re[k] = m * (float)Math.Cos(ph);
                _im[k] = m * (float)Math.Sin(ph);
                if (k > 0 && k < half)
                {
                    _re[n - k] = _re[k];
                    _im[n - k] = -_im[k];
                }
            }

            _fft.Inverse(_re, _im);

            // ---- 加权重叠相加（WOLA）----
            // 分析窗与合成窗都要加。只加分析窗、靠除以滑动窗和来重构，
            // 在谱被修改后是危险的：修改会让帧内容在窗边缘不再随窗衰减，
            // 除以极小的窗和会把边缘放大成爆音（实测在启动后第 2 块出现满幅尖峰）。
            // 加上合成窗后，帧贡献在边缘被压到 0，除法就始终安全。
            int olaMask = _olaMask;
            int basePos = _olaPos;
            for (int i = 0; i < n; i++)
            {
                float w = _win[i];
                _ola[(basePos + i) & olaMask] += _re[i] * w;
                _olaW[(basePos + i) & olaMask] += w * w;
            }
        }

        /// <summary>倒谱法谱包络估计 + 频率轴弯折，直接修改 _mag。</summary>
        private void ApplyFormantWarp()
        {
            if (Math.Abs(_formant - 1f) < 1e-3f) return;

            int n = _n, half = _half;

            for (int k = 0; k <= half; k++) _logMag[k] = (float)Math.Log(_mag[k] + 1e-9f);
            for (int k = 1; k < half; k++) _logMag[n - k] = _logMag[k];

            Array.Copy(_logMag, _cepRe, n);
            Array.Clear(_cepIm, 0, n);
            _fft.Inverse(_cepRe, _cepIm);

            int L = _envOrder;
            for (int i = L; i <= n - L; i++) { _cepRe[i] = 0f; _cepIm[i] = 0f; }

            _fft.Forward(_cepRe, _cepIm);

            // 诊断用：留一份估计出来的对数谱包络
            if (LastEnvelope == null || LastEnvelope.Length != _half + 1)
                LastEnvelope = new float[_half + 1];
            Array.Copy(_cepRe, LastEnvelope, _half + 1);

            float inv = 1f / _formant;
            for (int k = 0; k <= half; k++)
            {
                float src = k * inv;
                if (src > half) { _mag[k] = 0f; continue; }

                int i0 = (int)src;
                int i1 = i0 + 1; if (i1 > half) i1 = half;
                float frac = src - i0;
                float env = _cepRe[i0] + (_cepRe[i1] - _cepRe[i0]) * frac;
                float cur = _cepRe[k];

                float gain = (float)Math.Exp(env - cur);
                // 钳位只用于防止数值爆炸。谱包络在峰值以下 80dB 开外的区域本来就听不见，
                // 那里增益给多少都无所谓；但如果钳得太紧（例如 ±30dB），
                // 升调时需要的巨大提升会被削平，导致共振峰搬移"卡住"上不去。
                if (gain > 22026f) gain = 22026f;          // e^10 ≈ +87 dB
                else if (gain < 4.54e-5f) gain = 4.54e-5f; // e^-10
                _mag[k] *= gain;
            }
        }

        /// <summary>identity phase locking：以谱峰为中心锁定邻域相位，显著减少金属感。</summary>
        private void AccumulateLocked(double hopScale)
        {
            int half = _half;

            Array.Clear(_peakFlag, 0, _peakFlag.Length);
            for (int k = 2; k < half - 1; k++)
            {
                float m = _mag[k];
                if (m > 1e-7f && m > _mag[k - 1] && m >= _mag[k + 1] &&
                    m > _mag[k - 2] && m > _mag[k + 2])
                {
                    _peakFlag[k] = true;
                }
            }

            int np = 0;
            for (int k = 0; k <= half; k++)
                if (_peakFlag[k]) _peakIdx[np++] = k;

            if (np == 0)
            {
                for (int k = 0; k <= half; k++) _sumPhase[k] += (float)(_adv[k] * hopScale);
                return;
            }

            for (int j = 0; j < np; j++)
            {
                int p = _peakIdx[j];
                int left = (j == 0) ? 0 : ((_peakIdx[j - 1] + p) >> 1) + 1;
                int right = (j == np - 1) ? half : ((_peakIdx[j + 1] + p) >> 1);

                _sumPhase[p] += (float)(_adv[p] * hopScale);
                float baseOff = _sumPhase[p] - _phase[p];

                for (int k = left; k <= right; k++)
                {
                    if (k == p) continue;
                    _sumPhase[k] = baseOff + _phase[k];
                }
            }
        }
    }
}

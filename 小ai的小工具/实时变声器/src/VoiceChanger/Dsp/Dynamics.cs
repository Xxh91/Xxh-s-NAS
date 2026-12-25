using System;

namespace VoiceChanger.Dsp
{
    /// <summary>噪声门：抑制麦克风底噪，安静时彻底静音。</summary>
    public sealed class NoiseGate
    {
        private int _sr;
        private float _env;
        private float _gain = 1f;
        private int _hold;

        public NoiseGate(int sampleRate) => _sr = sampleRate;

        /// <summary>阈值（dBFS，例如 -50）。&lt;= -90 视为关闭。</summary>
        public float ThresholdDb { get; set; } = -90f;

        public void Reset() { _env = 0f; _gain = 1f; _hold = 0; }

        public void Process(float[] buf, int count)
        {
            if (ThresholdDb <= -89f) { _gain = 1f; return; }

            float thr = (float)Math.Pow(10.0, ThresholdDb / 20.0);
            // 包络：3ms 起振，80ms 释放
            float atk = (float)Math.Exp(-1.0 / (_sr * 0.003));
            float rel = (float)Math.Exp(-1.0 / (_sr * 0.080));
            float smooth = (float)Math.Exp(-1.0 / (_sr * 0.005));
            int holdLen = _sr / 12;   // ~80ms 保持

            for (int i = 0; i < count; i++)
            {
                float a = Math.Abs(buf[i]);
                _env = a > _env ? atk * _env + (1 - atk) * a : rel * _env + (1 - rel) * a;

                float target;
                if (_env >= thr) { target = 1f; _hold = holdLen; }
                else if (_hold > 0) { _hold--; target = 1f; }
                else target = 0f;

                _gain += (target - _gain) * (1f - smooth);
                buf[i] *= _gain;
            }
        }
    }

    /// <summary>前馈压缩器，让声音更"实"、远近一致。</summary>
    public sealed class Compressor
    {
        private readonly int _sr;
        private float _env;
        private float _gain = 1f;

        public Compressor(int sampleRate) => _sr = sampleRate;

        /// <summary>0 = 关闭，1 = 强力压缩。</summary>
        public float Amount { get; set; }

        public float MakeupDb { get; set; }

        public void Reset() { _env = 0f; _gain = 1f; }

        public void Process(float[] buf, int count)
        {
            if (Amount <= 0.001f) return;

            float amt = Math.Clamp(Amount, 0f, 1f);
            float threshold = (float)Math.Pow(10.0, (-26f + 14f * (1f - amt)) / 20.0);
            float ratio = 1f + amt * 9f;
            float atk = (float)Math.Exp(-1.0 / (_sr * 0.006));
            float rel = (float)Math.Exp(-1.0 / (_sr * 0.120));
            float makeup = (float)Math.Pow(10.0, (MakeupDb + amt * 4.0) / 20.0);

            for (int i = 0; i < count; i++)
            {
                float a = Math.Abs(buf[i]);
                _env = a > _env ? atk * _env + (1 - atk) * a : rel * _env + (1 - rel) * a;

                float over = _env / threshold;
                float gain = 1f;
                if (over > 1f)
                    gain = (float)Math.Pow(over, 1.0 / ratio - 1.0);

                // 平滑增益，避免抽吸
                _gain += (gain - _gain) * 0.35f;
                buf[i] *= _gain * makeup;
            }
        }
    }

    /// <summary>软削波失真（怪兽 / 嘶吼）。</summary>
    public static class Distortion
    {
        public static void Process(float[] buf, int count, float drive)
        {
            if (drive <= 0.001f) return;

            float g = 1f + drive * 24f;
            float norm = 1f / (float)Math.Tanh(g);
            for (int i = 0; i < count; i++)
                buf[i] = (float)Math.Tanh(buf[i] * g) * norm;
        }
    }
}

using System;

namespace VoiceChanger.Dsp
{
    /// <summary>单抽头反馈延时（回声 / 空旷感）。</summary>
    public sealed class DelayEffect
    {
        private float[] _buf;
        private int _mask;
        private int _pos;
        private int _sr;

        public DelayEffect(int sampleRate)
        {
            _sr = sampleRate;
            Allocate(1000);
        }

        public float Mix { get; set; }
        public float Feedback { get; set; } = 0.35f;
        public float DelayMs { get; set; } = 180f;

        public void Reset()
        {
            if (_buf != null) Array.Clear(_buf, 0, _buf.Length);
            _pos = 0;
        }

        private void Allocate(int maxMs)
        {
            int size = 1;
            int need = _sr * maxMs / 1000 + 4;
            while (size < need) size <<= 1;
            _buf = new float[size];
            _mask = size - 1;
            _pos = 0;
        }

        public void Process(float[] buf, int count)
        {
            if (Mix <= 0.0001f || _buf == null) return;

            int delay = (int)(_sr * Math.Clamp(DelayMs, 20f, 900f) / 1000f);
            if (delay >= _buf.Length - 1) delay = _buf.Length - 2;

            float mix = Mix;
            float dry = 1f - mix;
            float fb = Math.Clamp(Feedback, 0f, 0.85f);
            int mask = _mask;

            for (int i = 0; i < count; i++)
            {
                int r = (_pos - delay) & mask;
                float d = _buf[r];
                float x = buf[i];
                _buf[_pos] = x + d * fb;
                _pos = (_pos + 1) & mask;
                buf[i] = x * dry + d * mix;
            }
        }
    }
}

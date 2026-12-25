using System;

namespace VoiceChanger.Dsp
{
    /// <summary>环形调制（机器人音）。</summary>
    public sealed class RingModulator
    {
        private double _phase;
        private int _sr = 48000;

        public int SampleRate { get => _sr; set => _sr = value; }
        public float Frequency { get; set; } = 45f;
        public float Mix { get; set; }

        public void Reset() => _phase = 0;

        public void Process(float[] buf, int count)
        {
            if (Mix <= 0.0001f) return;

            float mix = Mix;
            float dry = 1f - mix;
            double inc = 2.0 * Math.PI * Frequency / _sr;

            for (int i = 0; i < count; i++)
            {
                float carrier = (float)Math.Sin(_phase);
                _phase += inc;
                if (_phase > 2.0 * Math.PI) _phase -= 2.0 * Math.PI;
                float x = buf[i];
                buf[i] = x * dry + x * carrier * mix;
            }
        }
    }
}

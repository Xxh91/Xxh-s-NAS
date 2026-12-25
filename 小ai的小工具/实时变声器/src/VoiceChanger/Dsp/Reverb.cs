using System;

namespace VoiceChanger.Dsp
{
    /// <summary>轻量 Schroeder / Freeverb 风格混响（单声道）。</summary>
    public sealed class Reverb
    {
        private sealed class Comb
        {
            public float[] Buf;
            public int Mask;
            public int Pos;
            public float Store;

            public Comb(int size)
            {
                int s = 1;
                while (s < size) s <<= 1;
                Buf = new float[s];
                Mask = s - 1;
            }

            public float Process(float x, float feedback, float damp)
            {
                float y = Buf[Pos];
                Store = y * (1f - damp) + Store * damp;
                Buf[Pos] = x + Store * feedback;
                Pos = (Pos + 1) & Mask;
                return y;
            }

            public void Clear() { Array.Clear(Buf, 0, Buf.Length); Pos = 0; Store = 0f; }
        }

        private sealed class AllPass
        {
            public float[] Buf;
            public int Mask;
            public int Pos;

            public AllPass(int size)
            {
                int s = 1;
                while (s < size) s <<= 1;
                Buf = new float[s];
                Mask = s - 1;
            }

            public float Process(float x, float g)
            {
                float y = Buf[Pos];
                Buf[Pos] = x + y * g;
                Pos = (Pos + 1) & Mask;
                return y - x;
            }

            public void Clear() { Array.Clear(Buf, 0, Buf.Length); Pos = 0; }
        }

        private readonly Comb[] _combs;
        private readonly AllPass[] _allPass;
        private readonly float _scale;

        public float Mix { get; set; }
        public float RoomSize { get; set; } = 0.6f;
        public float Damping { get; set; } = 0.35f;

        public Reverb(int sampleRate)
        {
            _scale = sampleRate / 44100f;

            int[] combTune = { 1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617 };
            int[] apTune = { 556, 441, 341, 225 };

            _combs = new Comb[combTune.Length];
            for (int i = 0; i < combTune.Length; i++) _combs[i] = new Comb((int)(combTune[i] * _scale));

            _allPass = new AllPass[apTune.Length];
            for (int i = 0; i < apTune.Length; i++) _allPass[i] = new AllPass((int)(apTune[i] * _scale));
        }

        public void Reset()
        {
            foreach (var c in _combs) c.Clear();
            foreach (var a in _allPass) a.Clear();
        }

        public void Process(float[] buf, int count)
        {
            if (Mix <= 0.0001f) return;

            float fb = 0.7f + Math.Clamp(RoomSize, 0f, 1f) * 0.28f;
            float damp = Math.Clamp(Damping, 0f, 0.95f) * 0.4f;
            float mix = Mix;
            float dry = 1f - mix * 0.35f;

            for (int i = 0; i < count; i++)
            {
                float x = buf[i] * 0.25f;
                float acc = 0f;
                for (int c = 0; c < _combs.Length; c++)
                    acc += _combs[c].Process(x, fb, damp);

                acc *= 1f / _combs.Length;

                for (int a = 0; a < _allPass.Length; a++)
                    acc = _allPass[a].Process(acc, 0.5f);

                buf[i] = buf[i] * dry + acc * mix * 3.0f;
            }
        }
    }
}

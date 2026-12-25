using System;

namespace VoiceChanger.Dsp
{
    /// <summary>原地 radix-2 复数 FFT（float），带预计算旋转因子表与位反转表。</summary>
    internal sealed class Fft
    {
        private readonly int _n;
        private readonly float[] _cos;
        private readonly float[] _sin;
        private readonly int[] _rev;

        public Fft(int n)
        {
            if (n < 2 || (n & (n - 1)) != 0)
                throw new ArgumentException("FFT 长度必须是 2 的幂", nameof(n));

            _n = n;
            int levels = 0;
            while ((1 << levels) < n) levels++;

            _cos = new float[n / 2];
            _sin = new float[n / 2];
            for (int i = 0; i < n / 2; i++)
            {
                double a = -2.0 * Math.PI * i / n;
                _cos[i] = (float)Math.Cos(a);
                _sin[i] = (float)Math.Sin(a);
            }

            _rev = new int[n];
            for (int i = 0; i < n; i++)
            {
                int v = i, r = 0;
                for (int b = 0; b < levels; b++) { r = (r << 1) | (v & 1); v >>= 1; }
                _rev[i] = r;
            }
        }

        public int Size => _n;

        public void Forward(float[] re, float[] im) => Transform(re, im, false);

        public void Inverse(float[] re, float[] im) => Transform(re, im, true);

        private void Transform(float[] re, float[] im, bool inverse)
        {
            int n = _n;

            for (int i = 0; i < n; i++)
            {
                int j = _rev[i];
                if (j > i)
                {
                    float t = re[i]; re[i] = re[j]; re[j] = t;
                    t = im[i]; im[i] = im[j]; im[j] = t;
                }
            }

            for (int len = 2; len <= n; len <<= 1)
            {
                int half = len >> 1;
                int step = n / len;
                for (int i = 0; i < n; i += len)
                {
                    int tw = 0;
                    for (int k = 0; k < half; k++, tw += step)
                    {
                        float wr = _cos[tw];
                        float wi = inverse ? -_sin[tw] : _sin[tw];
                        int a = i + k;
                        int b = a + half;
                        float xr = re[b] * wr - im[b] * wi;
                        float xi = re[b] * wi + im[b] * wr;
                        re[b] = re[a] - xr;
                        im[b] = im[a] - xi;
                        re[a] += xr;
                        im[a] += xi;
                    }
                }
            }

            if (inverse)
            {
                float inv = 1f / n;
                for (int i = 0; i < n; i++) { re[i] *= inv; im[i] *= inv; }
            }
        }
    }
}

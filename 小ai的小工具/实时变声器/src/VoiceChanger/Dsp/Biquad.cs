using System;

namespace VoiceChanger.Dsp
{
    /// <summary>RBJ 双二阶滤波器（Direct Form I）。</summary>
    public sealed class Biquad
    {
        private float _b0 = 1f, _b1, _b2, _a1, _a2;
        private float _x1, _x2, _y1, _y2;

        public void Reset() => _x1 = _x2 = _y1 = _y2 = 0f;

        public void Bypass()
        {
            _b0 = 1f; _b1 = _b2 = _a1 = _a2 = 0f;
        }

        private void Set(double b0, double b1, double b2, double a0, double a1, double a2)
        {
            double inv = 1.0 / a0;
            _b0 = (float)(b0 * inv);
            _b1 = (float)(b1 * inv);
            _b2 = (float)(b2 * inv);
            _a1 = (float)(a1 * inv);
            _a2 = (float)(a2 * inv);
        }

        public void LowShelf(int sr, double f0, double gainDb)
        {
            if (Math.Abs(gainDb) < 0.01) { Bypass(); return; }
            double A = Math.Pow(10.0, gainDb / 40.0);
            double w0 = 2.0 * Math.PI * f0 / sr;
            double cw = Math.Cos(w0), sw = Math.Sin(w0);
            double alpha = sw / 2.0 * Math.Sqrt(2.0);
            double sq = 2.0 * Math.Sqrt(A) * alpha;
            Set(
                A * ((A + 1) - (A - 1) * cw + sq),
                2 * A * ((A - 1) - (A + 1) * cw),
                A * ((A + 1) - (A - 1) * cw - sq),
                (A + 1) + (A - 1) * cw + sq,
                -2 * ((A - 1) + (A + 1) * cw),
                (A + 1) + (A - 1) * cw - sq);
        }

        public void HighShelf(int sr, double f0, double gainDb)
        {
            if (Math.Abs(gainDb) < 0.01) { Bypass(); return; }
            double A = Math.Pow(10.0, gainDb / 40.0);
            double w0 = 2.0 * Math.PI * f0 / sr;
            double cw = Math.Cos(w0), sw = Math.Sin(w0);
            double alpha = sw / 2.0 * Math.Sqrt(2.0);
            double sq = 2.0 * Math.Sqrt(A) * alpha;
            Set(
                A * ((A + 1) + (A - 1) * cw + sq),
                -2 * A * ((A - 1) + (A + 1) * cw),
                A * ((A + 1) + (A - 1) * cw - sq),
                (A + 1) - (A - 1) * cw + sq,
                2 * ((A - 1) - (A + 1) * cw),
                (A + 1) - (A - 1) * cw - sq);
        }

        public void Peaking(int sr, double f0, double gainDb, double q)
        {
            if (Math.Abs(gainDb) < 0.01) { Bypass(); return; }
            double A = Math.Pow(10.0, gainDb / 40.0);
            double w0 = 2.0 * Math.PI * f0 / sr;
            double cw = Math.Cos(w0), sw = Math.Sin(w0);
            double alpha = sw / (2.0 * Math.Max(0.05, q));
            Set(1 + alpha * A, -2 * cw, 1 - alpha * A, 1 + alpha / A, -2 * cw, 1 - alpha / A);
        }

        public void HighPass(int sr, double f0, double q)
        {
            double w0 = 2.0 * Math.PI * f0 / sr;
            double cw = Math.Cos(w0), sw = Math.Sin(w0);
            double alpha = sw / (2.0 * Math.Max(0.05, q));
            Set((1 + cw) / 2, -(1 + cw), (1 + cw) / 2, 1 + alpha, -2 * cw, 1 - alpha);
        }

        public void LowPass(int sr, double f0, double q)
        {
            double w0 = 2.0 * Math.PI * f0 / sr;
            double cw = Math.Cos(w0), sw = Math.Sin(w0);
            double alpha = sw / (2.0 * Math.Max(0.05, q));
            Set((1 - cw) / 2, 1 - cw, (1 - cw) / 2, 1 + alpha, -2 * cw, 1 - alpha);
        }

        public float Process(float x)
        {
            float y = _b0 * x + _b1 * _x1 + _b2 * _x2 - _a1 * _y1 - _a2 * _y2;
            _x2 = _x1; _x1 = x;
            _y2 = _y1; _y1 = y;
            return y;
        }
    }
}

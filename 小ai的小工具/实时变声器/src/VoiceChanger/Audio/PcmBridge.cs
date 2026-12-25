using System;
using NAudio.Wave;

namespace VoiceChanger.Audio
{
    internal static class PcmUtil
    {
        public const int CanonicalRate = 48000;

        private static readonly Guid SubTypeIeeeFloat = new Guid("00000003-0000-0010-8000-00aa00389b71");

        public static bool IsFloat(WaveFormat fmt)
        {
            if (fmt.Encoding == WaveFormatEncoding.IeeeFloat) return true;
            if (fmt is WaveFormatExtensible ext) return ext.SubFormat == SubTypeIeeeFloat;
            return false;
        }

        public static int BytesPerSample(WaveFormat fmt) => Math.Max(1, fmt.BitsPerSample / 8);

        public static unsafe float Read(byte[] src, int offset, int bps, bool isFloat)
        {
            switch (bps)
            {
                case 1:
                    // 8-bit PCM 是无符号的
                    return (src[offset] - 128) / 128f;
                case 2:
                    return (short)(src[offset] | (src[offset + 1] << 8)) / 32768f;
                case 3:
                    {
                        int v = src[offset] | (src[offset + 1] << 8) | (src[offset + 2] << 16);
                        if ((v & 0x800000) != 0) v |= unchecked((int)0xFF000000);
                        return v / 8388608f;
                    }
                case 4:
                    if (isFloat)
                    {
                        int bits = src[offset] | (src[offset + 1] << 8) | (src[offset + 2] << 16) | (src[offset + 3] << 24);
                        return BitConverter.Int32BitsToSingle(bits);
                    }
                    {
                        int v = src[offset] | (src[offset + 1] << 8) | (src[offset + 2] << 16) | (src[offset + 3] << 24);
                        return (float)(v / 2147483648.0);
                    }
                default:
                    return 0f;
            }
        }

        public static void Write(byte[] dst, int offset, int bps, bool isFloat, float v)
        {
            switch (bps)
            {
                case 1:
                    {
                        int i = (int)MathF.Round(v * 128f) + 128;
                        if (i < 0) i = 0; else if (i > 255) i = 255;
                        dst[offset] = (byte)i;
                        break;
                    }
                case 2:
                    {
                        int i = (int)MathF.Round(v * 32767f);
                        if (i < -32768) i = -32768; else if (i > 32767) i = 32767;
                        dst[offset] = (byte)(i & 0xFF);
                        dst[offset + 1] = (byte)((i >> 8) & 0xFF);
                        break;
                    }
                case 3:
                    {
                        int i = (int)MathF.Round(v * 8388607f);
                        if (i < -8388608) i = -8388608; else if (i > 8388607) i = 8388607;
                        dst[offset] = (byte)(i & 0xFF);
                        dst[offset + 1] = (byte)((i >> 8) & 0xFF);
                        dst[offset + 2] = (byte)((i >> 16) & 0xFF);
                        break;
                    }
                case 4:
                    if (isFloat)
                    {
                        int bits = BitConverter.SingleToInt32Bits(v);
                        dst[offset] = (byte)(bits & 0xFF);
                        dst[offset + 1] = (byte)((bits >> 8) & 0xFF);
                        dst[offset + 2] = (byte)((bits >> 16) & 0xFF);
                        dst[offset + 3] = (byte)((bits >> 24) & 0xFF);
                    }
                    else
                    {
                        double d = Math.Clamp(v, -1f, 1f) * 2147483647.0;
                        int i = (int)d;
                        dst[offset] = (byte)(i & 0xFF);
                        dst[offset + 1] = (byte)((i >> 8) & 0xFF);
                        dst[offset + 2] = (byte)((i >> 16) & 0xFF);
                        dst[offset + 3] = (byte)((i >> 24) & 0xFF);
                    }
                    break;
            }
        }
    }

    /// <summary>设备原生格式音频 -> 48kHz 单声道 float。</summary>
    public sealed class InputBridge
    {
        private readonly WaveFormat _fmt;
        private readonly int _channels;
        private readonly int _bps;
        private readonly bool _isFloat;
        private readonly double _step;
        private readonly float[] _tmp;

        private double _pos;
        private float _last;

        public InputBridge(WaveFormat fmt)
        {
            _fmt = fmt;
            _channels = Math.Max(1, fmt.Channels);
            _bps = PcmUtil.BytesPerSample(fmt);
            _isFloat = PcmUtil.IsFloat(fmt);
            _step = (double)fmt.SampleRate / PcmUtil.CanonicalRate;
            _tmp = new float[65536];
        }

        public WaveFormat Format => _fmt;

        public void Reset() { _pos = 0; _last = 0f; }

        private float Pick(int i) => i < 0 ? _last : _tmp[i];

        /// <summary>返回写入 dst 的样本数。</summary>
        public int Convert(byte[] src, int bytes, float[] dst)
        {
            if (bytes <= 0) return 0;

            int frames = bytes / _fmt.BlockAlign;
            if (frames <= 0) return 0;
            if (frames > _tmp.Length) frames = _tmp.Length;

            int ch = _channels;
            int bps = _bps;
            bool isFloat = _isFloat;

            if (ch == 1)
            {
                for (int i = 0; i < frames; i++)
                    _tmp[i] = PcmUtil.Read(src, i * bps, bps, isFloat);
            }
            else
            {
                for (int i = 0; i < frames; i++)
                {
                    int baseOff = i * _fmt.BlockAlign;
                    float acc = 0f;
                    for (int c = 0; c < ch; c++)
                        acc += PcmUtil.Read(src, baseOff + c * bps, bps, isFloat);
                    _tmp[i] = acc / ch;
                }
            }

            int outCount = 0;
            int cap = dst.Length;
            double p = _pos;
            double step = _step;

            while (outCount < cap)
            {
                int i0 = (int)Math.Floor(p);
                if (i0 + 1 > frames - 1) break;
                float a = Pick(i0);
                float b = Pick(i0 + 1);
                dst[outCount++] = a + (b - a) * (float)(p - i0);
                p += step;
            }

            _pos = p - frames;
            _last = _tmp[frames - 1];
            return outCount;
        }
    }

    /// <summary>48kHz 单声道 float -> 设备原生格式音频。</summary>
    public sealed class OutputBridge
    {
        private readonly WaveFormat _fmt;
        private readonly int _channels;
        private readonly int _bps;
        private readonly bool _isFloat;
        private readonly double _step;
        private readonly float[] _tmp;

        private double _pos;
        private float _last;

        public OutputBridge(WaveFormat fmt)
        {
            _fmt = fmt;
            _channels = Math.Max(1, fmt.Channels);
            _bps = PcmUtil.BytesPerSample(fmt);
            _isFloat = PcmUtil.IsFloat(fmt);
            _step = (double)PcmUtil.CanonicalRate / fmt.SampleRate;
            _tmp = new float[65536];
        }

        public WaveFormat Format => _fmt;

        public void Reset() { _pos = 0; _last = 0f; }

        private float Pick(int i) => i < 0 ? _last : _tmp[i];

        /// <summary>返回写入 dst 的字节数。</summary>
        public int Convert(float[] src, int count, byte[] dst, int dstCapacity)
        {
            if (count <= 0) return 0;
            if (count > _tmp.Length) count = _tmp.Length;

            Array.Copy(src, _tmp, count);

            int frames = 0;
            double p = _pos;
            double step = _step;
            int maxFrames = dstCapacity / _fmt.BlockAlign;

            // 先算出重采样后的样本，暂存回 _tmp 尾部之后的独立区域
            // （用第二个临时区避免覆盖源数据）
            if (_resampled == null || _resampled.Length < maxFrames + 2)
                _resampled = new float[maxFrames + 2];

            while (frames < maxFrames)
            {
                int i0 = (int)Math.Floor(p);
                if (i0 + 1 > count - 1) break;
                float a = Pick(i0);
                float b = Pick(i0 + 1);
                _resampled[frames++] = a + (b - a) * (float)(p - i0);
                p += step;
            }

            _pos = p - count;
            _last = _tmp[count - 1];

            int ch = _channels;
            int bps = _bps;
            bool isFloat = _isFloat;
            int blockAlign = _fmt.BlockAlign;

            for (int i = 0; i < frames; i++)
            {
                float v = _resampled[i];
                int baseOff = i * blockAlign;
                for (int c = 0; c < ch; c++)
                    PcmUtil.Write(dst, baseOff + c * bps, bps, isFloat, v);
            }

            return frames * blockAlign;
        }

        private float[] _resampled;
    }
}

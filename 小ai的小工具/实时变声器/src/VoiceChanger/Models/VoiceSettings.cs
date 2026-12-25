using System;
using System.Text.Json.Serialization;

namespace VoiceChanger
{
    /// <summary>
    /// 一套完整的变声参数。属性使用"用户单位"（半音 / 百分比 / dB），
    /// 计算属性给出 DSP 需要的比例值。
    /// </summary>
    public sealed class VoiceSettings
    {
        // ---- 核心：变调 / 共振峰 ----
        /// <summary>变调量（半音，-12 ~ +12）。</summary>
        public float PitchSemitones { get; set; }

        /// <summary>共振峰缩放（百分比，-50 ~ +50）。正值更"细/年轻"，负值更"粗/低沉"。</summary>
        public float FormantPercent { get; set; }

        /// <summary>倒谱阶数：越小谱包络越平滑（共振峰搬移越粗糙），48k 下分辨率约 48000/order Hz。</summary>
        public int EnvelopeOrder { get; set; } = 80;

        /// <summary>相位锁定，明显减少金属感。</summary>
        public bool PhaseLocking { get; set; } = true;

        /// <summary>干湿比：0 = 完全原声，1 = 完全处理后的声音。</summary>
        public float DryWet { get; set; } = 0.92f;

        // ---- 音色 ----
        /// <summary>低频搁架增益（dB，220Hz）。</summary>
        public float BassDb { get; set; }

        /// <summary>中频临场感增益（dB，2.8kHz）。</summary>
        public float PresenceDb { get; set; }

        /// <summary>高频搁架增益（dB，4.5kHz）。</summary>
        public float TrebleDb { get; set; }

        // ---- 装饰类效果 ----
        /// <summary>软削波失真 0~1。</summary>
        public float Drive { get; set; }

        /// <summary>环形调制混合比 0~1（机器人音）。</summary>
        public float RingModMix { get; set; }

        /// <summary>环形调制频率（Hz）。</summary>
        public float RingModFreq { get; set; } = 45f;

        /// <summary>回声混合比 0~1。</summary>
        public float EchoMix { get; set; }

        /// <summary>回声延时（ms）。</summary>
        public float EchoDelayMs { get; set; } = 180f;

        /// <summary>回声反馈 0~0.85。</summary>
        public float EchoFeedback { get; set; } = 0.32f;

        /// <summary>混响混合比 0~1。</summary>
        public float ReverbMix { get; set; }

        /// <summary>混响空间大小 0~1。</summary>
        public float ReverbSize { get; set; } = 0.6f;

        /// <summary>混响高频衰减 0~1。</summary>
        public float ReverbDamping { get; set; } = 0.35f;

        // ---- 动态 ----
        /// <summary>噪声门阈值（dBFS），&lt;= -89 表示关闭。</summary>
        public float GateThresholdDb { get; set; } = -70f;

        /// <summary>压缩量 0~1。</summary>
        public float Compressor { get; set; } = 0.3f;

        /// <summary>输出增益（dB，-24 ~ +24）。</summary>
        public float OutputGainDb { get; set; }

        /// <summary>电话 / 对讲机带通（300–3400Hz）。</summary>
        public bool Telephone { get; set; }

        // ---- 计算属性（不序列化）----

        [JsonIgnore]
        public float PitchRatio => (float)Math.Pow(2.0, PitchSemitones / 12.0);

        [JsonIgnore]
        public float FormantRatio => Math.Clamp(1f + FormantPercent / 100f, 0.5f, 2f);

        /// <summary>只有在变调或共振峰非中性时才需要跑相位声码器（省 CPU、零算法延迟）。</summary>
        [JsonIgnore]
        public bool SpectralEnabled =>
            Math.Abs(PitchSemitones) > 0.05f || Math.Abs(FormantPercent) > 0.5f;

        [JsonIgnore]
        public bool GateEnabled => GateThresholdDb > -89f;

        public VoiceSettings Clone() => (VoiceSettings)MemberwiseClone();

        public static VoiceSettings CreateDefault() => new VoiceSettings();
    }
}

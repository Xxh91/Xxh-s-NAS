using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VoiceChanger
{
    public sealed class Preset
    {
        public string Name { get; set; } = "新预设";
        public bool BuiltIn { get; set; }
        public VoiceSettings Settings { get; set; } = new VoiceSettings();

        public Preset() { }

        public Preset(string name, VoiceSettings s, bool builtIn = false)
        {
            Name = name;
            Settings = s;
            BuiltIn = builtIn;
        }

        public override string ToString() => Name;
    }

    /// <summary>内置预设 + 用户预设的读写（JSON 存在 exe 同目录，方便手工编辑）。</summary>
    public static class PresetStore
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public static string FilePath =>
            Path.Combine(AppContext.BaseDirectory, "presets.json");

        public static List<Preset> BuiltIn()
        {
            var list = new List<Preset>();

            list.Add(new Preset("原声直通", new VoiceSettings
            {
                PitchSemitones = 0f,
                FormantPercent = 0f,
                DryWet = 1f,
                GateThresholdDb = -90f,
                Compressor = 0f
            }, true));

            list.Add(new Preset("温柔女声", new VoiceSettings
            {
                PitchSemitones = 5f, FormantPercent = 18f, DryWet = 1f,
                TrebleDb = 2f, PresenceDb = 1.5f, BassDb = -2f,
                Compressor = 0.35f, GateThresholdDb = -62f,
                OutputGainDb = -4f
            }, true));

            list.Add(new Preset("元气少女", new VoiceSettings
            {
                PitchSemitones = 7.5f, FormantPercent = 27f, DryWet = 1f,
                TrebleDb = 3.5f, PresenceDb = 2.5f, BassDb = -4f,
                Compressor = 0.5f, GateThresholdDb = -60f, EnvelopeOrder = 70,
                OutputGainDb = -4f
            }, true));

            list.Add(new Preset("成熟御姐", new VoiceSettings
            {
                PitchSemitones = 3.2f, FormantPercent = 11f, DryWet = 1f,
                BassDb = 2f, PresenceDb = 3f, TrebleDb = 0.5f,
                Compressor = 0.45f, GateThresholdDb = -64f,
                OutputGainDb = -4f
            }, true));

            list.Add(new Preset("低沉男声", new VoiceSettings
            {
                PitchSemitones = -5f, FormantPercent = -16f, DryWet = 1f,
                BassDb = 3f, TrebleDb = -2f, PresenceDb = 1f,
                Compressor = 0.4f, GateThresholdDb = -64f,
                OutputGainDb = -4f
            }, true));

            list.Add(new Preset("磁性大叔", new VoiceSettings
            {
                PitchSemitones = -7.5f, FormantPercent = -24f, DryWet = 1f,
                BassDb = 5.5f, TrebleDb = -3f, PresenceDb = 1.5f,
                Compressor = 0.5f, GateThresholdDb = -64f, EnvelopeOrder = 90,
                OutputGainDb = -4f
            }, true));

            list.Add(new Preset("小萝莉", new VoiceSettings
            {
                PitchSemitones = 10f, FormantPercent = 36f, DryWet = 1f,
                TrebleDb = 4.5f, BassDb = -6f, PresenceDb = 2f,
                Compressor = 0.55f, GateThresholdDb = -58f, EnvelopeOrder = 60,
                OutputGainDb = -4f
            }, true));

            list.Add(new Preset("机器人", new VoiceSettings
            {
                PitchSemitones = 0f, FormantPercent = -5f, DryWet = 1f,
                RingModMix = 0.62f, RingModFreq = 52f,
                BassDb = -3f, TrebleDb = 2f, PresenceDb = 3f,
                Compressor = 0.5f, GateThresholdDb = -60f
            }, true));

            list.Add(new Preset("电话音", new VoiceSettings
            {
                PitchSemitones = 0f, FormantPercent = 0f, DryWet = 1f,
                Telephone = true, BassDb = -6f, TrebleDb = -4f,
                Drive = 0.18f, Compressor = 0.7f, GateThresholdDb = -58f
            }, true));

            list.Add(new Preset("外星人", new VoiceSettings
            {
                PitchSemitones = 6f, FormantPercent = 45f, DryWet = 1f,
                RingModMix = 0.3f, RingModFreq = 26f,
                EchoMix = 0.22f, EchoDelayMs = 95f, EchoFeedback = 0.3f,
                TrebleDb = 3f, Compressor = 0.4f, GateThresholdDb = -60f,
                OutputGainDb = -4f, EnvelopeOrder = 55
            }, true));

            list.Add(new Preset("怪兽", new VoiceSettings
            {
                PitchSemitones = -11f, FormantPercent = -32f, DryWet = 1f,
                Drive = 0.55f, BassDb = 6.5f, TrebleDb = -2f,
                ReverbMix = 0.28f, ReverbSize = 0.75f,
                Compressor = 0.6f, GateThresholdDb = -62f, EnvelopeOrder = 95
            }, true));

            list.Add(new Preset("空旷大厅", new VoiceSettings
            {
                PitchSemitones = 0f, FormantPercent = 0f, DryWet = 1f,
                ReverbMix = 0.5f, ReverbSize = 0.92f, ReverbDamping = 0.22f,
                EchoMix = 0.12f, EchoDelayMs = 240f, EchoFeedback = 0.25f,
                GateThresholdDb = -70f
            }, true));

            list.Add(new Preset("气声耳语", new VoiceSettings
            {
                PitchSemitones = 2f, FormantPercent = 6f, DryWet = 1f,
                TrebleDb = 6f, BassDb = -10f, PresenceDb = 3f,
                Compressor = 0.7f, GateThresholdDb = -54f,
                OutputGainDb = -4f
            }, true));

            list.Add(new Preset("新闻主播", new VoiceSettings
            {
                PitchSemitones = -1f, FormantPercent = -3f, DryWet = 1f,
                BassDb = 3f, PresenceDb = 4.5f, TrebleDb = 2f,
                Compressor = 0.6f, GateThresholdDb = -56f,
                OutputGainDb = -4f
            }, true));

            return list;
        }

        public static List<Preset> LoadAll()
        {
            var result = BuiltIn();
            try
            {
                if (File.Exists(FilePath))
                {
                    string json = File.ReadAllText(FilePath);
                    var user = JsonSerializer.Deserialize<List<Preset>>(json, Options);
                    if (user != null)
                    {
                        foreach (var p in user)
                        {
                            if (p == null || string.IsNullOrWhiteSpace(p.Name)) continue;
                            if (p.Settings == null) p.Settings = new VoiceSettings();
                            p.BuiltIn = false;
                            result.Add(p);
                        }
                    }
                }
            }
            catch
            {
                // 预设文件损坏不应阻止程序启动
            }
            return result;
        }

        public static void SaveUser(IEnumerable<Preset> all)
        {
            var user = new List<Preset>();
            foreach (var p in all)
                if (!p.BuiltIn) user.Add(p);

            string json = JsonSerializer.Serialize(user, Options);
            File.WriteAllText(FilePath, json);
        }
    }
}

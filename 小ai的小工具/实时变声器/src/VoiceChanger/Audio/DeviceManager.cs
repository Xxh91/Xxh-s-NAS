using System;
using System.Collections.Generic;
using NAudio.CoreAudioApi;

namespace VoiceChanger.Audio
{
    public sealed class AudioDevice
    {
        private string _name;
        private string _id;
        private WaveFormatInfo _info;

        public MMDevice Device { get; }
        public string Id => _id ??= (Device?.ID ?? "");

        // FriendlyName / MixFormat 都是 COM 调用。某些声卡驱动上
        // device.AudioClient.MixFormat 要 2~3 秒（会去激活音频引擎），
        // 所以这里一律惰性求值 —— 枚举设备列表时必须保持毫秒级。
        public string Name => _name ??= (Device?.FriendlyName ?? "");
        public WaveFormatInfo Info => _info ??= ReadInfo();

        /// <summary>哨兵项："不使用"。</summary>
        public bool IsNone => Device == null;

        public static AudioDevice None(string label = "（不使用）") => new AudioDevice(label);

        private AudioDevice(string label)
        {
            _name = label;
            _info = new WaveFormatInfo();
        }

        public AudioDevice(MMDevice device)
        {
            Device = device;
        }

        private WaveFormatInfo ReadInfo()
        {
            try
            {
                var fmt = Device.AudioClient.MixFormat;
                return new WaveFormatInfo
                {
                    SampleRate = fmt.SampleRate,
                    Channels = fmt.Channels,
                    BitsPerSample = fmt.BitsPerSample
                };
            }
            catch
            {
                return new WaveFormatInfo();
            }
        }

        public bool IsVirtualCable => DeviceManager.LooksLikeVirtualCable(Name);

        /// <summary>界面上显示的文本，虚拟声卡会打上标记。</summary>
        public string Display => IsVirtualCable ? Name + "   [虚拟声卡]" : Name;

        public override string ToString() => Name;
    }

    public sealed class WaveFormatInfo
    {
        public int SampleRate { get; set; }
        public int Channels { get; set; }
        public int BitsPerSample { get; set; }

        public override string ToString() => $"{SampleRate} Hz / {Channels} 声道 / {BitsPerSample} bit";
    }

    public static class DeviceManager
    {
        private static MMDeviceEnumerator _enumerator;

        private static MMDeviceEnumerator Enumerator =>
            _enumerator ??= new MMDeviceEnumerator();

        public static List<AudioDevice> Inputs() => Enumerate(DataFlow.Capture);

        public static List<AudioDevice> Outputs() => Enumerate(DataFlow.Render);

        private static List<AudioDevice> Enumerate(DataFlow flow)
        {
            var list = new List<AudioDevice>();
            try
            {
                foreach (var d in Enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
                {
                    try { list.Add(new AudioDevice(d)); }
                    catch { /* 忽略无法读取的设备 */ }
                }
            }
            catch
            {
                // 设备枚举失败时返回空列表，由界面提示
            }
            return list;
        }

        /// <summary>识别 VB-Audio Virtual Cable / VoiceMeeter / Virtual Audio Cable。</summary>
        public static bool LooksLikeVirtualCable(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.ToLowerInvariant();
            return n.Contains("cable input") || n.Contains("cable output") ||
                   n.Contains("vb-audio") || n.Contains("voicemeeter") ||
                   n.Contains("virtual audio cable") || n.Contains("vac ") ||
                   n.Contains("virtual cable");
        }

        /// <summary>在输出设备里找 VB-CABLE 的输入端点（我们要往这里灌数据）。</summary>
        public static AudioDevice FindCableInput(List<AudioDevice> outputs)
        {
            foreach (var d in outputs)
            {
                string n = d.Name.ToLowerInvariant();
                if (n.Contains("cable input")) return d;
            }
            foreach (var d in outputs)
            {
                string n = d.Name.ToLowerInvariant();
                if (n.Contains("vb-audio") || n.Contains("voicemeeter input")) return d;
            }
            return null;
        }

        /// <summary>在输入设备里找 VB-CABLE 的输出端点（微信/会议软件要选这个当麦克风）。</summary>
        public static AudioDevice FindCableOutput(List<AudioDevice> inputs)
        {
            foreach (var d in inputs)
            {
                string n = d.Name.ToLowerInvariant();
                if (n.Contains("cable output")) return d;
            }
            foreach (var d in inputs)
            {
                string n = d.Name.ToLowerInvariant();
                if (n.Contains("vb-audio") || n.Contains("voicemeeter output")) return d;
            }
            return null;
        }

        /// <summary>找一个"真实"麦克风：优先系统默认通信设备，其次第一个非虚拟设备。</summary>
        public static AudioDevice FindDefaultMicrophone(List<AudioDevice> inputs)
        {
            try
            {
                var def = Enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
                if (def != null)
                {
                    foreach (var d in inputs)
                        if (d.Id == def.ID && !d.IsVirtualCable) return d;
                }
            }
            catch { }

            foreach (var d in inputs)
                if (!d.IsVirtualCable) return d;
            return inputs.Count > 0 ? inputs[0] : null;
        }

        /// <summary>找默认扬声器/耳机，用作监听输出。</summary>
        public static AudioDevice FindDefaultSpeaker(List<AudioDevice> outputs)
        {
            try
            {
                var def = Enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                if (def != null)
                {
                    foreach (var d in outputs)
                        if (d.Id == def.ID && !d.IsVirtualCable) return d;
                }
            }
            catch { }

            foreach (var d in outputs)
                if (!d.IsVirtualCable) return d;
            return outputs.Count > 0 ? outputs[0] : null;
        }
    }
}

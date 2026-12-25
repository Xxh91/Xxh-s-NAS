using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScreenGuard.Core;

/// <summary>全局 JSON 序列化设置（中文不转义，便于老师直接编辑配置文件）。</summary>
public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>紧凑模式（用于网络传输，一行一条）。</summary>
    public static readonly JsonSerializerOptions Wire = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string ToJson<T>(T value, bool indented = true) =>
        JsonSerializer.Serialize(value, indented ? Options : Wire);

    public static T? FromJson<T>(string json) =>
        JsonSerializer.Deserialize<T>(json, Options);

    public static string ToWire<T>(T value) => JsonSerializer.Serialize(value, Wire);

    public static T? FromWire<T>(string json) =>
        JsonSerializer.Deserialize<T>(json, Wire);

    public static T LoadOrCreate<T>(string path, Func<T> factory) where T : class
    {
        try
        {
            if (File.Exists(path))
            {
                var text = File.ReadAllText(path, Encoding.UTF8);
                var loaded = FromJson<T>(text);
                if (loaded is not null) return loaded;
            }
        }
        catch
        {
            // 配置损坏时回退到默认值，避免大屏端因为一个坏 JSON 起不来。
        }

        var fresh = factory();
        TrySave(path, fresh);
        return fresh;
    }

    public static bool TrySave<T>(string path, T value)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, ToJson(value), new UTF8Encoding(false));
            File.Move(tmp, path, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

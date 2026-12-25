using System.Security.Cryptography;
using System.Text;

namespace ScreenGuard.Core;

/// <summary>控制口令的常量时间比较，避免被计时侧信道试探。</summary>
public static class Token
{
    public static bool Matches(string? expected, string? actual)
    {
        if (string.IsNullOrEmpty(expected)) return false;
        if (actual is null) return false;

        var a = Encoding.UTF8.GetBytes(expected);
        var b = Encoding.UTF8.GetBytes(actual);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    public static string NewSecret(int bytes = 12)
    {
        var buf = RandomNumberGenerator.GetBytes(bytes);
        return Convert.ToHexString(buf).ToLowerInvariant();
    }
}

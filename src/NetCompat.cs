using System.Net.Security;
using System.Security.Authentication;

namespace HMDLauncher;

/// <summary>网络与系统兼容辅助：Windows 7 默认未启用 TLS 1.2，且缺少部分新版系统 API，这里统一处理。</summary>
internal static class NetCompat
{
    /// <summary>强制使用 TLS 1.2（Win7 SP1 + 更新、Win8+、Win10/11 均支持；GitHub / LittleSkin 等站点也要求 TLS 1.2+）。</summary>
    public static SslClientAuthenticationOptions SslOptions() => new()
    {
        EnabledSslProtocols = SslProtocols.Tls12,
    };

    public static bool IsLegacyWindows =>
        Environment.OSVersion.Platform == PlatformID.Win32NT && Environment.OSVersion.Version.Major < 10;

    public static string WindowsLabel
    {
        get
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return Environment.OSVersion.VersionString;
            var v = Environment.OSVersion.Version;
            if (v.Major == 6 && v.Minor == 1) return "Windows 7";
            if (v.Major == 6 && v.Minor == 2) return "Windows 8";
            if (v.Major == 6 && v.Minor == 3) return "Windows 8.1";
            return $"Windows {v.Major}.{v.Minor}";
        }
    }
}

using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HMDLauncher;

internal enum AccountKind
{
    Offline,
    Yggdrasil,
    /// <summary>正版 Microsoft 账户：登录、正版验证、UUID 与皮肤由 Horizon 官方启动器管理。</summary>
    Official,
}

internal sealed class Account
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public AccountKind Kind { get; set; } = AccountKind.Offline;
    public string Name { get; set; } = "";
    public string Uuid { get; set; } = "";
    public string? SkinPath { get; set; }
    public string? CapePath { get; set; }
    public bool Slim { get; set; }
    public string? AuthServer { get; set; }
    public string? AccessToken { get; set; }
    public string? ClientToken { get; set; }
    public string? LoginName { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    [JsonIgnore] public string KindLabel => Kind switch
    {
        AccountKind.Offline => "离线账户",
        AccountKind.Yggdrasil => "第三方账户（Yggdrasil）",
        _ => "正版账户（官方启动器）",
    };
    [JsonIgnore] public bool OfficialBound =>
        Kind == AccountKind.Official && !string.IsNullOrWhiteSpace(Uuid) &&
        new string(Uuid.Where(Uri.IsHexDigit).ToArray()).Length == 32;
    [JsonIgnore] public string UuidDashed => string.IsNullOrWhiteSpace(Uuid) ? "未绑定正版 ID" : OfflineUuid.Dash(Uuid);
}

internal sealed class AppSettings
{
    public string GameDir { get; set; } = "";
    public string InstallRoot { get; set; } = Installer.DefaultRoot();
    public bool MirrorPreferred { get; set; } = true;
    /// <summary>0 = auto test; 1..4 = fixed domestic mirror index in DownloadEngine.</summary>
    public int PreferredMirrorIndex { get; set; } = 0;
    /// <summary>0 = unlimited; otherwise Windows job-object commit limit in MiB.</summary>
    public int MemoryLimitMb { get; set; } = 0;
    public string SelectedAccountId { get; set; } = "";
    public string LastServer { get; set; } = "";
    public string LastWorld { get; set; } = "";
    /// <summary>往期版本保存目录；留空时使用 &lt;InstallRoot&gt;\past-versions。</summary>
    public string PastVersionsDir { get; set; } = "";
}

internal static class AppStore
{
    public static string DataDir
    {
        get
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HMDLauncher");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string CacheDir
    {
        get
        {
            string dir = Path.Combine(DataDir, "cache");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SkinsDir
    {
        get
        {
            string dir = Path.Combine(DataDir, "skins");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SettingsPath => Path.Combine(DataDir, "settings.json");
    public static string AccountsPath => Path.Combine(DataDir, "accounts.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true,
    };

    public static AppSettings LoadSettings()
    {
        AppSettings s;
        try
        {
            s = File.Exists(SettingsPath)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), JsonOptions) ?? new AppSettings()
                : new AppSettings();
        }
        catch
        {
            s = new AppSettings();
        }
        if (string.IsNullOrWhiteSpace(s.GameDir)) s.GameDir = AutoDetectGameDir(s.InstallRoot);
        if (string.IsNullOrWhiteSpace(s.InstallRoot)) s.InstallRoot = Installer.DefaultRoot();
        if (s.PreferredMirrorIndex is < 0 or > 4) s.PreferredMirrorIndex = 0;
        if (s.MemoryLimitMb < 0) s.MemoryLimitMb = 0;
        return s;
    }

    public static void SaveSettings(AppSettings s)
    {
        try
        {
            WriteAtomic(SettingsPath, JsonSerializer.Serialize(s, JsonOptions));
        }
        catch { }
    }

    public static List<Account> LoadAccounts()
    {
        try
        {
            if (File.Exists(AccountsPath))
            {
                var list = JsonSerializer.Deserialize<List<Account>>(File.ReadAllText(AccountsPath), JsonOptions);
                if (list is not null)
                    return list.Where(a => !string.IsNullOrWhiteSpace(a.Name) &&
                                           (a.Kind == AccountKind.Official || !string.IsNullOrWhiteSpace(a.Uuid)))
                        .ToList();
            }
        }
        catch { }
        return new List<Account>();
    }

    public static void SaveAccounts(List<Account> accounts)
    {
        try
        {
            WriteAtomic(AccountsPath, JsonSerializer.Serialize(accounts, JsonOptions));
        }
        catch { }
    }

    private static void WriteAtomic(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp-" + Guid.NewGuid().ToString("N")[..6];
        File.WriteAllText(tmp, text, new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }

    public static string AutoDetectGameDir(string installRoot)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(installRoot))
        {
            candidates.Add(Path.Combine(installRoot, "game"));
            candidates.Add(installRoot);
        }
        try
        {
            string? existing = Installer.ExistingLauncherRoot();
            if (!string.IsNullOrWhiteSpace(existing))
            {
                // location.json usually points at <root>\launcher; its sibling is <root>\game.
                string? root = Directory.GetParent(existing.TrimEnd('\\', '/'))?.FullName;
                if (root is not null) candidates.Add(Path.Combine(root, "game"));
            }
        }
        catch { }
        candidates.Add(@"F:\rustmc\game");
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "horizon", "game"));
        foreach (var c in candidates)
        {
            try
            {
                if (Directory.Exists(c) && Directory.Exists(Path.Combine(c, "logs"))) return Path.GetFullPath(c);
            }
            catch { }
        }
        foreach (var c in candidates)
        {
            try { if (Directory.Exists(c)) return Path.GetFullPath(c); } catch { }
        }
        return string.IsNullOrWhiteSpace(installRoot) ? Installer.DefaultRoot() : Path.Combine(installRoot, "game");
    }
}

internal static class OfflineUuid
{
    /// <summary>Java UUID.nameUUIDFromBytes("OfflinePlayer:" + name): MD5, version 3, RFC 4122 variant.</summary>
    public static string ForName(string name)
    {
        byte[] hash = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));
        hash[6] = (byte)((hash[6] & 0x0F) | 0x30);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string Dash(string uuid)
    {
        string hex = new string(uuid.Where(Uri.IsHexDigit).ToArray()).ToLowerInvariant();
        if (hex.Length != 32) return uuid;
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }

    public static bool ValidName(string? name) =>
        !string.IsNullOrEmpty(name) && name.Length is >= 1 and <= 16 &&
        name.All(c => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_');
}

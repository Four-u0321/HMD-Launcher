using System.Diagnostics;

namespace HMDLauncher;

/// <summary>
/// 定位并打开 Horizon 官方启动器（horizon-launcher.exe）。
/// 正版 Microsoft 登录、正版验证、UUID/皮肤与在线模式会话都留在官方启动器里，
/// HMD 只负责把「正版账户」的启动请求转交给官方 CLI，不读取也不保存任何微软令牌。
/// </summary>
internal static class OfficialLauncherLocator
{
    public const string ExeName = "horizon-launcher.exe";

    /// <summary>按常见安装位置查找官方启动器；找不到返回 null。</summary>
    public static string? Find(AppSettings settings)
    {
        var candidates = new List<string>();

        void Add(string? path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path)) return;
                string full = Path.GetFullPath(path);
                if (File.Exists(full) && !candidates.Contains(full, StringComparer.OrdinalIgnoreCase))
                    candidates.Add(full);
            }
            catch { }
        }

        // 1) HMD 下载/安装器写入的位置：<InstallRoot>\Horizon Launcher\horizon-launcher.exe
        Add(Path.Combine(settings.InstallRoot, "Horizon Launcher", ExeName));

        // 2) 游戏目录的上一级（通常是 F:\rustmc\game -> F:\rustmc\Horizon Launcher）
        try
        {
            if (!string.IsNullOrWhiteSpace(settings.GameDir))
            {
                string? parent = Directory.GetParent(Path.GetFullPath(settings.GameDir).TrimEnd('\\', '/'))?.FullName;
                if (parent is not null) Add(Path.Combine(parent, "Horizon Launcher", ExeName));
            }
        }
        catch { }

        // 3) 默认安装根目录，以及安装目录/游戏目录所在盘的根目录（例如 F:\Horizon Launcher）
        Add(@"F:\rustmc\Horizon Launcher\horizon-launcher.exe");
        foreach (string? anchor in new[] { settings.InstallRoot, settings.GameDir })
        {
            try
            {
                if (string.IsNullOrWhiteSpace(anchor)) continue;
                string? root = Path.GetPathRoot(Path.GetFullPath(anchor));
                if (!string.IsNullOrWhiteSpace(root)) Add(Path.Combine(root, "Horizon Launcher", ExeName));
            }
            catch { }
        }

        // 4) location.json 指向的 launcher 数据目录的上一级
        try
        {
            string? launcherRoot = Installer.ExistingLauncherRoot();
            if (!string.IsNullOrWhiteSpace(launcherRoot))
            {
                string? parent = Directory.GetParent(launcherRoot.TrimEnd('\\', '/'))?.FullName;
                if (parent is not null) Add(Path.Combine(parent, "Horizon Launcher", ExeName));
            }
        }
        catch { }

        // 5) 官方安装器常见的用户级安装目录
        try
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(local))
            {
                Add(Path.Combine(local, "Programs", "Horizon Launcher", ExeName));
                Add(Path.Combine(local, "Horizon Launcher", ExeName));
                Add(Path.Combine(local, "horizon-launcher", ExeName));
            }
        }
        catch { }

        return candidates.FirstOrDefault();
    }

    /// <summary>打开官方启动器图形界面，供用户完成 Microsoft 登录。</summary>
    public static bool OpenGui(AppSettings settings, Action<string>? log, out string? error)
    {
        error = null;
        string? exe = Find(settings);
        if (exe is null)
        {
            error = "未找到 Horizon 官方启动器（horizon-launcher.exe）。请先运行一次官方启动器，或在「下载安装」页重新安装官方启动器。";
            return false;
        }
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? Environment.CurrentDirectory,
                UseShellExecute = true,
            };
            Process.Start(psi);
            log?.Invoke("已打开 Horizon 官方启动器：" + exe);
            return true;
        }
        catch (Exception ex)
        {
            error = "无法打开 Horizon 官方启动器：" + ex.Message;
            return false;
        }
    }
}
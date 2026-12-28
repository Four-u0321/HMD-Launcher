using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace HMDLauncher;

internal sealed record InstallProgress(double Fraction, string Status);

internal sealed class InstallResult
{
    public string Root { get; init; } = "";
    public string ExePath { get; init; } = "";
    public string Tag { get; init; } = "";
}

internal static class Installer
{
    public const string GameTopFolder = "horizon-windows-x64/";

    public static string AppDataDir => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    public static string LocationFilePath => Path.Combine(AppDataDir, "horizon-launcher-location", "location.json");

    public static string DefaultRoot()
    {
        try
        {
            if (Directory.Exists("F:\\")) return @"F:\rustmc";
        }
        catch { }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, "HorizonMC");
    }

    /// <summary>Reads the launcher root an existing location.json points at, or null.</summary>
    public static string? ExistingLauncherRoot()
    {
        try
        {
            if (!File.Exists(LocationFilePath)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(LocationFilePath));
            if (doc.RootElement.TryGetProperty("roots", out var roots) &&
                roots.TryGetProperty("launcher", out var launcher))
                return launcher.GetString();
        }
        catch { }
        return null;
    }

    public static async Task<InstallResult> InstallAsync(
        string root,
        string launcherZipPath,
        string gameZipPath,
        NightlyInfo info,
        IProgress<InstallProgress> progress,
        Action<string> log,
        bool createDesktopShortcut,
        CancellationToken ct)
    {
        root = Path.GetFullPath(root);
        string launcherData = Path.Combine(root, "launcher");
        string gameDir = Path.Combine(root, "game");
        string versionsDir = Path.Combine(launcherData, "versions");
        string launcherAppDir = Path.Combine(root, "Horizon Launcher");
        string exePath = Path.Combine(launcherAppDir, "horizon-launcher.exe");

        Directory.CreateDirectory(root);
        Directory.CreateDirectory(launcherData);
        Directory.CreateDirectory(gameDir);
        Directory.CreateDirectory(versionsDir);
        Directory.CreateDirectory(launcherAppDir);
        ct.ThrowIfCancellationRequested();

        // 1. Launcher executable (about 5% of the install step)
        log("正在安装 Horizon 启动器…");
        progress.Report(new InstallProgress(0.02, "正在安装启动器…"));
        ExtractLauncher(launcherZipPath, exePath);
        progress.Report(new InstallProgress(0.06, "启动器已就位"));
        log($"  ✓ 启动器已写入 {exePath}");

        // 2. Game files, extracted to a staging folder and moved into place atomically
        string finalDir = Path.Combine(versionsDir, info.Tag);
        string staging = Path.GetFullPath(Path.Combine(versionsDir, ".staging-" + Guid.NewGuid().ToString("N")[..10]));
        try
        {
            log("正在解压游戏文件（约 290 MB，3900+ 个文件，首次可能需要一两分钟）…");
            await Task.Run(() => ExtractGame(gameZipPath, staging, info.Tag, progress, log, ct), ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            if (!File.Exists(Path.Combine(staging, "horizon-client.exe")))
                throw new InvalidDataException("解压后的游戏目录缺少 horizon-client.exe");

            log("正在写入版本目录…");
            if (Directory.Exists(finalDir))
            {
                log($"  发现已安装的 {info.Tag}，正在替换旧文件…");
                DeleteDirectoryWithRetry(finalDir);
            }
            Directory.Move(staging, finalDir);
            File.WriteAllBytes(Path.Combine(finalDir, ".installed"), Array.Empty<byte>());
            progress.Report(new InstallProgress(0.9, "游戏文件安装完成"));
            log($"  ✓ 游戏版本已安装到 {finalDir}");
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                try { Directory.Delete(staging, true); } catch { }
            }
        }

        // 3. settings.json: make the freshly installed build the selected one
        log("正在写入启动器配置…");
        WriteSettings(launcherData, info.Tag);
        progress.Report(new InstallProgress(0.95, "启动器配置已写入"));

        // 4. Data-location pointer so the launcher uses <root>\launcher and <root>\game
        WriteLocation(launcherData, gameDir);
        progress.Report(new InstallProgress(0.98, "数据目录指向已设置"));
        log($"  ✓ 数据位置：{launcherData}");
        log($"  ✓ 游戏目录：{gameDir}");

        // 5. Desktop shortcut (optional, never fatal)
        if (createDesktopShortcut)
        {
            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string link = Path.Combine(desktop, "Horizon Launcher.lnk");
                CreateShortcut(link, exePath, launcherAppDir);
                log($"  ✓ 已创建桌面快捷方式：{link}");
            }
            catch (Exception ex)
            {
                log($"  ! 桌面快捷方式创建失败（不影响使用）：{DownloadEngine.ShortError(ex)}");
            }
        }

        progress.Report(new InstallProgress(1.0, "安装完成"));
        return new InstallResult { Root = root, ExePath = exePath, Tag = info.Tag };
    }

    private static void ExtractLauncher(string zipPath, string exePath)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var entry = archive.Entries.FirstOrDefault(e =>
            e.Name.Equals("horizon-launcher.exe", StringComparison.OrdinalIgnoreCase));
        if (entry is null) throw new InvalidDataException("启动器压缩包中没有 horizon-launcher.exe");
        string tmp = exePath + ".new";
        try
        {
            entry.ExtractToFile(tmp, overwrite: true);
            try
            {
                File.Move(tmp, exePath, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException("无法替换 horizon-launcher.exe，请先完全退出正在运行的 Horizon 启动器后重试", ex);
            }
        }
        finally
        {
            DownloadEngine.TryDelete(tmp);
        }
    }

    private static void ExtractGame(string zipPath, string staging, string tag, IProgress<InstallProgress> progress, Action<string> log, CancellationToken ct)
    {
        Directory.CreateDirectory(staging);
        string stagingFull = Path.GetFullPath(staging);
        if (!stagingFull.EndsWith(Path.DirectorySeparatorChar))
            stagingFull += Path.DirectorySeparatorChar;

        using var archive = ZipFile.OpenRead(zipPath);
        var entries = archive.Entries;
        int total = entries.Count;
        string prefix = "";
        var first = entries.FirstOrDefault(e => !string.IsNullOrEmpty(e.FullName));
        if (first is not null)
        {
            var name = first.FullName.Replace('\\', '/');
            int slash = name.IndexOf('/');
            if (slash > 0) prefix = name[..(slash + 1)];
        }

        var sw = Stopwatch.StartNew();
        long lastReport = 0;
        int processed = 0;
        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            processed++;
            if (string.IsNullOrEmpty(entry.Name)) continue; // directory entry

            string rel = entry.FullName.Replace('\\', '/');
            if (prefix.Length > 0 && rel.StartsWith(prefix, StringComparison.Ordinal))
                rel = rel[prefix.Length..];
            rel = rel.TrimStart('/');
            if (rel.Length == 0) continue;

            string target = Path.GetFullPath(Path.Combine(stagingFull, rel.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(stagingFull, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"压缩包内路径不安全：{entry.FullName}");

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);

            long now = sw.ElapsedMilliseconds;
            if (now - lastReport >= 120 || processed == total)
            {
                lastReport = now;
                double frac = processed / (double)Math.Max(1, total);
                progress.Report(new InstallProgress(0.06 + 0.82 * frac, $"正在解压 {processed:N0} / {total:N0} 个文件…"));
            }
        }
        log($"  ✓ 已解压 {processed:N0} 个条目");
    }

    private static void WriteSettings(string launcherData, string tag)
    {
        string path = Path.Combine(launcherData, "settings.json");
        JsonObject obj;
        try
        {
            if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject existing)
                obj = existing;
            else
                obj = new JsonObject();
        }
        catch
        {
            // Keep a copy of an unreadable settings file instead of silently overwriting it.
            try { File.Copy(path, path + ".bak", overwrite: true); } catch { }
            obj = new JsonObject();
        }

        obj["selected"] = tag;
        obj["following"] = tag;
        // These three fields have no serde default in the launcher's Settings struct; a settings
        // file missing any of them is rejected and reset to defaults.
        if (!obj.ContainsKey("server_dir")) obj["server_dir"] = null;
        if (!obj.ContainsKey("minecraft_dir") || obj["minecraft_dir"] is null)
        {
            string mc = Path.Combine(AppDataDir, ".minecraft");
            obj["minecraft_dir"] = Directory.Exists(mc) ? mc : null;
        }

        WriteJsonAtomic(path, obj);
    }

    private static void WriteLocation(string launcherData, string gameDir)
    {
        string dir = Path.GetDirectoryName(LocationFilePath)!;
        Directory.CreateDirectory(dir);
        var roots = new JsonObject
        {
            ["launcher"] = launcherData,
            ["game"] = gameDir,
            ["build"] = launcherData,
        };
        var obj = new JsonObject
        {
            ["version"] = 1,
            ["roots"] = roots,
        };
        WriteJsonAtomic(LocationFilePath, obj);
    }

    private static void WriteJsonAtomic(string path, JsonNode node)
    {
        string tmp = path + ".tmp-" + Guid.NewGuid().ToString("N")[..6];
        var options = new JsonSerializerOptions { WriteIndented = true };
        File.WriteAllText(tmp, node.ToJsonString(options), new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }

    private static void DeleteDirectoryWithRetry(string dir)
    {
        Exception? last = null;
        for (int i = 0; i < 4; i++)
        {
            try
            {
                Directory.Delete(dir, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                last = ex;
                Thread.Sleep(250);
            }
        }
        throw new IOException($"无法删除旧版本目录（请先关闭正在运行的 Horizon 游戏）：{last?.Message}", last);
    }

    private static void CreateShortcut(string lnkPath, string targetPath, string workingDir)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) throw new InvalidOperationException("WScript.Shell 不可用");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic lnk = shell.CreateShortcut(lnkPath);
            lnk.TargetPath = targetPath;
            lnk.WorkingDirectory = workingDir;
            lnk.IconLocation = targetPath + ",0";
            lnk.Description = "Horizon Launcher";
            lnk.Save();
            Marshal.FinalReleaseComObject(lnk);
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }
}
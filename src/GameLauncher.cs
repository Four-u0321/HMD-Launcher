using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace HMDLauncher;

internal sealed class GameNotFoundException : Exception
{
    public GameNotFoundException(string message) : base(message) { }
}

internal sealed record GameInstall(string VersionTag, string VersionDir, string ClientExe, string ResourcesDir, string GameDir, string McVersion);

internal sealed class LaunchedGame : IAsyncDisposable
{
    public Process Process { get; }
    public string AccountName { get; }
    public string AccountKind { get; }
    public int? MemoryLimitMb { get; }
    public event Action<string>? Output;
    public event Action<int>? Exited;
    private readonly LittleSkinBridge? _bridge;
    private readonly string? _sessionFile;
    private readonly IntPtr _job;
    private int _exitRaised;

    internal LaunchedGame(Process process, string accountName, string accountKind, int? memoryLimitMb, LittleSkinBridge? bridge, string? sessionFile, IntPtr job)
    {
        Process = process;
        AccountName = accountName;
        AccountKind = accountKind;
        MemoryLimitMb = memoryLimitMb;
        _bridge = bridge;
        _sessionFile = sessionFile;
        _job = job;
        Process.OutputDataReceived += (_, e) => { if (e.Data is not null) Output?.Invoke(e.Data); };
        Process.ErrorDataReceived += (_, e) => { if (e.Data is not null) Output?.Invoke(e.Data); };
        Process.EnableRaisingEvents = true;
        Process.Exited += (_, _) =>
        {
            if (Interlocked.Exchange(ref _exitRaised, 1) != 0) return;
            int code = -1;
            try { code = Process.ExitCode; } catch { }
            Exited?.Invoke(code);
        };
    }

    public void BeginRead()
    {
        Process.BeginOutputReadLine();
        Process.BeginErrorReadLine();
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!Process.HasExited)
            {
                try { Process.Kill(entireProcessTree: true); } catch { }
                try { await Process.WaitForExitAsync().ConfigureAwait(false); } catch { }
            }
        }
        catch { }
        try { Process.Dispose(); } catch { }
        if (_bridge is not null) { try { await _bridge.DisposeAsync().ConfigureAwait(false); } catch { } }
        if (_job != IntPtr.Zero) { try { CloseHandle(_job); } catch { } }
        if (_sessionFile is not null) { try { File.Delete(_sessionFile); } catch { } }
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr hJob, int infoClass, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    internal static IntPtr ApplyMemoryLimit(Process process, int limitMb, Action<string>? log)
    {
        if (limitMb <= 0) return IntPtr.Zero;
        IntPtr job = IntPtr.Zero;
        try
        {
            job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
            ulong bytes = (ulong)limitMb * 1024UL * 1024UL;
            const uint JOB_OBJECT_LIMIT_PROCESS_MEMORY = 0x00000100;
            const uint JOB_OBJECT_LIMIT_JOB_MEMORY = 0x00000200;
            info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_PROCESS_MEMORY | JOB_OBJECT_LIMIT_JOB_MEMORY;
            info.ProcessMemoryLimit = new UIntPtr(bytes);
            info.JobMemoryLimit = new UIntPtr(bytes);
            uint size = (uint)Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
            if (!SetInformationJobObject(job, 9, ref info, size))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            if (!AssignProcessToJobObject(job, process.Handle))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            log?.Invoke($"已为游戏进程设置内存上限：{limitMb} MB");
            return job;
        }
        catch (Exception ex)
        {
            log?.Invoke($"! 内存上限设置失败（游戏仍会启动）：{ex.Message}");
            if (job != IntPtr.Zero) { try { CloseHandle(job); } catch { } }
            return IntPtr.Zero;
        }
    }
}

internal static class GameLocator
{
    public static GameInstall Locate(string gameDir, Action<string>? log = null)
    {
        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
            throw new GameNotFoundException("找不到游戏目录，请先在「设置」中选择正确的 Horizon 游戏目录（通常是 F:\\rustmc\\game）");

        var versionRoots = new List<string>();
        void AddRoot(string? root)
        {
            if (string.IsNullOrWhiteSpace(root)) return;
            try
            {
                string full = Path.GetFullPath(root);
                if (Directory.Exists(full) && !versionRoots.Contains(full, StringComparer.OrdinalIgnoreCase))
                    versionRoots.Add(full);
            }
            catch { }
        }

        try
        {
            string fullGame = Path.GetFullPath(gameDir);
            string? parent = Directory.GetParent(fullGame)?.FullName;
            if (parent is not null)
            {
                AddRoot(Path.Combine(parent, "launcher", "versions"));
                AddRoot(Path.Combine(parent, "versions"));
            }
            AddRoot(Path.Combine(fullGame, "versions"));
        }
        catch { }
        AddRoot(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "horizon-launcher", "versions"));
        try
        {
            string? existing = Installer.ExistingLauncherRoot();
            if (!string.IsNullOrWhiteSpace(existing)) AddRoot(Path.Combine(existing, "versions"));
        }
        catch { }
        AddRoot(@"F:\rustmc\launcher\versions");

        var candidates = new List<(DateTime Time, string Dir)>();
        foreach (var root in versionRoots)
        {
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(root))
                {
                    if (dir.Contains(".staging-", StringComparison.OrdinalIgnoreCase)) continue;
                    if (File.Exists(Path.Combine(dir, "horizon-client.exe")))
                        candidates.Add((Directory.GetLastWriteTimeUtc(dir), dir));
                }
            }
            catch { }
        }
        if (candidates.Count == 0)
            throw new GameNotFoundException("未找到 Horizon 游戏本体（horizon-client.exe）。请先在「下载安装」页安装游戏，或运行一次官方 Horizon 启动器完成资源准备。");

        Exception? last = null;
        foreach (var (_, dir) in candidates.OrderByDescending(c => c.Time))
        {
            try
            {
                var install = FromVersionDir(dir, gameDir);
                log?.Invoke($"已定位游戏版本：{install.VersionTag} · Minecraft {install.McVersion}");
                return install;
            }
            catch (Exception ex) { last = ex; }
        }
        throw new GameNotFoundException("找到了游戏本体，但没有找到已准备好的游戏资源（.local\\horizon-client）。请先运行一次官方 Horizon 启动器并点击「构建并游玩」，让它从你的正版 Minecraft 准备资源。"
            + (last is not null ? " 详情：" + last.Message : ""));
    }

    private static GameInstall FromVersionDir(string versionDir, string gameDir)
    {
        string exe = Path.Combine(versionDir, "horizon-client.exe");
        string resourcesRoot = Path.Combine(versionDir, ".local", "horizon-client");
        if (!Directory.Exists(resourcesRoot))
            throw new GameNotFoundException("版本目录缺少 .local\\horizon-client 资源目录");

        string mcVersion = "";
        try
        {
            string lockFile = Path.Combine(versionDir, "research-lock.json");
            if (File.Exists(lockFile))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(lockFile));
                if (doc.RootElement.TryGetProperty("minecraft", out var mc) &&
                    mc.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String)
                    mcVersion = v.GetString() ?? "";
            }
        }
        catch { }
        if (mcVersion.Length == 0)
        {
            // Prefer a subfolder that contains the prepared resource index.
            var sub = Directory.EnumerateDirectories(resourcesRoot)
                .Where(d => File.Exists(Path.Combine(d, "asset-index.json")))
                .OrderByDescending(d => Directory.GetLastWriteTimeUtc(d))
                .FirstOrDefault();
            if (sub is null) throw new GameNotFoundException("找不到已准备好的资源文件夹（asset-index.json）");
            mcVersion = Path.GetFileName(sub);
        }
        string resDir = Path.Combine(resourcesRoot, mcVersion);
        if (!Directory.Exists(resDir) || !File.Exists(Path.Combine(resDir, "asset-index.json")))
            throw new GameNotFoundException($"资源目录 {resDir} 未准备完成");

        string tag = Path.GetFileName(versionDir.TrimEnd('\\', '/'));
        return new GameInstall(tag, versionDir, exe, resDir, Path.GetFullPath(gameDir), mcVersion);
    }
}

internal static class GameLauncher
{
    public static async Task<LaunchedGame> LaunchAsync(
        AppSettings settings,
        Account account,
        string? server,
        Action<string> log,
        CancellationToken ct = default)
    {
        if (account.Kind == AccountKind.Official)
            return await LaunchOfficialAsync(settings, account, server, log, ct).ConfigureAwait(false);

        if (account.Kind == AccountKind.Offline && !OfflineUuid.ValidName(account.Name))
            throw new InvalidOperationException("离线账户名不合法（1-16 位，仅字母、数字、下划线）");

        var install = GameLocator.Locate(settings.GameDir, log);
        var psi = new ProcessStartInfo
        {
            FileName = install.ClientExe,
            WorkingDirectory = install.GameDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = false,
            WindowStyle = ProcessWindowStyle.Normal,
        };
        psi.ArgumentList.Add("--resources");
        psi.ArgumentList.Add(install.ResourcesDir);
        psi.ArgumentList.Add("--game-dir");
        psi.ArgumentList.Add(install.GameDir);
        psi.ArgumentList.Add("--home");
        psi.ArgumentList.Add(install.GameDir);

        psi.Environment["HORIZON_HOME"] = install.GameDir;
        psi.Environment.Remove("HORIZON_API_DISCOVERY");
        psi.Environment.Remove("HORIZON_SESSION_FILE");
        psi.Environment.Remove("HORIZON_ACCOUNT_SESSIONS");
        psi.Environment.Remove("HORIZON_OFFLINE_SKIN");
        psi.Environment.Remove("HORIZON_OFFLINE_SKIN_MODEL");
        psi.Environment.Remove("HORIZON_OFFLINE_CAPE");
        psi.Environment.Remove("MC_DEBUG_DEFAULT_SKIN_OVERRIDE");
        if (File.Exists(account.SkinPath))
        {
            psi.Environment["HORIZON_OFFLINE_SKIN"] = account.SkinPath!;
            psi.Environment["HORIZON_OFFLINE_SKIN_MODEL"] = account.Slim ? "slim" : "classic";
        }
        if (File.Exists(account.CapePath))
            psi.Environment["HORIZON_OFFLINE_CAPE"] = account.CapePath!;

        LittleSkinBridge? bridge = null;
        string? sessionFile = null;

        if (account.Kind == AccountKind.Offline)
        {
            psi.ArgumentList.Add("--name");
            psi.ArgumentList.Add(account.Name);
            log($"离线账户：{account.Name} · UUID {account.UuidDashed}");
        }
        else
        {
            if (string.IsNullOrWhiteSpace(account.AccessToken))
                throw new InvalidOperationException("第三方账户令牌缺失，请在「账户」页重新登录");
            try
            {
                bool refreshed = await YggdrasilClient.RefreshAsync(account, ct).ConfigureAwait(false);
                log(refreshed ? "已刷新 LittleSkin 令牌" : "令牌刷新失败，将尝试使用本地缓存继续");
            }
            catch (Exception ex) { log($"令牌刷新提示：{ex.Message}"); }

            string temp = Path.Combine(Path.GetTempPath(), $"hmd-session-{Guid.NewGuid():N}.json");
            var payload = new
            {
                name = account.Name,
                uuid = account.UuidDashed,
                access_token = account.AccessToken,
                user_type = "msa",
            };
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(payload), new UTF8Encoding(false), ct).ConfigureAwait(false);
            sessionFile = temp;
            psi.ArgumentList.Add("--session-file");
            psi.ArgumentList.Add(temp);

            bridge = new LittleSkinBridge(account.AuthServer ?? YggdrasilClient.DefaultServer, log);
            psi.Environment["HORIZON_API_DISCOVERY"] = bridge.BaseUrl + "/discovery";
            log($"第三方账户：{account.Name} · UUID {account.UuidDashed} · {account.AuthServer}");
        }

        if (!string.IsNullOrWhiteSpace(server))
        {
            psi.ArgumentList.Add("--server");
            psi.ArgumentList.Add(server.Trim());
            log($"直连服务器：{server.Trim()}");
        }

        log($"启动 {Path.GetFileName(install.ClientExe)} · 版本 {install.VersionTag}");
        Process? process;
        try
        {
            process = Process.Start(psi);
        }
        catch
        {
            if (bridge is not null) await bridge.DisposeAsync().ConfigureAwait(false);
            if (sessionFile is not null) try { File.Delete(sessionFile); } catch { }
            throw;
        }
        if (process is null)
        {
            if (bridge is not null) await bridge.DisposeAsync().ConfigureAwait(false);
            if (sessionFile is not null) try { File.Delete(sessionFile); } catch { }
            throw new InvalidOperationException("游戏进程没有成功创建");
        }

        IntPtr job = LaunchedGame.ApplyMemoryLimit(process, settings.MemoryLimitMb, log);
        var launched = new LaunchedGame(process, account.Name, account.KindLabel,
            settings.MemoryLimitMb > 0 ? settings.MemoryLimitMb : null, bridge, sessionFile, job);
        launched.BeginRead();
        log($"游戏已启动 · PID {process.Id}");
        return launched;
    }

    /// <summary>
    /// 正版账户：不改动任何正版认证逻辑，直接调用官方启动器的命令行入口
    /// `horizon-launcher.exe play [--server 地址]`。官方启动器会完成 Microsoft 登录状态、
    /// 正版拥有情况检查、UUID/皮肤与在线服会话，再启动 horizon-client.exe。
    /// </summary>
    private static async Task<LaunchedGame> LaunchOfficialAsync(
        AppSettings settings,
        Account account,
        string? server,
        Action<string> log,
        CancellationToken ct = default)
    {
        string? exe = OfficialLauncherLocator.Find(settings);
        if (exe is null)
            throw new GameNotFoundException(
                "未找到 Horizon 官方启动器（horizon-launcher.exe）。请先在「账户」页点击「正版登录（官方启动器）」并打开官方启动器完成 Microsoft 登录，或在「下载安装」页重新安装官方启动器。");

        var psi = new ProcessStartInfo
        {
            FileName = exe,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? Environment.CurrentDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        psi.ArgumentList.Add("play");
        if (!string.IsNullOrWhiteSpace(server))
        {
            psi.ArgumentList.Add("--server");
            psi.ArgumentList.Add(server.Trim());
        }

        // 避免 HMD 给离线/第三方账户准备的环境变量影响官方启动器；正版会话完全由官方启动器管理。
        foreach (var key in new[]
                 {
                     "HORIZON_API_DISCOVERY", "HORIZON_SESSION_FILE", "HORIZON_ACCOUNT_SESSIONS",
                     "HORIZON_OFFLINE_SKIN", "HORIZON_OFFLINE_SKIN_MODEL", "HORIZON_OFFLINE_CAPE",
                     "MC_DEBUG_DEFAULT_SKIN_OVERRIDE",
                 })
            psi.Environment.Remove(key);

        log("正版账户：调用 Horizon 官方启动器完成 Microsoft 登录校验并启动游戏（HMD 不读取、不保存令牌）");
        log("官方启动器：" + exe);
        log("命令：horizon-launcher.exe play" + (string.IsNullOrWhiteSpace(server) ? "" : " --server " + server.Trim()));
        if (!string.IsNullOrWhiteSpace(server)) log("直连服务器：" + server.Trim());

        Process? process;
        try
        {
            process = Process.Start(psi);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("无法启动 Horizon 官方启动器：" + ex.Message, ex);
        }
        if (process is null)
            throw new InvalidOperationException("官方启动器进程没有成功创建");

        IntPtr job = LaunchedGame.ApplyMemoryLimit(process, settings.MemoryLimitMb, log);
        if (job != IntPtr.Zero)
            log("正版模式提示：内存上限同时作用于官方启动器 CLI 进程及其启动的游戏进程（子进程继承作业对象）。");

        var launched = new LaunchedGame(process, account.Name, account.KindLabel,
            settings.MemoryLimitMb > 0 ? settings.MemoryLimitMb : null, null, null, job);
        launched.BeginRead();
        log($"官方启动器已启动 · PID {process.Id} · 等待官方启动器拉起游戏");
        await Task.CompletedTask.ConfigureAwait(false);
        return launched;
    }
}

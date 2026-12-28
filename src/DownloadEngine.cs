using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace HMDLauncher;

internal sealed record TransferProgress(long BytesReceived, long? TotalBytes, double BytesPerSecond);

internal sealed class DownloadFailedException : Exception
{
    public DownloadFailedException(string message, Exception? inner = null) : base(message, inner) { }
}

internal sealed class ChecksumMismatchException : Exception
{
    public ChecksumMismatchException(string message) : base(message) { }
}

internal sealed class NightlyInfo
{
    public string Tag { get; init; } = "";
    public string Date { get; init; } = "";
    public string Sha7 { get; init; } = "";
    public string Commit { get; init; } = "";
    public string GameVersion { get; init; } = "";
    public string ZipSha256 { get; init; } = "";
    public long? ZipSize { get; init; }
}

internal sealed record DownloadSource(string Name, string? Prefix);

internal sealed record SourceTestResult(
    string Name,
    int SourceIndex,
    bool IsMirror,
    bool Success,
    long LatencyMs,
    double BytesPerSecond,
    long Bytes,
    string Error);

/// <summary>
/// Talks to the Horizon GitHub releases. The user's PC has GitHub domains redirected to 127.0.0.1
/// by a hosts tweak (Watt Toolkit / Steam++), so the direct source resolves GitHub host names over
/// DNS-over-HTTPS and connects to those addresses itself, letting TLS still validate the real host.
/// If that path is unreachable, it falls back to public GitHub mirrors. Every file is checked
/// against the SHA-256 from the release's SHA256SUMS before it is used.
/// </summary>
internal static class DownloadEngine
{
    public const string LauncherVersion = "0.2.139";
    public const string LauncherUrl = "https://github.com/horizon-rust/horizon/releases/download/launcher%400.2.139/horizon-launcher-windows-x64.zip";
    public const string LauncherSha256 = "aaccd786b2a12bd4568ca8ddb3e586b064c4321dd90599f43aa8a0bd11efbde6";
    public const long LauncherSize = 30_762_681;

    public const string NightlyBase = "https://github.com/horizon-rust/horizon/releases/download/nightly/";
    public const string NightlySdkUrl = NightlyBase + "sdk.json";
    public const string NightlySumsUrl = NightlyBase + "SHA256SUMS";
    public const string NightlyGameUrl = NightlyBase + "horizon-windows-x64.zip";

    private static readonly DownloadSource[] Sources =
    {
        new("GitHub 官方直连", null),
        new("国内镜像 gh-proxy.com", "https://gh-proxy.com/"),
        new("国内镜像 ghproxy.net", "https://ghproxy.net/"),
        new("国内镜像 gh.bravetimes.cn", "https://gh.bravetimes.cn/"),
        new("国内镜像 v4.gh-proxy.org", "https://v4.gh-proxy.org/"),
    };

    private static HttpClient? _direct;
    private static HttpClient? _plain;
    private static readonly object ClientLock = new();

    private static HttpClient DirectClient
    {
        get
        {
            lock (ClientLock)
            {
                return _direct ??= CreateClient(bypassHostsWithDoh: true);
            }
        }
    }

    private static HttpClient PlainClient
    {
        get
        {
            lock (ClientLock)
            {
                return _plain ??= CreateClient(bypassHostsWithDoh: false);
            }
        }
    }

    private static HttpClient CreateClient(bool bypassHostsWithDoh)
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(bypassHostsWithDoh ? 9 : 15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = DecompressionMethods.None,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 16,
            UseProxy = false,
            SslOptions = NetCompat.SslOptions(),
        };
        if (bypassHostsWithDoh)
        {
            handler.ConnectCallback = async (ctx, ct) =>
            {
                var host = ctx.DnsEndPoint.Host;
                var port = ctx.DnsEndPoint.Port;
                IPAddress[] addresses;
                if (IsGitHubHost(host))
                    addresses = await GitHubDoh.ResolveAsync(host, ct).ConfigureAwait(false);
                else
                    addresses = await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);

                Exception? last = null;
                foreach (var addr in addresses.Take(3))
                {
                    var socket = new Socket(addr.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try
                    {
                        await socket.ConnectAsync(new IPEndPoint(addr, port), ct).ConfigureAwait(false);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch (Exception ex)
                    {
                        last = ex;
                        socket.Dispose();
                        if (ct.IsCancellationRequested) break;
                    }
                }
                throw new IOException($"无法连接 {host}（{last?.Message ?? "没有可用地址"}）", last);
            };
        }
        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    private static bool IsGitHubHost(string host) =>
        host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".github.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith("githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith("githubassets.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith("github.io", StringComparison.OrdinalIgnoreCase);

    /// <summary>Index into <see cref="Sources"/> (1..4) of the domestic mirror to try first.</summary>
    public static int PreferredMirrorIndex { get; set; } = 1;

    public static int MirrorCount => Sources.Length - 1;

    public static string PreferredMirrorName
    {
        get
        {
            int pref = PreferredMirrorIndex is >= 1 and <= 4 ? PreferredMirrorIndex : 1;
            return Sources[pref].Name.Replace("国内镜像 ", "");
        }
    }

    /// <summary>Domestic mirrors ordered with the preferred (fastest measured) one first.</summary>
    private static DownloadSource[] MirrorSources()
    {
        int pref = PreferredMirrorIndex is >= 1 and <= 4 ? PreferredMirrorIndex : 1;
        var list = new List<DownloadSource>(Sources.Length - 1) { Sources[pref] };
        for (int i = 1; i < Sources.Length; i++)
        {
            if (i != pref) list.Add(Sources[i]);
        }
        return list.ToArray();
    }

    /// <summary>Returns the sources to try, in the order chosen by the UI's line selector.</summary>
    private static DownloadSource[] OrderedSources(int mode)
    {
        // 0: 官方直连优先（失败回退国内镜像）, 1: 国内镜像优先（失败回退官方直连）, 2..5: 只用某一个源
        var mirrors = MirrorSources();
        return mode switch
        {
            0 => new[] { Sources[0] }.Concat(mirrors).ToArray(),
            1 => mirrors.Concat(new[] { Sources[0] }).ToArray(),
            2 => new[] { Sources[0] },
            3 => new[] { Sources[1] },
            4 => new[] { Sources[3] },
            5 => new[] { Sources[2] },
            6 => new[] { Sources[4] },
            _ => new[] { Sources[0] }.Concat(mirrors).ToArray(),
        };
    }

    /// <summary>
    /// Measures every line (official direct + all domestic mirrors) in parallel by requesting
    /// sdk.json (~25 KB). Latency is time-to-first-byte, speed is average over the probe download.
    /// </summary>
    public static async Task<SourceTestResult[]> TestSourcesAsync(Action<string> log, CancellationToken ct)
    {
        log("开始测试各下载线路（请求 sdk.json 约 25 KB，最长等待 15 秒）…");
        var tasks = new Task<SourceTestResult>[Sources.Length];
        for (int i = 0; i < Sources.Length; i++)
            tasks[i] = TestOneAsync(Sources[i], i, NightlySdkUrl, ct);
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return results;
    }

    private static async Task<SourceTestResult> TestOneAsync(DownloadSource source, int index, string officialUrl, CancellationToken ct)
    {
        bool isMirror = index > 0;
        var sw = Stopwatch.StartNew();
        long firstByteMs = 0;
        long total = 0;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var req = BuildRequest(SourceUrl(source, officialUrl));
            req.Headers.TryAddWithoutValidation("Cache-Control", "no-cache");
            using var resp = await ClientFor(source).SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return new SourceTestResult(source.Name, index, isMirror, false, sw.ElapsedMilliseconds, 0, 0, $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}".Trim());
            await using var stream = await resp.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            var buffer = new byte[8192];
            while (total < 64 * 1024)
            {
                int n = await stream.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
                if (n <= 0) break;
                if (firstByteMs == 0) firstByteMs = sw.ElapsedMilliseconds;
                total += n;
            }
            sw.Stop();
            if (total == 0)
                return new SourceTestResult(source.Name, index, isMirror, false, sw.ElapsedMilliseconds, 0, 0, "没有收到数据");
            if (firstByteMs == 0) firstByteMs = sw.ElapsedMilliseconds;
            double sec = Math.Max(0.001, sw.Elapsed.TotalSeconds);
            return new SourceTestResult(source.Name, index, isMirror, true, firstByteMs, total / sec, total, "");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new SourceTestResult(source.Name, index, isMirror, false, sw.ElapsedMilliseconds, 0, 0, "已取消");
        }
        catch (OperationCanceledException)
        {
            return new SourceTestResult(source.Name, index, isMirror, false, sw.ElapsedMilliseconds, 0, 0, "超时（15 秒）");
        }
        catch (Exception ex)
        {
            return new SourceTestResult(source.Name, index, isMirror, false, sw.ElapsedMilliseconds, 0, 0, ShortError(ex));
        }
    }

    public static string FormatTestResult(SourceTestResult r)
    {
        if (!r.Success) return $"  ✗ {r.Name}：{r.Error}";
        string speed = r.BytesPerSecond >= 1024 * 1024
            ? $"{r.BytesPerSecond / (1024 * 1024):0.00} MB/s"
            : r.BytesPerSecond >= 1024
                ? $"{r.BytesPerSecond / 1024:0.0} KB/s"
                : $"{r.BytesPerSecond:0} B/s";
        return $"  ✓ {r.Name}：延迟 {r.LatencyMs} ms · 均速 {speed}（{FormatSize(r.Bytes)}）";
    }

    private static string SourceUrl(DownloadSource source, string officialUrl) =>
        source.Prefix is null ? officialUrl : source.Prefix + officialUrl;

    private static HttpClient ClientFor(DownloadSource source) =>
        source.Prefix is null ? DirectClient : PlainClient;

    private static HttpRequestMessage BuildRequest(string url)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", "HMDLauncher/1.0");
        req.Headers.TryAddWithoutValidation("Accept", "*/*");
        return req;
    }

    /// <summary>Downloads a small text file (sdk.json, SHA256SUMS) from the first source that answers.</summary>
    public static async Task<string> FetchTextAsync(string officialUrl, string what, Action<string> log, CancellationToken ct, int sourceMode = 0)
    {
        Exception? last = null;
        var sources = OrderedSources(sourceMode);
        foreach (var source in sources)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(25));
                using var req = BuildRequest(SourceUrl(source, officialUrl));
                using var resp = await ClientFor(source).SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                    throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");
                var text = await resp.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(text))
                    throw new IOException("返回内容为空");
                return text;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                last = ex;
                log($"  {source.Name} 读取{what}失败：{ShortError(ex)}");
            }
        }
        throw new DownloadFailedException($"无法获取{what}（所有源都失败）：{ShortError(last)}", last);
    }

    public static async Task<NightlyInfo> GetNightlyInfoAsync(Action<string> log, CancellationToken ct, int sourceMode = 0)
    {
        log("正在获取 Nightly 版本信息与 SHA-256 校验清单…");
        var sums = await FetchTextAsync(NightlySumsUrl, " SHA256SUMS ", log, ct, sourceMode).ConfigureAwait(false);
        var sdkText = await FetchTextAsync(NightlySdkUrl, " sdk.json ", log, ct, sourceMode).ConfigureAwait(false);

        var hashes = ParseSums(sums);
        if (!hashes.TryGetValue("horizon-windows-x64.zip", out var zipHash))
            throw new InvalidDataException("SHA256SUMS 中没有 horizon-windows-x64.zip 的校验值");
        if (hashes.TryGetValue("sdk.json", out var sdkHash))
        {
            var actual = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sdkText))).ToLowerInvariant();
            if (!string.Equals(actual, sdkHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("版本信息与校验清单不一致（Nightly 可能刚刚更新），请重试");
        }

        using var doc = JsonDocument.Parse(sdkText);
        var root = doc.RootElement;
        if (!root.TryGetProperty("build", out var build))
            throw new InvalidDataException("sdk.json 缺少 build 字段");
        var date = build.GetProperty("date").GetString() ?? "";
        var commit = build.GetProperty("commit").GetString() ?? "";
        var game = build.TryGetProperty("game", out var g) ? g.GetString() ?? "" : "";
        if (date.Length != 10 || commit.Length < 7)
            throw new InvalidDataException("sdk.json 的版本字段无法识别");
        var sha7 = commit[..7];
        return new NightlyInfo
        {
            Tag = $"nightly-{date}-{sha7}",
            Date = date,
            Sha7 = sha7,
            Commit = commit,
            GameVersion = game,
            ZipSha256 = zipHash.ToLowerInvariant(),
        };
    }

    private static Dictionary<string, string> ParseSums(string text)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            var hash = parts[0].Trim();
            var name = parts[1].TrimStart('*').Trim();
            if (hash.Length == 64) map[name] = hash;
        }
        return map;
    }

    /// <summary>Downloads a file, verifying its SHA-256, trying official direct then mirrors.</summary>
    public static async Task DownloadFileAsync(
        string officialUrl,
        string destPath,
        string? expectedSha256,
        long? expectedSize,
        IProgress<TransferProgress> progress,
        Action<string> log,
        CancellationToken ct,
        int sourceMode = 0)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destPath))!);
        Exception? last = null;
        var sources = OrderedSources(sourceMode);
        for (int i = 0; i < sources.Length; i++)
        {
            var source = sources[i];
            ct.ThrowIfCancellationRequested();
            log($"[{i + 1}/{sources.Length}] {source.Name} …");
            var part = destPath + ".part";
            try
            {
                TryDelete(part);
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);

                using var req = BuildRequest(SourceUrl(source, officialUrl));
                stall.CancelAfter(TimeSpan.FromSeconds(20));
                using var resp = await ClientFor(source).SendAsync(req, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                    throw new HttpRequestException($"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}");
                long? total = resp.Content.Headers.ContentLength ?? expectedSize;

                await using var input = await resp.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
                await using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16,
                                 FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    var buffer = new byte[1 << 16];
                    long received = 0;
                    long lastReportedBytes = 0;
                    long lastReportedTicks = Stopwatch.GetTimestamp();
                    double speed = 0;
                    progress.Report(new TransferProgress(0, total, 0));
                    while (true)
                    {
                        stall.CancelAfter(TimeSpan.FromSeconds(25));
                        int n = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), stall.Token).ConfigureAwait(false);
                        if (n <= 0) break;
                        await output.WriteAsync(buffer.AsMemory(0, n), stall.Token).ConfigureAwait(false);
                        received += n;
                        long now = Stopwatch.GetTimestamp();
                        double elapsed = (now - lastReportedTicks) / (double)Stopwatch.Frequency;
                        if (elapsed >= 0.12)
                        {
                            double inst = (received - lastReportedBytes) / elapsed;
                            speed = speed <= 0 ? inst : speed * 0.65 + inst * 0.35;
                            lastReportedBytes = received;
                            lastReportedTicks = now;
                            progress.Report(new TransferProgress(received, total, speed));
                        }
                    }
                    await output.FlushAsync(ct).ConfigureAwait(false);
                    progress.Report(new TransferProgress(received, total ?? received, speed));
                }

                long length = new FileInfo(part).Length;
                if (expectedSize.HasValue && length != expectedSize.Value)
                    throw new IOException($"文件大小不符（应为 {expectedSize.Value} 字节，实际 {length} 字节）");

                if (!string.IsNullOrEmpty(expectedSha256))
                {
                    log("下载完成，正在校验 SHA-256 …");
                    string actual;
                    await using (var fs = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan))
                    using (var sha = SHA256.Create())
                        actual = Convert.ToHexString(await sha.ComputeHashAsync(fs, ct).ConfigureAwait(false)).ToLowerInvariant();
                    if (!string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase))
                        throw new ChecksumMismatchException($"SHA-256 校验失败（期望 {expectedSha256[..12]}…，实际 {actual[..12]}…）");
                }

                File.Move(part, destPath, overwrite: true);
                log($"  ✓ {source.Name} 下载成功（{FormatSize(length)}）");
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                TryDelete(part);
                throw;
            }
            catch (Exception ex)
            {
                last = ex;
                TryDelete(part);
                log($"  ✗ {source.Name} 失败：{ShortError(ex)}");
            }
        }
        throw new DownloadFailedException($"所有下载源都失败了：{ShortError(last)}", last);
    }

    public static string ShortError(Exception? ex)
    {
        if (ex is null) return "未知错误";
        var msg = ex.Message.Replace("\r", " ").Replace("\n", " ").Trim();
        if (msg.Length > 160) msg = msg[..160] + "…";
        return msg;
    }

    public static string FormatSize(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024 * 1024):0.00} GB";
        if (bytes >= 1024L * 1024) return $"{bytes / (1024.0 * 1024):0.0} MB";
        if (bytes >= 1024) return $"{bytes / 1024.0:0} KB";
        return $"{bytes} B";
    }

    public static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}

/// <summary>DNS-over-HTTPS resolver used to reach GitHub when the hosts file points it at 127.0.0.1.</summary>
internal static class GitHubDoh
{
    private static readonly HttpClient DohClient = new(new SocketsHttpHandler
    {
        UseProxy = false,
        SslOptions = NetCompat.SslOptions(),
    })
    { Timeout = TimeSpan.FromSeconds(6) };
    private static readonly Dictionary<string, IPAddress[]> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static async Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(host, out var hit)) return hit;
        }

        await Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            lock (Cache)
            {
                if (Cache.TryGetValue(host, out var hit)) return hit;
            }

            var found = new List<IPAddress>();
            string[] endpoints =
            {
                $"https://dns.alidns.com/resolve?name={Uri.EscapeDataString(host)}&type=A",
                $"https://doh.pub/dns-query?name={Uri.EscapeDataString(host)}&type=A",
            };
            foreach (var endpoint in endpoints)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(6));
                    using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
                    req.Headers.TryAddWithoutValidation("accept", "application/dns-json");
                    using var resp = await DohClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode) continue;
                    var json = await resp.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(json);
                    if (!doc.RootElement.TryGetProperty("Answer", out var answers)) continue;
                    foreach (var ans in answers.EnumerateArray())
                    {
                        if (!ans.TryGetProperty("type", out var type) || type.GetInt32() != 1) continue;
                        if (!ans.TryGetProperty("data", out var data)) continue;
                        if (IPAddress.TryParse(data.GetString(), out var ip) &&
                            ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                            found.Add(ip);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    // try the next DoH endpoint
                }
                if (found.Count > 0) break;
            }

            if (found.Count == 0)
            {
                try
                {
                    var sys = await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
                    foreach (var ip in sys)
                        if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                            found.Add(ip);
                }
                catch
                {
                    // reported below
                }
            }

            if (found.Count == 0)
                throw new IOException($"DNS 解析失败：{host}");
            var distinct = found.Distinct().ToArray();
            lock (Cache) Cache[host] = distinct;
            return distinct;
        }
        finally
        {
            Gate.Release();
        }
    }
}
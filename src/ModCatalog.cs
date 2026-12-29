using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HMDLauncher;

internal sealed class ModVersionInfo
{
    public string Version { get; set; } = "";
    public string Published { get; set; } = "";
    public string Api { get; set; } = "";
    public string Game { get; set; } = "";
    public string FileName { get; set; } = "";
    public string FileUrl { get; set; } = "";
    public long FileSize { get; set; }
    public string FileSha256 { get; set; } = "";
}

internal sealed class ModProject
{
    public string Id { get; set; } = "";
    /// <summary>"mod"（内容 / WebAssembly Mod）或 "native-mod"（原生 Mod）。</summary>
    public string Kind { get; set; } = "";
    public string Name { get; set; } = "";
    public string Summary { get; set; } = "";
    public string[] Authors { get; set; } = Array.Empty<string>();
    public string[] Categories { get; set; } = Array.Empty<string>();
    public string[] Tags { get; set; } = Array.Empty<string>();
    public string License { get; set; } = "";
    public string Source { get; set; } = "";
    public long Downloads { get; set; }
    public List<ModVersionInfo> Versions { get; set; } = new();

    [JsonIgnore] public bool IsNative => string.Equals(Kind, "native-mod", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public string KindLabel => IsNative ? "原生 Mod" : "内容 Mod";
    [JsonIgnore]
    public string LatestPublished
    {
        get
        {
            string best = "";
            foreach (var v in Versions)
                if (string.CompareOrdinal(v.Published ?? "", best) > 0) best = v.Published ?? "";
            return best;
        }
    }

    public static bool SameGame(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public bool Supports(string gameVersion) => Versions.Any(v => SameGame(v.Game, gameVersion));

    public ModVersionInfo? PickDefaultVersion(string gameVersion)
    {
        var compatible = Versions.FirstOrDefault(v => SameGame(v.Game, gameVersion));
        return compatible ?? Versions.FirstOrDefault();
    }
}

internal sealed class ModCatalogSnapshot
{
    public DateTime FetchedAt { get; set; }
    public string Generated { get; set; } = "";
    public List<ModProject> Projects { get; set; } = new();
}

internal sealed class ModCatalogResult
{
    public ModCatalogSnapshot Snapshot { get; set; } = new();
    public bool FromCache { get; set; }
    public string? Warning { get; set; }
}

/// <summary>
/// Loads Horizon's official signed hmod registry (dl.playhorizon.dev). The registry points at a
/// content-addressed index.json; the whole index is downloaded once and cached locally. Individual
/// .hmod files then go through <see cref="DownloadEngine"/> (domestic mirrors + SHA-256 verify).
/// </summary>
internal static class ModCatalog
{
    private const string RegistryListUrl = "https://dl.playhorizon.dev/dist/registry.json";
    private const int CacheHours = 6;
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 10,
            UseProxy = false,
            SslOptions = NetCompat.SslOptions(),
        };
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "HMDLauncher/1.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json,*/*");
        return client;
    }

    private static string CachePath => Path.Combine(AppStore.CacheDir, "mod-index.json");

    public static async Task<ModCatalogResult> LoadAsync(bool force, IProgress<double>? progress, Action<string> log, CancellationToken ct)
    {
        ModCatalogSnapshot? cache = null;
        try
        {
            if (File.Exists(CachePath))
            {
                cache = await Task.Run(() =>
                {
                    try
                    {
                        using var fs = File.OpenRead(CachePath);
                        return JsonSerializer.Deserialize<ModCatalogSnapshot>(fs);
                    }
                    catch { return null; }
                }, ct).ConfigureAwait(false);
                if (cache is not null && cache.Projects.Count == 0) cache = null;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { cache = null; }

        if (!force && cache is not null && DateTime.UtcNow - cache.FetchedAt < TimeSpan.FromHours(CacheHours))
        {
            progress?.Report(1);
            return new ModCatalogResult { Snapshot = cache, FromCache = true };
        }

        try
        {
            log("正在读取 Horizon 官方 hmod 注册表信息…");
            progress?.Report(0.02);
            string listText = await GetTextAsync(RegistryListUrl, ct).ConfigureAwait(false);
            string indexUrl, expectedSha;
            long expectedSize;
            using (var envDoc = JsonDocument.Parse(listText))
            {
                var root = envDoc.RootElement;
                string payloadText;
                if (root.TryGetProperty("payload", out var payloadEl) && payloadEl.ValueKind == JsonValueKind.String)
                    payloadText = Encoding.UTF8.GetString(Convert.FromBase64String(payloadEl.GetString() ?? ""));
                else
                    payloadText = listText;
                using var payloadDoc = JsonDocument.Parse(payloadText);
                var p = payloadDoc.RootElement;
                if (!p.TryGetProperty("bases", out var bases) || bases.ValueKind != JsonValueKind.Array || bases.GetArrayLength() == 0)
                    throw new InvalidDataException("注册表信息缺少下载基址");
                string baseUrl = bases[0].GetString() ?? "";
                if (!p.TryGetProperty("index", out var indexEl))
                    throw new InvalidDataException("注册表信息缺少 index");
                expectedSha = (indexEl.GetProperty("sha256").GetString() ?? "").ToLowerInvariant();
                expectedSize = indexEl.GetProperty("size").GetInt64();
                if (expectedSha.Length != 64 || baseUrl.Length == 0)
                    throw new InvalidDataException("注册表信息格式无法识别");
                indexUrl = baseUrl.Replace("{tag}", "objects").Replace("{file}", expectedSha);
            }

            log("正在下载 hmod 目录索引（约 7 MB，仅首次或过期时下载）…");
            byte[] indexBytes = await DownloadBytesAsync(indexUrl, expectedSize, frac =>
            {
                progress?.Report(0.05 + 0.9 * frac);
            }, ct).ConfigureAwait(false);
            progress?.Report(0.96);

            string actualSha = Convert.ToHexString(SHA256.HashData(indexBytes)).ToLowerInvariant();
            if (!string.Equals(actualSha, expectedSha, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("hmod 目录索引校验失败（内容可能刚刚更新），请重试");

            var snapshot = await Task.Run(() => ParseIndex(indexBytes), ct).ConfigureAwait(false);
            snapshot.FetchedAt = DateTime.UtcNow;
            try
            {
                string tmp = CachePath + ".tmp-" + Guid.NewGuid().ToString("N")[..6];
                File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot));
                File.Move(tmp, CachePath, overwrite: true);
            }
            catch { /* 缓存写入失败不影响使用 */ }
            progress?.Report(1);
            return new ModCatalogResult { Snapshot = snapshot };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            if (cache is not null)
            {
                progress?.Report(1);
                return new ModCatalogResult
                {
                    Snapshot = cache,
                    FromCache = true,
                    Warning = $"在线更新失败（{DownloadEngine.ShortError(ex)}），已使用本地缓存（{cache.FetchedAt.ToLocalTime():MM-dd HH:mm}）",
                };
            }
            throw;
        }
    }

    private static ModCatalogSnapshot ParseIndex(byte[] bytes)
    {
        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        var snap = new ModCatalogSnapshot
        {
            Generated = root.TryGetProperty("generated", out var gen) && gen.ValueKind == JsonValueKind.String ? gen.GetString() ?? "" : "",
        };
        if (!root.TryGetProperty("projects", out var projects) || projects.ValueKind != JsonValueKind.Array)
            return snap;

        foreach (var p in projects.EnumerateArray())
        {
            string kind = GetStr(p, "kind");
            if (kind != "mod" && kind != "native-mod") continue;
            string id = GetStr(p, "id");
            if (id.Length == 0) continue;
            var proj = new ModProject
            {
                Id = id,
                Kind = kind,
                Name = GetStr(p, "name"),
                Summary = GetStr(p, "summary"),
                Authors = GetStrings(p, "authors"),
                Categories = GetStrings(p, "categories"),
                Tags = GetStrings(p, "tags"),
                License = GetStr(p, "license"),
                Source = GetStr(p, "source"),
                Downloads = GetLong(p, "downloads"),
            };
            if (proj.Name.Length == 0) proj.Name = proj.Id;

            if (p.TryGetProperty("versions", out var versions) && versions.ValueKind == JsonValueKind.Array)
            {
                foreach (var v in versions.EnumerateArray())
                {
                    if (!v.TryGetProperty("file", out var file) || file.ValueKind != JsonValueKind.Object) continue;
                    string url = GetStr(file, "url");
                    if (url.Length == 0) continue;
                    string sha = GetStr(file, "sha256").ToLowerInvariant();
                    var mv = new ModVersionInfo
                    {
                        Version = GetStr(v, "version"),
                        Published = GetStr(v, "published"),
                        Api = GetStr(v, "api"),
                        Game = GetStr(v, "game"),
                        FileName = GetStr(file, "name"),
                        FileUrl = url,
                        FileSize = GetLong(file, "size"),
                        FileSha256 = sha,
                    };
                    if (mv.Version.Length == 0) mv.Version = "?";
                    proj.Versions.Add(mv);
                }
                // 新版本在前；同一日期保持索引里的原顺序
                proj.Versions = proj.Versions
                    .Select((v, i) => (v, i))
                    .OrderByDescending(x => x.v.Published, StringComparer.Ordinal)
                    .ThenBy(x => x.i)
                    .Select(x => x.v)
                    .ToList();
            }
            snap.Projects.Add(proj);
        }
        snap.Projects = snap.Projects.OrderByDescending(p => p.Downloads).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return snap;
    }

    private static string GetStr(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object) return "";
        if (obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String) return el.GetString() ?? "";
        return "";
    }

    private static long GetLong(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object) return 0;
        if (obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out long v)) return v;
        return 0;
    }

    private static string[] GetStrings(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.Array)
            return Array.Empty<string>();
        var list = new List<string>();
        foreach (var i in el.EnumerateArray())
            if (i.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(i.GetString())) list.Add(i.GetString()!);
        return list.ToArray();
    }

    private static async Task<string> GetTextAsync(string url, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("Cache-Control", "no-cache");
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("连接超时（30 秒）");
        }
    }

    private static async Task<byte[]> DownloadBytesAsync(string url, long expectedSize, Action<double> onProgress, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("Cache-Control", "no-cache");
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                throw new HttpRequestException($"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}");
            long total = resp.Content.Headers.ContentLength ?? expectedSize;
            await using var input = await resp.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var ms = new MemoryStream(total > 0 && total < 64 * 1024 * 1024 ? (int)total : 1 << 20);
            var buffer = new byte[1 << 16];
            long received = 0;
            long lastReport = 0;
            while (true)
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(45));
                int n = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), timeout.Token).ConfigureAwait(false);
                if (n <= 0) break;
                ms.Write(buffer, 0, n);
                received += n;
                long now = Environment.TickCount64;
                if (total > 0 && now - lastReport >= 80)
                {
                    lastReport = now;
                    onProgress(Math.Clamp(received / (double)total, 0, 1));
                }
            }
            onProgress(1);
            if (expectedSize > 0 && received != expectedSize)
                throw new IOException($"目录索引大小不符（应为 {expectedSize} 字节，实际 {received} 字节）");
            return ms.ToArray();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("下载超时（45 秒）");
        }
    }
}

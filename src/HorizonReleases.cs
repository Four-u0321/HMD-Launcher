using System.Globalization;
using System.Text.Json;

namespace HMDLauncher;

internal sealed class HorizonReleaseItem
{
    public string Tag { get; set; } = "";
    /// <summary>"launcher"（Horizon 启动器）或 "game"（Horizon 游戏本体：Nightly / 早期 0.2.x）。</summary>
    public string Kind { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string ReleaseTitle { get; set; } = "";
    public string Version { get; set; } = "";
    public string PublishedIso { get; set; } = "";
    public string PublishedDate { get; set; } = "";
    public long PublishedTicks { get; set; }
    public string AssetName { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Url { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long Size { get; set; }

    [System.Text.Json.Serialization.JsonIgnore] public bool IsLauncher => Kind == "launcher";
    [System.Text.Json.Serialization.JsonIgnore] public string KindLabel => IsLauncher ? "启动器" : "游戏";
}

internal sealed class HorizonReleasesCache
{
    public DateTime FetchedAt { get; set; }
    public List<HorizonReleaseItem> Items { get; set; } = new();
}

internal sealed class HorizonReleasesResult
{
    public List<HorizonReleaseItem> Items { get; set; } = new();
    public bool FromCache { get; set; }
    public string? Warning { get; set; }
}

/// <summary>
/// Lists past Windows builds of Horizon (launcher versions and past game builds) from GitHub
/// Releases. Requests go through the same domestic mirrors as file downloads. Pages 1–3 cover
/// launcher 0.2.0 … latest, all recent nightly builds and the early 0.2.x game builds.
/// </summary>
internal static class HorizonReleases
{
    private const string ApiBase = "https://api.github.com/repos/horizon-rust/horizon/releases?per_page=100&page=";
    private const int MaxPages = 3;
    private const int CacheHours = 6;
    private static string CachePath => Path.Combine(AppStore.CacheDir, "horizon-releases.json");

    public static async Task<HorizonReleasesResult> LoadAsync(bool force, int sourceMode, Action<string> log, CancellationToken ct)
    {
        HorizonReleasesCache? cache = null;
        try
        {
            if (File.Exists(CachePath))
            {
                cache = await Task.Run(() =>
                {
                    try
                    {
                        using var fs = File.OpenRead(CachePath);
                        return JsonSerializer.Deserialize<HorizonReleasesCache>(fs);
                    }
                    catch { return null; }
                }, ct).ConfigureAwait(false);
                if (cache is not null && cache.Items.Count == 0) cache = null;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { cache = null; }

        if (!force && cache is not null && DateTime.UtcNow - cache.FetchedAt < TimeSpan.FromHours(CacheHours))
            return new HorizonReleasesResult { Items = cache.Items, FromCache = true };

        var items = new List<HorizonReleaseItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? warning = null;
        try
        {
            for (int page = 1; page <= MaxPages; page++)
            {
                ct.ThrowIfCancellationRequested();
                log($"正在通过国内镜像获取往期版本列表（第 {page}/{MaxPages} 页）…");
                string text;
                try
                {
                    text = await DownloadEngine.FetchTextAsync(ApiBase + page, $"往期版本列表（第 {page} 页）", _ => { }, ct, sourceMode).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    if (items.Count == 0) throw;
                    warning = $"后续版本页获取失败（{DownloadEngine.ShortError(ex)}），已显示最近获取的版本";
                    break;
                }

                int before = items.Count;
                bool hadMore = ParsePage(text, items, seen);
                if (!hadMore) break;
                if (items.Count == before && page == 1)
                    throw new InvalidDataException("GitHub Releases 没有返回可用的 Windows 版本");
            }

            if (cache is not null && warning is not null && cache.Items.Count > items.Count)
                return new HorizonReleasesResult { Items = cache.Items, FromCache = true, Warning = $"{warning}，已改用本地缓存" };

            if (warning is null)
            {
                try
                {
                    var fresh = new HorizonReleasesCache { FetchedAt = DateTime.UtcNow, Items = items };
                    string tmp = CachePath + ".tmp-" + Guid.NewGuid().ToString("N")[..6];
                    File.WriteAllText(tmp, JsonSerializer.Serialize(fresh));
                    File.Move(tmp, CachePath, overwrite: true);
                }
                catch { }
            }
            return new HorizonReleasesResult { Items = items, Warning = warning };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            if (cache is not null)
            {
                return new HorizonReleasesResult
                {
                    Items = cache.Items,
                    FromCache = true,
                    Warning = $"在线获取失败（{DownloadEngine.ShortError(ex)}），已使用本地缓存（{cache.FetchedAt.ToLocalTime():MM-dd HH:mm}）",
                };
            }
            throw;
        }
    }

    /// <summary>Parses one GitHub releases API page. Returns false when the page is empty.</summary>
    private static bool ParsePage(string text, List<HorizonReleaseItem> items, HashSet<string> seen)
    {
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Array)
        {
            string msg = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("message", out var m) ? m.GetString() ?? "未知错误" : "响应格式无法识别";
            throw new InvalidDataException("GitHub API：" + msg);
        }
        if (root.GetArrayLength() == 0) return false;

        foreach (var rel in root.EnumerateArray())
        {
            string tag = GetStr(rel, "tag_name");
            if (tag.Length == 0) continue;
            string kind;
            string assetWanted;
            if (tag.StartsWith("launcher@", StringComparison.OrdinalIgnoreCase))
            {
                kind = "launcher";
                assetWanted = "horizon-launcher-windows-x64.zip";
            }
            else if (tag.Equals("nightly", StringComparison.OrdinalIgnoreCase) || tag.StartsWith("nightly-", StringComparison.OrdinalIgnoreCase))
            {
                kind = "game";
                assetWanted = "horizon-windows-x64.zip";
            }
            else if (tag.StartsWith("v0.", StringComparison.OrdinalIgnoreCase))
            {
                kind = "game";
                assetWanted = "horizon-windows-x64.zip";
            }
            else continue;

            if (!rel.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) continue;
            JsonElement? picked = null;
            foreach (var a in assets.EnumerateArray())
            {
                if (string.Equals(GetStr(a, "name"), assetWanted, StringComparison.OrdinalIgnoreCase))
                {
                    picked = a;
                    break;
                }
            }
            if (picked is null) continue;
            string url = GetStr(picked.Value, "browser_download_url");
            if (url.Length == 0) continue;

            string releaseName = GetStr(rel, "name");
            string title = GetStr(rel, "html_url");
            string publishedIso = GetStr(rel, "published_at");
            DateTimeOffset.TryParse(publishedIso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var published);
            string localDate = published == default ? "" : published.ToLocalTime().ToString("yyyy-MM-dd");

            string display, version, fileStem;
            if (kind == "launcher")
            {
                version = tag["launcher@".Length..];
                display = $"Horizon 启动器 {version}";
                fileStem = $"horizon-launcher-{Slug(version)}-windows-x64.zip";
            }
            else if (tag.StartsWith("v0.", StringComparison.OrdinalIgnoreCase))
            {
                version = tag.TrimStart('v', 'V');
                display = $"Horizon {version}";
                fileStem = $"horizon-{Slug(tag)}-windows-x64.zip";
            }
            else
            {
                string cleanName = releaseName.StartsWith("Nightly", StringComparison.OrdinalIgnoreCase) ? releaseName : ("Nightly " + releaseName).Trim();
                version = cleanName;
                display = "Horizon " + cleanName;
                fileStem = $"horizon-{Slug(cleanName)}-windows-x64.zip";
            }

            string key = tag + "|" + assetWanted;
            if (!seen.Add(key)) continue;
            string digest = GetStr(picked.Value, "digest");
            if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) digest = digest["sha256:".Length..];
            else digest = "";

            items.Add(new HorizonReleaseItem
            {
                Tag = tag,
                Kind = kind,
                DisplayName = display,
                ReleaseTitle = releaseName.Length > 0 ? releaseName : display,
                Version = version,
                PublishedIso = publishedIso,
                PublishedDate = localDate,
                PublishedTicks = published == default ? 0 : published.UtcDateTime.Ticks,
                AssetName = assetWanted,
                FileName = fileStem,
                Url = url,
                Sha256 = digest.ToLowerInvariant(),
                Size = GetLong(picked.Value, "size"),
            });
        }

        if (items.Count > 0)
        {
            // 统一按发布时间倒序排列（同一批里按 tag 稳定排序，保证重复刷新顺序一致）
            var ordered = items.OrderByDescending(x => x.PublishedTicks).ThenBy(x => x.Tag, StringComparer.OrdinalIgnoreCase).ToList();
            items.Clear();
            items.AddRange(ordered);
        }
        return true;
    }

    private static string Slug(string value)
    {
        var sb = new System.Text.StringBuilder(value.Length);
        foreach (char c in value.Trim())
        {
            if (char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_') sb.Append(char.ToLowerInvariant(c));
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        return sb.ToString().Trim('-');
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
}

using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace HMDLauncher;

internal sealed class MojangProfileException : Exception
{
    public MojangProfileException(string message) : base(message) { }
}

internal sealed class MojangProfileResult
{
    public string Uuid { get; init; } = "";
    public string Name { get; init; } = "";
    public bool Slim { get; init; }
    public string? SkinPath { get; init; }
    public string? CapePath { get; init; }
}

/// <summary>
/// 通过 Mojang 公开档案接口按正版游戏名 / UUID 读取玩家皮肤与披风。
/// 只访问公开的 profile / session 接口，不使用也不保存 Microsoft 令牌。
/// </summary>
internal static class MojangProfileClient
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(12),
            PooledConnectionLifetime = TimeSpan.FromMinutes(3),
            AutomaticDecompression = DecompressionMethods.All,
            UseProxy = false,
            SslOptions = NetCompat.SslOptions(),
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "HMDLauncher/1.2.1 (HMD Launcher)");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
        return client;
    }

    public static async Task<MojangProfileResult> FetchAsync(string input, CancellationToken ct)
    {
        input = (input ?? "").Trim();
        if (input.Length == 0) throw new MojangProfileException("请输入正版账号 ID（Minecraft Java 版游戏名或 UUID）");

        string uuid;
        string lookupName = "";
        if (TryUuid(input, out string directUuid))
        {
            uuid = directUuid;
        }
        else
        {
            if (!OfflineUuid.ValidName(input))
                throw new MojangProfileException("正版账号 ID 不合法：请输入 1–16 位 Minecraft Java 版游戏名（字母、数字、下划线）或 32 位 UUID");
            (uuid, lookupName) = await LookupByNameAsync(input, ct).ConfigureAwait(false);
        }

        (string name, bool slim, string? skinUrl, string? capeUrl) = await FetchProfileAsync(uuid, ct).ConfigureAwait(false);
        if (name.Length == 0) name = lookupName;
        if (name.Length == 0) name = "Microsoft 正版账户";

        string? skinPath = null;
        string? capePath = null;
        if (!string.IsNullOrWhiteSpace(skinUrl))
        {
            skinPath = await DownloadTextureAsync(
                skinUrl!,
                Path.Combine(AppStore.SkinsDir, uuid + ".png"),
                isSkin: true, ct).ConfigureAwait(false);
        }
        if (!string.IsNullOrWhiteSpace(capeUrl))
        {
            capePath = await DownloadTextureAsync(
                capeUrl!,
                Path.Combine(AppStore.SkinsDir, uuid + "-cape.png"),
                isSkin: false, ct).ConfigureAwait(false);
        }

        return new MojangProfileResult
        {
            Uuid = uuid,
            Name = name,
            Slim = slim,
            SkinPath = skinPath,
            CapePath = capePath,
        };
    }

    private static bool TryUuid(string input, out string uuid)
    {
        string hex = new string(input.Where(Uri.IsHexDigit).ToArray()).ToLowerInvariant();
        bool dashed = input.Length == 36 && input.Count(c => c == '-') == 4;
        if (hex.Length == 32 && (input.Length == 32 || dashed))
        {
            uuid = hex;
            return true;
        }
        uuid = "";
        return false;
    }

    private static async Task<(string Uuid, string Name)> LookupByNameAsync(string name, CancellationToken ct)
    {
        string escaped = Uri.EscapeDataString(name);
        var endpoints = new[]
        {
            $"https://api.mojang.com/users/profiles/minecraft/{escaped}",
            $"https://api.minecraftservices.com/minecraft/profile/lookup/name/{escaped}",
        };
        Exception? lastError = null;
        foreach (string url in endpoints)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (resp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.NoContent)
                    throw new MojangProfileException($"找不到正版账号 ID「{name}」，请确认是 Minecraft Java 版的游戏名（区分大小写）");
                if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                    throw new MojangProfileException("Mojang 接口请求过于频繁，请稍等片刻后再试");
                if (!resp.IsSuccessStatusCode)
                {
                    lastError = new MojangProfileException($"查询正版账号失败：HTTP {(int)resp.StatusCode}");
                    continue;
                }
                string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(body);
                string id = Str(doc.RootElement, "id");
                string foundName = Str(doc.RootElement, "name");
                if (!TryUuid(id, out string uuid))
                {
                    lastError = new MojangProfileException("Mojang 返回的账号 UUID 无效");
                    continue;
                }
                return (uuid, foundName.Length > 0 ? foundName : name);
            }
            catch (MojangProfileException) { throw; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }
        if (lastError is MojangProfileException m) throw m;
        if (lastError is TaskCanceledException or TimeoutException)
            throw new MojangProfileException("连接 Mojang 接口超时，请检查网络后重试");
        throw new MojangProfileException("查询正版账号失败：" + (lastError?.Message ?? "网络错误"));
    }

    private static async Task<(string Name, bool Slim, string? SkinUrl, string? CapeUrl)> FetchProfileAsync(
        string uuid, CancellationToken ct)
    {
        string url = $"https://sessionserver.mojang.com/session/minecraft/profile/{uuid}";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotFound)
                throw new MojangProfileException("找不到该正版账号的公开档案，请确认账号 ID / UUID 是否正确");
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                throw new MojangProfileException("Mojang 会话服务器请求过于频繁，请稍等片刻后再试");
            if (!resp.IsSuccessStatusCode)
                throw new MojangProfileException($"读取正版档案失败：HTTP {(int)resp.StatusCode}");
            string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            string name = Str(root, "name");
            bool slim = false;
            string? skinUrl = null;
            string? capeUrl = null;
            if (root.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in props.EnumerateArray())
                {
                    if (Str(p, "name") != "textures") continue;
                    string b64 = Str(p, "value");
                    if (b64.Length == 0) continue;
                    try
                    {
                        byte[] bytes = Convert.FromBase64String(b64);
                        using var tdoc = JsonDocument.Parse(bytes);
                        if (!tdoc.RootElement.TryGetProperty("textures", out var textures) ||
                            textures.ValueKind != JsonValueKind.Object) continue;
                        if (textures.TryGetProperty("SKIN", out var skin) && skin.ValueKind == JsonValueKind.Object)
                        {
                            skinUrl = Str(skin, "url");
                            if (skin.TryGetProperty("metadata", out var meta) && meta.ValueKind == JsonValueKind.Object)
                                slim = string.Equals(Str(meta, "model"), "slim", StringComparison.OrdinalIgnoreCase);
                        }
                        if (textures.TryGetProperty("CAPE", out var cape) && cape.ValueKind == JsonValueKind.Object)
                            capeUrl = Str(cape, "url");
                    }
                    catch { }
                }
            }
            return (name, slim, skinUrl, capeUrl);
        }
        catch (MojangProfileException) { throw; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (TaskCanceledException)
        {
            throw new MojangProfileException("读取正版档案超时，请检查网络后重试");
        }
        catch (JsonException)
        {
            throw new MojangProfileException("Mojang 返回的档案数据格式异常");
        }
        catch (Exception ex)
        {
            throw new MojangProfileException("读取正版档案失败：" + ex.Message);
        }
    }

    private static async Task<string?> DownloadTextureAsync(string url, string dest, bool isSkin, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return null;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            byte[] bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            if (bytes.Length == 0 || bytes.Length > 4 * 1024 * 1024) return null;
            // 直接解析 PNG IHDR 尺寸，避免依赖 GDI+ 解码器（更稳定，也能在受限环境中校验）。
            if (!TryPngSize(bytes, out int width, out int height)) return null;
            if (isSkin)
            {
                if (width != 64 || (height != 64 && height != 32)) return null;
            }
            else if (width != 64 || height != 32)
            {
                return null;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            string tmp = dest + ".tmp-" + Guid.NewGuid().ToString("N")[..6];
            await File.WriteAllBytesAsync(tmp, bytes, ct).ConfigureAwait(false);
            File.Move(tmp, dest, overwrite: true);
            return dest;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch
        {
            return null;
        }
    }

    private static bool TryPngSize(byte[] bytes, out int width, out int height)
    {
        width = height = 0;
        if (bytes.Length < 24) return false;
        if (bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47 ||
            bytes[4] != 0x0D || bytes[5] != 0x0A || bytes[6] != 0x1A || bytes[7] != 0x0A)
            return false;
        width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
        height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
        return width > 0 && height > 0;
    }

    private static string Str(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? ""
            : "";
}

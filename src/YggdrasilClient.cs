using System.Drawing;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace HMDLauncher;

internal sealed class YggdrasilException : Exception
{
    public YggdrasilException(string message) : base(message) { }
}

internal sealed class YggdrasilProfile
{
    public string Uuid { get; init; } = "";
    public string Name { get; init; } = "";
    public bool Slim { get; init; }
    public string? SkinUrl { get; init; }
    public string? CapeUrl { get; init; }
}

/// <summary>
/// Yggdrasil / authlib-injector compatible login (LittleSkin: https://littleskin.cn/api/yggdrasil).
/// Password is used for one authenticate request and never stored.
/// </summary>
internal static class YggdrasilClient
{
    public const string DefaultServer = "https://littleskin.cn/api/yggdrasil";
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
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "HMDLauncher/1.0 (HMD Launcher)");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
        return client;
    }

    public static string NormalizeServer(string? server)
    {
        server = (server ?? "").Trim().TrimEnd('/');
        if (server.Length == 0) return DefaultServer;
        if (!server.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !server.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            server = "https://" + server;
        if (!Uri.TryCreate(server, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new YggdrasilException("认证服务器地址不是有效的 http/https 地址");
        return server.TrimEnd('/');
    }

    public static async Task<Account> AuthenticateAsync(string server, string username, string password, CancellationToken ct)
    {
        server = NormalizeServer(server);
        if (string.IsNullOrWhiteSpace(username)) throw new YggdrasilException("请输入账号（邮箱或用户名）");
        if (string.IsNullOrEmpty(password)) throw new YggdrasilException("请输入密码");
        string clientToken = Guid.NewGuid().ToString("N");
        var payload = new
        {
            agent = new { name = "Minecraft", version = 1 },
            username = username.Trim(),
            password,
            clientToken,
            requestUser = true,
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, server + "/authserver/authenticate")
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };
        using var resp = await SendAsync(req, "登录", ct).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new YggdrasilException(MapError(resp.StatusCode, body, "登录失败"));

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        string accessToken = Str(root, "accessToken");
        if (accessToken.Length == 0) throw new YggdrasilException("认证服务器没有返回 accessToken");
        string returnedClient = Str(root, "clientToken");
        if (returnedClient.Length > 0) clientToken = returnedClient;

        string uuid = "";
        string name = "";
        if (root.TryGetProperty("selectedProfile", out var sp) && sp.ValueKind == JsonValueKind.Object)
        {
            uuid = Str(sp, "id");
            name = Str(sp, "name");
        }
        if (uuid.Length == 0 && root.TryGetProperty("availableProfiles", out var arr) && arr.ValueKind == JsonValueKind.Array && arr.GetArrayLength() > 0)
        {
            var first = arr[0];
            uuid = Str(first, "id");
            name = Str(first, "name");
        }
        if (uuid.Length == 0 || name.Length == 0)
            throw new YggdrasilException("该账号下没有可用的游戏角色，请先在皮肤站创建角色");
        if (!OfflineUuid.ValidName(name))
            throw new YggdrasilException($"角色名不合法：{name}");

        var account = new Account
        {
            Kind = AccountKind.Yggdrasil,
            Name = name,
            Uuid = NormalizeUuid(uuid),
            AuthServer = server,
            AccessToken = accessToken,
            ClientToken = clientToken,
            LoginName = username.Trim(),
            UpdatedAt = DateTime.Now,
        };
        await ApplyProfileAndTexturesAsync(account, ct).ConfigureAwait(false);
        return account;
    }

    /// <summary>Refreshes the stored token; returns false when the server refused it (login again needed).</summary>
    public static async Task<bool> RefreshAsync(Account account, CancellationToken ct)
    {
        if (account.Kind != AccountKind.Yggdrasil || string.IsNullOrWhiteSpace(account.AuthServer) ||
            string.IsNullOrWhiteSpace(account.AccessToken))
            return false;
        try
        {
            var payload = new
            {
                accessToken = account.AccessToken,
                clientToken = account.ClientToken,
                requestUser = true,
            };
            using var req = new HttpRequestMessage(HttpMethod.Post, account.AuthServer + "/authserver/refresh")
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
            };
            using var resp = await SendAsync(req, "刷新令牌", ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return false;
            string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            string token = Str(root, "accessToken");
            if (token.Length == 0) return false;
            account.AccessToken = token;
            string c = Str(root, "clientToken");
            if (c.Length > 0) account.ClientToken = c;
            await ApplyProfileAndTexturesAsync(account, ct).ConfigureAwait(false);
            account.UpdatedAt = DateTime.Now;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task ApplyProfileAndTexturesAsync(Account account, CancellationToken ct)
    {
        string server = NormalizeServer(account.AuthServer);
        string uuid = NormalizeUuid(account.Uuid);
        string url = $"{server}/sessionserver/session/minecraft/profile/{uuid}";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + account.AccessToken);
        HttpResponseMessage resp;
        try
        {
            resp = await SendAsync(req, "读取角色档案", ct).ConfigureAwait(false);
        }
        catch (YggdrasilException)
        {
            // Login already succeeded; profile/texture fetching is best effort.
            return;
        }
        using (resp)
        {
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            // Some Yggdrasil servers require different auth for the profile endpoint;
            // keep the authenticated account and try to download textures on next launch.
            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound ||
                (int)resp.StatusCode == 204)
                return;
            throw new YggdrasilException(MapError(resp.StatusCode, body, "读取角色档案失败"));
        }

        YggdrasilProfile profile;
        using (var doc = JsonDocument.Parse(body))
        {
            var root = doc.RootElement;
            string id = NormalizeUuid(Str(root, "id"));
            string name = Str(root, "name");
            if (id.Length == 0 || name.Length == 0)
                throw new YggdrasilException("角色档案缺少 UUID 或名称");
            if (id != uuid)
                throw new YggdrasilException("认证服务器返回的角色 UUID 不一致");
            if (name != account.Name)
                account.Name = name;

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
                        if (tdoc.RootElement.TryGetProperty("textures", out var textures) && textures.ValueKind == JsonValueKind.Object)
                        {
                            if (textures.TryGetProperty("SKIN", out var skin) && skin.ValueKind == JsonValueKind.Object)
                            {
                                skinUrl = Str(skin, "url");
                                if (skin.TryGetProperty("metadata", out var meta) && meta.ValueKind == JsonValueKind.Object)
                                    slim = string.Equals(Str(meta, "model"), "slim", StringComparison.OrdinalIgnoreCase);
                            }
                            if (textures.TryGetProperty("CAPE", out var cape) && cape.ValueKind == JsonValueKind.Object)
                                capeUrl = Str(cape, "url");
                        }
                    }
                    catch { }
                }
            }
            profile = new YggdrasilProfile
            {
                Uuid = uuid,
                Name = name,
                Slim = slim,
                SkinUrl = skinUrl,
                CapeUrl = capeUrl,
            };
        }

        account.Slim = profile.Slim;
        try
        {
            account.SkinPath = await DownloadTextureAsync(profile.SkinUrl, Path.Combine(AppStore.SkinsDir, uuid + ".png"), true, ct).ConfigureAwait(false)
                               ?? ExistingOrNull(account.SkinPath);
            account.CapePath = await DownloadTextureAsync(profile.CapeUrl, Path.Combine(AppStore.SkinsDir, uuid + "-cape.png"), false, ct).ConfigureAwait(false)
                               ?? ExistingOrNull(account.CapePath);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { /* keep whatever texture we already have */ }
        }
    }

    private static string? ExistingOrNull(string? path) =>
        !string.IsNullOrWhiteSpace(path) && File.Exists(path) ? path : null;

    private static async Task<string?> DownloadTextureAsync(string? url, string dest, bool isSkin, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return null;
        using var req = new HttpRequestMessage(HttpMethod.Get, uri);
        using var resp = await SendAsync(req, isSkin ? "下载皮肤" : "下载披风", ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) return null;
        byte[] bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        if (bytes.Length == 0 || bytes.Length > 4 * 1024 * 1024) return null;
        try
        {
            using var ms = new MemoryStream(bytes);
            using var img = Image.FromStream(ms);
            if (isSkin && img.Width == 64 && img.Height is 64 or 32)
            {
                // validate ok
            }
            else if (isSkin)
            {
                return null;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            string tmp = dest + ".tmp-" + Guid.NewGuid().ToString("N")[..6];
            await File.WriteAllBytesAsync(tmp, bytes, ct).ConfigureAwait(false);
            File.Move(tmp, dest, overwrite: true);
            return dest;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, string what, CancellationToken ct)
    {
        try
        {
            return await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            throw new YggdrasilException($"{what}超时，请检查网络或认证服务器地址");
        }
        catch (Exception ex)
        {
            throw new YggdrasilException($"{what}失败：{ex.Message}");
        }
    }

    private static string MapError(HttpStatusCode status, string body, string prefix)
    {
        string error = "";
        string message = "";
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            error = Str(root, "error");
            message = Str(root, "errorMessage");
        }
        catch { }
        string detail = !string.IsNullOrWhiteSpace(message) ? message : error;
        if (error.Equals("ForbiddenOperationException", StringComparison.OrdinalIgnoreCase) ||
            error.Equals("invalid_credentials", StringComparison.OrdinalIgnoreCase) ||
            detail.Contains("Invalid credentials", StringComparison.OrdinalIgnoreCase) ||
            detail.Contains("密码", StringComparison.Ordinal))
            return prefix + "：账号或密码错误";
        if (error.Equals("IllegalArgumentException", StringComparison.OrdinalIgnoreCase))
            return prefix + "：请求参数不合法" + (detail.Length > 0 ? "（" + detail + "）" : "");
        if ((int)status == 429) return prefix + "：请求过于频繁，请稍后再试";
        return prefix + $"：HTTP {(int)status}" + (detail.Length > 0 ? " · " + detail : "");
    }

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? ""
            : "";

    private static string NormalizeUuid(string uuid)
    {
        string hex = new string(uuid.Where(Uri.IsHexDigit).ToArray()).ToLowerInvariant();
        return hex.Length == 32 ? hex : uuid.ToLowerInvariant();
    }
}

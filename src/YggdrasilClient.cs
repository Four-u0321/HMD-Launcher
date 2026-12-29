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
        // LittleSkin 的 ALI 短地址：只填 littleskin.cn 时自动补全为 API 根地址。
        if ((uri.Host.Equals("littleskin.cn", StringComparison.OrdinalIgnoreCase) ||
             uri.Host.Equals("www.littleskin.cn", StringComparison.OrdinalIgnoreCase)) &&
            (uri.AbsolutePath == "/" || uri.AbsolutePath.Length == 0))
            return "https://littleskin.cn/api/yggdrasil";
        return server.TrimEnd('/');
    }

    public static async Task<Account> AuthenticateAsync(string server, string username, string password, CancellationToken ct)
    {
        server = NormalizeServer(server);
        username = (username ?? "").Trim();
        if (username.Length == 0) throw new YggdrasilException("请输入账号（邮箱或用户名）");
        if (string.IsNullOrEmpty(password)) throw new YggdrasilException("请输入密码");

        string clientToken = Guid.NewGuid().ToString("N");
        string usedName = username;
        AuthAttempt attempt = await RequestAuthenticateAsync(server, usedName, password, clientToken, ct).ConfigureAwait(false);
        // 邮箱账号大小写兼容：若服务端区分大小写导致失败，自动改用小写邮箱再试一次。
        if (!attempt.Success && attempt.Status == HttpStatusCode.Forbidden &&
            usedName.Contains('@') && usedName != usedName.ToLowerInvariant() && IsBadCredentialBody(attempt.Body))
        {
            string lower = usedName.ToLowerInvariant();
            AuthAttempt retry = await RequestAuthenticateAsync(server, lower, password, clientToken, ct).ConfigureAwait(false);
            if (retry.Success || !IsBadCredentialBody(retry.Body))
            {
                attempt = retry;
                usedName = lower;
            }
        }

        if (!attempt.Success)
        {
            LogAuthFailure(server, attempt);
            throw new YggdrasilException(MapError(attempt.Status, attempt.Body, "登录失败", attempt.RequestId));
        }

        using var doc = JsonDocument.Parse(attempt.Body);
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
            LoginName = usedName,
            UpdatedAt = DateTime.Now,
        };
        try
        {
            // 登录与令牌已经成功，皮肤/档案拉取失败不应阻止账户添加。
            await ApplyProfileAndTexturesAsync(account, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (YggdrasilException)
        {
            // 档案接口异常时保留已认证账户，下次启动可重试拉取材质。
        }
        return account;
    }

    private sealed class AuthAttempt
    {
        public bool Success { get; init; }
        public HttpStatusCode Status { get; init; }
        public string Body { get; init; } = "";
        public string RequestId { get; init; } = "";
    }

    private static async Task<AuthAttempt> RequestAuthenticateAsync(
        string server, string username, string password, string clientToken, CancellationToken ct)
    {
        var payload = new
        {
            agent = new { name = "Minecraft", version = 1 },
            username,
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
        string requestId = "";
        if (resp.Headers.TryGetValues("X-Yggdralt-Req-ID", out var values))
            requestId = values.FirstOrDefault() ?? "";
        return new AuthAttempt
        {
            Success = resp.IsSuccessStatusCode,
            Status = resp.StatusCode,
            Body = body,
            RequestId = requestId,
        };
    }

    private static (string Error, string Message) ParseError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            return (Str(root, "error"), Str(root, "errorMessage"));
        }
        catch
        {
            return ("", "");
        }
    }

    private static bool IsBadCredentialBody(string body)
    {
        var (error, message) = ParseError(body);
        string text = (error + " " + message).ToLowerInvariant();
        if (text.Contains("verify") || (text.Contains("验证") && text.Contains("邮箱")) ||
            text.Contains("banned") || text.Contains("封禁") ||
            text.Contains("frequent") || text.Contains("频繁") || text.Contains("throttle") ||
            text.Contains("不存在") || text.Contains("not found") || text.Contains("not-existed"))
            return false;
        return text.Contains("密码") || text.Contains("password") || text.Contains("credential") ||
               text.Contains("不匹配") || error.Equals("invalid_credentials", StringComparison.OrdinalIgnoreCase);
    }

    private static void LogAuthFailure(string server, AuthAttempt attempt)
    {
        try
        {
            string dir = Path.Combine(AppStore.DataDir, "logs");
            Directory.CreateDirectory(dir);
            string body = attempt.Body.Replace('\r', ' ').Replace('\n', ' ');
            if (body.Length > 800) body = body[..800];
            string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] POST {server}/authserver/authenticate -> HTTP {(int)attempt.Status}" +
                          (attempt.RequestId.Length > 0 ? $" · req={attempt.RequestId}" : "") +
                          " · " + body + Environment.NewLine;
            File.AppendAllText(Path.Combine(dir, "yggdrasil.log"), line);
        }
        catch { /* 日志写入失败不影响登录流程 */ }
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
        if (resp.StatusCode == HttpStatusCode.NoContent) return;
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            // Some Yggdrasil servers require different auth for the profile endpoint;
            // keep the authenticated account and try to download textures on next launch.
            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                return;
            throw new YggdrasilException(MapError(resp.StatusCode, body, "读取角色档案失败"));
        }
        if (string.IsNullOrWhiteSpace(body)) return;

        YggdrasilProfile profile;
        try
        {
        using var doc = JsonDocument.Parse(body);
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
        catch (JsonException)
        {
            // 档案 JSON 异常时保留已认证账户，不阻断登录。
            return;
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

    private static string MapError(HttpStatusCode status, string body, string prefix, string requestId = "")
    {
        var (error, message) = ParseError(body);
        string detail = !string.IsNullOrWhiteSpace(message) ? message : error;
        string lower = detail.ToLowerInvariant();
        string req = string.IsNullOrWhiteSpace(requestId) ? "" : $"（请求 ID：{requestId}）";
        bool forbidden = error.Equals("ForbiddenOperationException", StringComparison.OrdinalIgnoreCase) ||
                         error.Equals("invalid_credentials", StringComparison.OrdinalIgnoreCase) ||
                         (int)status == 403;

        if (forbidden)
        {
            // 注意：LittleSkin / Blessing Skin 的“邮箱未验证”“被封禁”“请求过频”同样返回
            // 403 ForbiddenOperationException，不能一律折叠成“账号或密码错误”。
            if ((lower.Contains("邮箱") && lower.Contains("验证")) || lower.Contains("unverified") ||
                lower.Contains("not verified") || lower.Contains("isn't verified") || lower.Contains("verify your email"))
                return prefix + "：LittleSkin 账号邮箱尚未验证，请先到 LittleSkin 网页完成邮箱验证" + req;
            if (lower.Contains("封禁") || lower.Contains("banned"))
                return prefix + "：账号已被 LittleSkin 封禁，请联系皮肤站管理员" + req;
            if (lower.Contains("频繁") || lower.Contains("frequent") || lower.Contains("too many") || lower.Contains("throttle"))
                return prefix + "：请求过于频繁，请等待几秒后重试" + req;
            if (IsBadCredentialBody(body))
                return prefix + "：账号或密码错误";
            if (lower.Contains("不存在") || lower.Contains("not found") || lower.Contains("not-existed"))
                return prefix + "：账号不存在，请检查是否使用在皮肤站注册的邮箱" + req;
            if (!string.IsNullOrWhiteSpace(detail))
                return prefix + "：" + detail + req;
            return prefix + "：HTTP 403" + req;
        }

        if ((int)status == 429) return prefix + "：请求过于频繁，请稍后再试" + req;
        if (error.Equals("IllegalArgumentException", StringComparison.OrdinalIgnoreCase))
            return prefix + "：请求参数不合法" + (detail.Length > 0 ? "（" + detail + "）" : "") + req;
        return prefix + $"：HTTP {(int)status}" + (detail.Length > 0 ? " · " + detail : "") + req;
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

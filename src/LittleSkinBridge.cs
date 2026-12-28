using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace HMDLauncher;

/// <summary>
/// Localhost-only bridge that speaks the Minecraft services discovery protocol the game expects
/// and forwards session-server calls (join / profile) to a Yggdrasil server such as LittleSkin.
/// This lets the unmodified Horizon client complete authlib-injector-compatible online-mode joins.
/// </summary>
internal sealed class LittleSkinBridge : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly string _authServer;
    private readonly Action<string>? _log;
    private readonly HttpClient _http;
    private readonly Task _acceptLoop;
    private readonly string _baseUrl;

    public string BaseUrl => _baseUrl;

    public LittleSkinBridge(string authServer, Action<string>? log = null)
    {
        _authServer = YggdrasilClient.NormalizeServer(authServer);
        _log = log;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start(8);
        int port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _baseUrl = $"http://127.0.0.1:{port}";
        _http = new HttpClient(new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            UseProxy = false,
            SslOptions = NetCompat.SslOptions(),
        })
        { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "HMDLauncher/1.0");
        _acceptLoop = Task.Run(AcceptLoopAsync);
        _log?.Invoke($"LittleSkin 本地认证桥已启动：{_baseUrl}");
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch { continue; }
            _ = Task.Run(() => HandleClientAsync(client));
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(25));
                var stream = client.GetStream();
                var (method, path, body) = await ReadRequestAsync(stream, timeout.Token).ConfigureAwait(false);
                var (status, contentType, payload) = await RouteAsync(method, path, body, timeout.Token).ConfigureAwait(false);
                await WriteResponseAsync(stream, status, contentType, payload, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                _log?.Invoke($"LittleSkin 桥请求失败：{ex.Message}");
            }
        }
    }

    private async Task<(int Status, string ContentType, byte[] Body)> RouteAsync(string method, string path, string body, CancellationToken ct)
    {
        string pathOnly = path.Split('?')[0];
        if (method == "GET" && pathOnly == "/discovery")
            return Json(200, BuildDiscovery());

        if (method == "GET" && pathOnly == "/publickeys")
            return Json(200, await FetchPublicKeysAsync(ct).ConfigureAwait(false));

        if (method == "GET" && pathOnly == "/attributes")
            return Json(200, "{\"privileges\":{\"multiplayerServer\":{\"enabled\":true},\"multiplayerRealms\":{\"enabled\":false},\"onlineChat\":{\"enabled\":true},\"telemetry\":{\"enabled\":false}},\"profanityFilterPreferences\":{\"enabled\":false}}");

        if (method == "GET" && pathOnly == "/blocklist")
            return Json(200, "{\"blockedProfiles\":[]}");

        if (method == "GET" && pathOnly == "/certificates")
            return Json(200, "{\"playerCertificateKeys\":[]}");

        if (method == "POST" && pathOnly == "/session/join")
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, _authServer + "/sessionserver/session/minecraft/join")
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json"),
                };
                req.Content.Headers.ContentType!.CharSet = "utf-8";
                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                string reply = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    _log?.Invoke("LittleSkin 会话验证：成功");
                    return (204, "application/json", Array.Empty<byte>());
                }
                _log?.Invoke($"LittleSkin 会话验证失败：HTTP {(int)resp.StatusCode}");
                return ((int)resp.StatusCode, "application/json", Encoding.UTF8.GetBytes(reply));
            }
            catch (Exception ex)
            {
                _log?.Invoke($"LittleSkin 会话验证请求失败：{ex.Message}");
                return Json(503, "{\"error\":\"Unavailable\",\"errorMessage\":\"LittleSkin session server unreachable\"}");
            }
        }

        if (method == "GET" && pathOnly.StartsWith("/session/profile/", StringComparison.Ordinal))
        {
            string id = pathOnly["/session/profile/".Length..];
            string query = path.Contains('?') ? path[path.IndexOf('?')..] : "";
            try
            {
                using var resp = await _http.GetAsync($"{_authServer}/sessionserver/session/minecraft/profile/{id}{query}", ct).ConfigureAwait(false);
                string reply = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                return ((int)resp.StatusCode, "application/json", Encoding.UTF8.GetBytes(reply));
            }
            catch
            {
                return Json(404, "{\"error\":\"NotFound\"}");
            }
        }

        if (method == "GET" && pathOnly.StartsWith("/profile/name/", StringComparison.Ordinal))
        {
            string name = Uri.UnescapeDataString(pathOnly["/profile/name/".Length..]);
            try
            {
                using var resp = await _http.GetAsync($"{_authServer}/api/users/profiles/minecraft/{Uri.EscapeDataString(name)}", ct).ConfigureAwait(false);
                string reply = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                    return ((int)resp.StatusCode, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(reply));
                return Json(204, "");
            }
            catch
            {
                return Json(204, "");
            }
        }

        if (method == "GET" && pathOnly == "/session/verify")
            return Json(204, "");

        if (method == "POST" && pathOnly == "/report")
            return Json(204, "");

        return Json(404, "{\"error\":\"NotFound\"}");
    }

    private string BuildDiscovery()
    {
        string b = _baseUrl;
        var doc = new
        {
            discovery = new
            {
                session = new
                {
                    endpoints = new
                    {
                        join = new { uri = b + "/session/join" },
                        verify = new { uri = b + "/session/verify" },
                        getProfileById = new { uri = b + "/session/profile/{profileId}" },
                    }
                },
                authentication = new
                {
                    endpoints = new
                    {
                        getPublicKeys = new { uri = b + "/publickeys" },
                    }
                },
                profiles = new
                {
                    endpoints = new
                    {
                        getByName = new { uri = b + "/profile/name/{name}" },
                        getTexture = new
                        {
                            validUris = new[]
                            {
                                "https://textures.minecraft.net/texture/{textureId}",
                                "http://textures.minecraft.net/texture/{textureId}",
                                "https://textures.littleskin.cn/",
                                "http://textures.littleskin.cn/",
                                "https://littleskin.cn/",
                            }
                        },
                    }
                },
                player = new
                {
                    endpoints = new
                    {
                        getAttributes = new { uri = b + "/attributes" },
                        getCertificates = new { uri = b + "/certificates" },
                        getBlocklist = new { uri = b + "/blocklist" },
                        sendReport = new { uri = b + "/report" },
                    }
                },
            }
        };
        return JsonSerializer.Serialize(doc);
    }


    /// <summary>Fetches LittleSkin's Yggdrasil public key (PEM) and converts it to the DER base64 form
    /// Minecraft services expects, so signed texture properties can be verified by the game.</summary>
    private async Task<string> FetchPublicKeysAsync(CancellationToken ct)
    {
        try
        {
            using var resp = await _http.GetAsync(_authServer, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return "{\"profilePropertyKeys\":[],\"playerCertificateKeys\":[]}";
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            var root = doc.RootElement;
            string? pem = null;
            if (root.TryGetProperty("signaturePublickey", out var pk) && pk.ValueKind == JsonValueKind.String)
                pem = pk.GetString();
            else if (root.TryGetProperty("meta", out var meta) &&
                     meta.TryGetProperty("signaturePublickey", out var pk2) && pk2.ValueKind == JsonValueKind.String)
                pem = pk2.GetString();
            if (string.IsNullOrWhiteSpace(pem)) return "{\"profilePropertyKeys\":[],\"playerCertificateKeys\":[]}";
            string base64 = string.Concat(pem.Split('\n', '\r')
                .Select(l => l.Trim())
                .Where(l => !l.StartsWith("-----", StringComparison.Ordinal)));
            if (base64.Length == 0) return "{\"profilePropertyKeys\":[],\"playerCertificateKeys\":[]}";
            var payload = JsonSerializer.Serialize(new
            {
                profilePropertyKeys = new[] { new { publicKey = base64 } },
                playerCertificateKeys = Array.Empty<object>(),
            });
            return payload;
        }
        catch (Exception ex)
        {
            _log?.Invoke($"获取 LittleSkin 公钥失败：{ex.Message}");
            return "{\"profilePropertyKeys\":[],\"playerCertificateKeys\":[]}";
        }
    }

    private static (int, string, byte[]) Json(int status, string json) =>
        (status, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));

    private static async Task<(string Method, string Path, string Body)> ReadRequestAsync(NetworkStream stream, CancellationToken ct)
    {
        var data = new MemoryStream();
        var buf = new byte[4096];
        int headerEnd = -1;
        while (headerEnd < 0)
        {
            int n = await stream.ReadAsync(buf, ct).ConfigureAwait(false);
            if (n <= 0) break;
            data.Write(buf, 0, n);
            headerEnd = FindHeaderEnd(data.GetBuffer(), (int)data.Length);
            if (data.Length > 128 * 1024) throw new IOException("header too large");
        }
        if (headerEnd < 0) throw new IOException("incomplete request");
        byte[] all = data.ToArray();
        string header = Encoding.ASCII.GetString(all, 0, headerEnd);
        var lines = header.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0) throw new IOException("empty request");
        var first = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (first.Length < 2) throw new IOException("bad request line");
        string method = first[0].ToUpperInvariant();
        string path = first[1];
        int contentLength = 0;
        foreach (var line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon <= 0) continue;
            if (line[..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                int.TryParse(line[(colon + 1)..].Trim(), out contentLength);
        }
        if (contentLength < 0 || contentLength > 4 * 1024 * 1024) throw new IOException("bad content length");
        int bodyStart = headerEnd + 4;
        var body = new MemoryStream();
        if (all.Length > bodyStart) body.Write(all, bodyStart, all.Length - bodyStart);
        while (body.Length < contentLength)
        {
            int n = await stream.ReadAsync(buf, ct).ConfigureAwait(false);
            if (n <= 0) break;
            body.Write(buf, 0, n);
        }
        var bodyBytes = body.ToArray();
        if (bodyBytes.Length > contentLength) bodyBytes = bodyBytes[..contentLength];
        return (method, path, Encoding.UTF8.GetString(bodyBytes));
    }

    private static int FindHeaderEnd(byte[] data, int length)
    {
        for (int i = 0; i <= length - 4; i++)
        {
            if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
                return i;
        }
        return -1;
    }

    private static async Task WriteResponseAsync(NetworkStream stream, int status, string contentType, byte[] body, CancellationToken ct)
    {
        string reason = status switch
        {
            200 => "OK",
            204 => "No Content",
            400 => "Bad Request",
            401 => "Unauthorized",
            403 => "Forbidden",
            404 => "Not Found",
            503 => "Service Unavailable",
            _ => "Status",
        };
        string head = $"HTTP/1.1 {status} {reason}\r\n" +
                      (status == 204 ? "" : $"Content-Type: {contentType}\r\n") +
                      $"Content-Length: {(status == 204 ? 0 : body.Length)}\r\n" +
                      "Connection: close\r\n" +
                      "Cache-Control: no-store\r\n\r\n";
        byte[] headBytes = Encoding.ASCII.GetBytes(head);
        await stream.WriteAsync(headBytes, ct).ConfigureAwait(false);
        if (status != 204 && body.Length > 0)
            await stream.WriteAsync(body, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
        try { await _acceptLoop.ConfigureAwait(false); } catch { }
        _http.Dispose();
        _cts.Dispose();
    }
}

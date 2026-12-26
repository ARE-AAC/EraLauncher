using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EraLauncher.Core.Config;

namespace EraLauncher.Core.Auth;

public sealed class AuthService
{
    private readonly AccountStore _store;
    private readonly ConfigStore _configStore;
    private readonly HttpClient _http;

    public AuthService(AccountStore store, ConfigStore configStore, HttpClient http)
    {
        _store = store;
        _configStore = configStore;
        _http = http;
    }

    public async Task<AccountRecord> AddOfflineAccountAsync(string username, CancellationToken ct = default)
    {
        var clean = (username ?? string.Empty).Trim();
        if (clean.Length is < 1 or > 32)
            throw new ArgumentException("玩家名称长度需在 1-32 个字符之间。", nameof(username));

        var uuid = ComputeOfflineUuid(clean);
        var record = new AccountRecord
        {
            Id = $"offline-{uuid[..8]}",
            Type = AccountType.Offline,
            Username = clean,
            Uuid = uuid,
            AccessToken = "0"
        };

        await _store.UpsertAsync(record, ct);
        return record;
    }

    public async Task<AuthOperationResult<AccountRecord>> LoginAuthlibAsync(
        string serverUrl,
        string email,
        string password,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(serverUrl) || string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            return AuthOperationResult<AccountRecord>.Fail("INVALID_INPUT", "请填写完整的皮肤站地址、邮箱与密码。");

        try
        {
            var apiRoot = serverUrl.Trim().TrimEnd('/');
            if (!apiRoot.Contains("://", StringComparison.Ordinal))
            {
                apiRoot = "https://" + apiRoot;
            }

            if (!Uri.TryCreate(apiRoot, UriKind.Absolute, out var uri))
                return AuthOperationResult<AccountRecord>.Fail("INVALID_URL", "外置皮肤站地址格式不正确。");

            var isLocalLoopback = uri.IsLoopback;
            if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && isLocalLoopback))
                return AuthOperationResult<AccountRecord>.Fail("INSECURE_URL", "出于账号密码安全保护，外置登录必须使用 HTTPS 地址（仅本机 localhost 允许 HTTP 调试）。");

            var authEndpoint = apiRoot.EndsWith("/authserver/authenticate", StringComparison.OrdinalIgnoreCase)
                ? apiRoot
                : apiRoot + "/authserver/authenticate";

            var payload = new
            {
                agent = new { name = "Minecraft", version = 1 },
                username = email.Trim(),
                password,
                requestUser = true
            };

            using var resp = await _http.PostAsJsonAsync(authEndpoint, payload, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                return AuthOperationResult<AccountRecord>.Fail("AUTHLIB_FAILED", $"外置登录失败（HTTP {(int)resp.StatusCode}）：{body}");
            }

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var accessToken = root.GetProperty("accessToken").GetString() ?? "";
            var selected = root.TryGetProperty("selectedProfile", out var sp) && sp.ValueKind == JsonValueKind.Object
                ? sp
                : root.GetProperty("availableProfiles")[0];

            var name = selected.GetProperty("name").GetString() ?? email;
            var rawId = selected.GetProperty("id").GetString() ?? Guid.NewGuid().ToString("N");
            var formattedUuid = FormatUuid(rawId);

            var record = new AccountRecord
            {
                Id = $"authlib-{formattedUuid[..8]}",
                Type = AccountType.AuthlibInjector,
                Username = name,
                Uuid = formattedUuid,
                AccessToken = accessToken,
                AuthlibServerUrl = apiRoot
            };

            await _store.UpsertAsync(record, ct);
            return AuthOperationResult<AccountRecord>.Ok(record);
        }
        catch (Exception ex)
        {
            return AuthOperationResult<AccountRecord>.Fail("AUTHLIB_ERROR", $"外置登录出错：{ex.Message}");
        }
    }

    public async Task<AuthOperationResult<AccountRecord>> BeginMicrosoftDeviceCodeLoginAsync(
        Action<DeviceCodePrompt> onPrompt,
        CancellationToken ct = default)
    {
        var cfg = await _configStore.LoadAsync(ct);
        var clientId = cfg.MicrosoftClientId?.Trim();
        if (string.IsNullOrWhiteSpace(clientId))
        {
            return AuthOperationResult<AccountRecord>.Fail(
                "MSA_CLIENT_ID_REQUIRED",
                "尚未配置经 Mojang 审批的 Microsoft Azure Client ID。请在“设置 -> 账号与认证”中填入已获批的 Client ID，或先使用外置登录（如 LittleSkin）/ 离线账号。");
        }

        try
        {
            // Step 1: Microsoft OAuth2 Device Code Flow (consumers tenant)
            using var dcReq = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["scope"] = "XboxLive.signin offline_access"
            });
            using var dcResp = await _http.PostAsync("https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode", dcReq, ct);
            var dcBody = await dcResp.Content.ReadAsStringAsync(ct);
            if (!dcResp.IsSuccessStatusCode)
                return AuthOperationResult<AccountRecord>.Fail("MSA_DEVICECODE_ERROR", $"获取设备验证码失败：{dcBody}");

            using var dcJson = JsonDocument.Parse(dcBody);
            var deviceCode = dcJson.RootElement.GetProperty("device_code").GetString() ?? "";
            var userCode = dcJson.RootElement.GetProperty("user_code").GetString() ?? "";
            var verifyUrl = dcJson.RootElement.GetProperty("verification_uri").GetString() ?? "https://microsoft.com/devicelogin";
            var intervalSec = dcJson.RootElement.TryGetProperty("interval", out var iv) ? Math.Max(3, iv.GetInt32()) : 5;
            var expiresIn = dcJson.RootElement.TryGetProperty("expires_in", out var ex) ? ex.GetInt32() : 900;

            onPrompt(new DeviceCodePrompt(userCode, verifyUrl, $"请打开 {verifyUrl} 并输入验证码 {userCode}"));

            // Step 2: Poll for MS access token
            string? msAccessToken = null;
            string? msRefreshToken = null;
            var deadline = DateTimeOffset.UtcNow.AddSeconds(expiresIn);
            while (DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(TimeSpan.FromSeconds(intervalSec), ct);
                using var tokReq = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                    ["client_id"] = clientId,
                    ["device_code"] = deviceCode
                });
                using var tokResp = await _http.PostAsync("https://login.microsoftonline.com/consumers/oauth2/v2.0/token", tokReq, ct);
                var tokBody = await tokResp.Content.ReadAsStringAsync(ct);
                using var tokJson = JsonDocument.Parse(tokBody);
                if (tokResp.IsSuccessStatusCode)
                {
                    msAccessToken = tokJson.RootElement.GetProperty("access_token").GetString();
                    msRefreshToken = tokJson.RootElement.TryGetProperty("refresh_token", out var rt) ? rt.GetString() : null;
                    break;
                }
                var err = tokJson.RootElement.TryGetProperty("error", out var errEl) ? errEl.GetString() : "";
                if (err == "authorization_pending" || err == "slow_down") continue;
                return AuthOperationResult<AccountRecord>.Fail("MSA_POLL_ERROR", $"微软授权未完成：{err}");
            }

            if (string.IsNullOrWhiteSpace(msAccessToken))
                return AuthOperationResult<AccountRecord>.Fail("MSA_TIMEOUT", "微软设备码登录已超时，请重试。");

            // Step 3: XBL -> XSTS -> Minecraft Services
            using var xblResp = await _http.PostAsJsonAsync("https://user.auth.xboxlive.com/user/authenticate", new
            {
                Properties = new { AuthMethod = "RPS", SiteName = "user.auth.xboxlive.com", RpsTicket = $"d={msAccessToken}" },
                RelyingParty = "http://auth.xboxlive.com",
                TokenType = "JWT"
            }, ct);
            xblResp.EnsureSuccessStatusCode();
            using var xblDoc = JsonDocument.Parse(await xblResp.Content.ReadAsStringAsync(ct));
            var xblToken = xblDoc.RootElement.GetProperty("Token").GetString()!;
            var uhs = xblDoc.RootElement.GetProperty("DisplayClaims").GetProperty("xui")[0].GetProperty("uhs").GetString()!;

            using var xstsResp = await _http.PostAsJsonAsync("https://xsts.auth.xboxlive.com/xsts/authorize", new
            {
                Properties = new { SandboxId = "RETAIL", UserTokens = new[] { xblToken } },
                RelyingParty = "rp://api.minecraftservices.com/",
                TokenType = "JWT"
            }, ct);
            xstsResp.EnsureSuccessStatusCode();
            using var xstsDoc = JsonDocument.Parse(await xstsResp.Content.ReadAsStringAsync(ct));
            var xstsToken = xstsDoc.RootElement.GetProperty("Token").GetString()!;

            using var mcResp = await _http.PostAsJsonAsync("https://api.minecraftservices.com/authentication/login_with_xbox", new
            {
                identityToken = $"XBL3.0 x={uhs};{xstsToken}"
            }, ct);
            mcResp.EnsureSuccessStatusCode();
            using var mcDoc = JsonDocument.Parse(await mcResp.Content.ReadAsStringAsync(ct));
            var mcAccessToken = mcDoc.RootElement.GetProperty("access_token").GetString()!;

            using var profReq = new HttpRequestMessage(HttpMethod.Get, "https://api.minecraftservices.com/minecraft/profile");
            profReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", mcAccessToken);
            using var profResp = await _http.SendAsync(profReq, ct);
            if (!profResp.IsSuccessStatusCode)
                return AuthOperationResult<AccountRecord>.Fail("MSA_NO_PROFILE", "该微软账号未拥有 Minecraft Java 版档案。");

            using var profDoc = JsonDocument.Parse(await profResp.Content.ReadAsStringAsync(ct));
            var uuid = FormatUuid(profDoc.RootElement.GetProperty("id").GetString()!);
            var username = profDoc.RootElement.GetProperty("name").GetString()!;
            string? skinUrl = null;
            if (profDoc.RootElement.TryGetProperty("skins", out var skins) && skins.ValueKind == JsonValueKind.Array)
            {
                foreach (var s in skins.EnumerateArray())
                {
                    if (s.TryGetProperty("state", out var st) && st.GetString() == "ACTIVE" &&
                        s.TryGetProperty("url", out var u))
                    {
                        skinUrl = u.GetString();
                        break;
                    }
                }
            }

            var record = new AccountRecord
            {
                Id = $"msa-{uuid[..8]}",
                Type = AccountType.Microsoft,
                Username = username,
                Uuid = uuid,
                AccessToken = mcAccessToken,
                RefreshToken = msRefreshToken,
                SkinUrl = skinUrl
            };

            await _store.UpsertAsync(record, ct);
            return AuthOperationResult<AccountRecord>.Ok(record);
        }
        catch (Exception ex)
        {
            return AuthOperationResult<AccountRecord>.Fail("MSA_LOGIN_ERROR", $"微软正版登录失败：{ex.Message}");
        }
    }

    public static string ComputeOfflineUuid(string username)
    {
#pragma warning disable CA5351 // Minecraft offline UUID compatibility
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + username));
#pragma warning restore CA5351
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x30); // version 3
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80); // IETF variant
        var hex = Convert.ToHexString(bytes).ToLowerInvariant();
        return FormatUuid(hex);
    }

    public static string FormatUuid(string raw)
    {
        var clean = raw.Replace("-", "").Trim().ToLowerInvariant();
        if (clean.Length != 32) return raw;
        return $"{clean[..8]}-{clean[8..12]}-{clean[12..16]}-{clean[16..20]}-{clean[20..32]}";
    }
}

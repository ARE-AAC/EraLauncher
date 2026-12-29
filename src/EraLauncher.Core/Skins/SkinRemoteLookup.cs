using static EraLauncher.Core.Skins.SkinService;
using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EraLauncher.Core.Auth;
using EraLauncher.Core.Config;

namespace EraLauncher.Core.Skins;

[JsonConverter(typeof(JsonStringEnumConverter))]
internal sealed class SkinRemoteLookup(HttpClient _http, SkinService service)
{
    public async Task<SkinApplyResult> FetchSkinByUsernameAsync(
        string accountId,
        string username,
        CancellationToken ct = default)
    {
        var clean = (username ?? "").Trim();
        if (string.IsNullOrWhiteSpace(clean))
            return new SkinApplyResult { IsSuccess = false, ErrorMessage = "请输入玩家 ID。" };

        var rateLimited = false;

        // Provider 1: LittleSkin CustomSkinLoader API (fast in China, supports Chinese community accounts)
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://littleskin.cn/csl/{Uri.EscapeDataString(clean)}.json");
            req.Headers.UserAgent.ParseAdd(Infrastructure.EraHttp.UserAgent);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(6));
            using var resp = await _http.SendAsync(req, cts.Token);
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
                if (doc.RootElement.TryGetProperty("skins", out var skinsEl) && skinsEl.ValueKind == JsonValueKind.Object)
                {
                    string? hash = null;
                    var isSlim = false;
                    if (skinsEl.TryGetProperty("slim", out var slimEl) && slimEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(slimEl.GetString()))
                    {
                        hash = slimEl.GetString();
                        isSlim = true;
                    }
                    else if (skinsEl.TryGetProperty("default", out var defEl) && defEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(defEl.GetString()))
                    {
                        hash = defEl.GetString();
                    }

                    if (!string.IsNullOrWhiteSpace(hash))
                    {
                        return await service.ApplyRemoteSkinAsync(accountId, $"https://littleskin.cn/textures/{hash}", isSlim ? SkinArmModel.Slim : SkinArmModel.Classic, ct);
                    }
                }
            }
        }
        catch { }

        // Provider 2: PlayerDB -> Mojang SessionServer (high rate limit, zero 429)
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://playerdb.co/api/player/minecraft/{Uri.EscapeDataString(clean)}");
            req.Headers.UserAgent.ParseAdd(Infrastructure.EraHttp.UserAgent);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(7));
            using var resp = await _http.SendAsync(req, cts.Token);
            if ((int)resp.StatusCode == 429) rateLimited = true;
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
                if (doc.RootElement.TryGetProperty("success", out var ok) && ok.ValueKind == JsonValueKind.True &&
                    doc.RootElement.TryGetProperty("data", out var data) &&
                    data.TryGetProperty("player", out var player) &&
                    player.TryGetProperty("raw_id", out var rawIdEl))
                {
                    var uuid = rawIdEl.GetString();
                    if (!string.IsNullOrWhiteSpace(uuid))
                    {
                        var resolved = await FetchSkinFromMojangSessionAsync(accountId, uuid, ct);
                        if (resolved is not null) return resolved;
                    }
                }
            }
        }
        catch { }

        // Provider 3: Official Mojang API -> SessionServer
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.mojang.com/users/profiles/minecraft/{Uri.EscapeDataString(clean)}");
            req.Headers.UserAgent.ParseAdd(Infrastructure.EraHttp.UserAgent);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(6));
            using var resp = await _http.SendAsync(req, cts.Token);
            if ((int)resp.StatusCode == 429) rateLimited = true;
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
                var uuid = doc.RootElement.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                if (!string.IsNullOrWhiteSpace(uuid))
                {
                    var resolved = await FetchSkinFromMojangSessionAsync(accountId, uuid, ct);
                    if (resolved is not null) return resolved;
                }
            }
        }
        catch { }

        // Provider 4: Ashcon mirror fallback
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(6));
            using var resp = await _http.GetAsync($"https://api.ashcon.app/mojang/v2/user/{Uri.EscapeDataString(clean)}", cts.Token);
            if ((int)resp.StatusCode == 429) rateLimited = true;
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
                var textures = doc.RootElement.GetProperty("textures");
                var isSlim = textures.TryGetProperty("slim", out var sl) && sl.ValueKind == JsonValueKind.True;
                var url = textures.GetProperty("skin").GetProperty("url").GetString();
                if (!string.IsNullOrWhiteSpace(url))
                {
                    var httpsUrl = url.Replace("http://", "https://", StringComparison.OrdinalIgnoreCase);
                    return await service.ApplyRemoteSkinAsync(accountId, httpsUrl, isSlim ? SkinArmModel.Slim : SkinArmModel.Classic, ct);
                }
            }
        }
        catch { }

        return new SkinApplyResult
        {
            IsSuccess = false,
            ErrorMessage = rateLimited
                ? $"正版皮肤接口当前请求过于频繁，且在 LittleSkin 未找到「{clean}」，请稍后重试或前往「皮肤库」挑选。"
                : $"未在 LittleSkin 或正版库找到玩家「{clean}」的皮肤，请核对 ID 拼写或前往「皮肤库」直接选用。"
        };
    }

    private async Task<SkinApplyResult?> FetchSkinFromMojangSessionAsync(string accountId, string rawUuid, CancellationToken ct)
    {
        var sessionEndpoints = new[]
        {
            $"https://sessionserver.mojang.com/session/minecraft/profile/{Uri.EscapeDataString(rawUuid)}",
            $"https://api.minetools.eu/profile/{Uri.EscapeDataString(rawUuid)}"
        };

        foreach (var ep in sessionEndpoints)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(6));
                using var resp = await _http.GetAsync(ep, cts.Token);
                if (!resp.IsSuccessStatusCode) continue;

                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
                // Minetools nests under "decoded", Mojang has base64 in properties[0].value
                if (doc.RootElement.TryGetProperty("decoded", out var decoded) &&
                    decoded.TryGetProperty("textures", out var dTex) &&
                    dTex.TryGetProperty("SKIN", out var dSkin) &&
                    dSkin.TryGetProperty("url", out var dUrl))
                {
                    var isSlim = dSkin.TryGetProperty("metadata", out var meta) &&
                                 meta.TryGetProperty("model", out var m) &&
                                 string.Equals(m.GetString(), "slim", StringComparison.OrdinalIgnoreCase);
                    var httpsUrl = dUrl.GetString()!.Replace("http://", "https://", StringComparison.OrdinalIgnoreCase);
                    return await service.ApplyRemoteSkinAsync(accountId, httpsUrl, isSlim ? SkinArmModel.Slim : SkinArmModel.Classic, ct);
                }

                if (doc.RootElement.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Array)
                {
                    foreach (var p in props.EnumerateArray())
                    {
                        if (!string.Equals(p.TryGetProperty("name", out var n) ? n.GetString() : null, "textures", StringComparison.OrdinalIgnoreCase))
                            continue;
                        var b64 = p.TryGetProperty("value", out var v) ? v.GetString() : null;
                        if (string.IsNullOrWhiteSpace(b64)) continue;
                        var jsonStr = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                        using var texDoc = JsonDocument.Parse(jsonStr);
                        if (texDoc.RootElement.TryGetProperty("textures", out var textures) &&
                            textures.TryGetProperty("SKIN", out var skin) &&
                            skin.TryGetProperty("url", out var urlEl))
                        {
                            var isSlim = skin.TryGetProperty("metadata", out var meta) &&
                                         meta.TryGetProperty("model", out var m) &&
                                         string.Equals(m.GetString(), "slim", StringComparison.OrdinalIgnoreCase);
                            var httpsUrl = urlEl.GetString()!.Replace("http://", "https://", StringComparison.OrdinalIgnoreCase);
                            return await service.ApplyRemoteSkinAsync(accountId, httpsUrl, isSlim ? SkinArmModel.Slim : SkinArmModel.Classic, ct);
                        }
                    }
                }
            }
            catch { }
        }

        return null;
    }

}

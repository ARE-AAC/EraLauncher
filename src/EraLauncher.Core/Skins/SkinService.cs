using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EraLauncher.Core.Auth;
using EraLauncher.Core.Config;

namespace EraLauncher.Core.Skins;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SkinArmModel
{
    Classic,
    Slim
}

public sealed record SkinApplyResult
{
    public bool IsSuccess { get; init; }
    public string? SavedPath { get; init; }
    public string? DataUrl { get; init; }
    public string Model { get; init; } = "classic";
    public string? ErrorMessage { get; init; }
}

public sealed record SkinGalleryItem
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Author { get; init; }
    public required string Model { get; init; }
    public required string PreviewUrl { get; init; }
    public required string TextureUrl { get; init; }
    public required string SourceUrl { get; init; }
    public required string SourceName { get; init; }
    public int Likes { get; init; }
    public bool IsHd { get; init; }
    public List<string> Tags { get; init; } = new();
}

public sealed record SkinGalleryPage(int Page, bool HasMore, List<SkinGalleryItem> Items);

public sealed class SkinService
{
    private const long MaxSkinBytes = 2 * 1024 * 1024; // 2 MB cap
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private readonly AppPaths _paths;
    private readonly AccountStore _accounts;
    private readonly HttpClient _http;

    public SkinService(AppPaths paths, AccountStore accounts, HttpClient http)
    {
        _paths = paths;
        _accounts = accounts;
        _http = http;
    }

    public async Task<SkinApplyResult> ImportLocalSkinAsync(
        string accountId,
        string pngPath,
        SkinArmModel model,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(pngPath) || !File.Exists(pngPath))
            return new SkinApplyResult { IsSuccess = false, ErrorMessage = "找不到所选皮肤文件。" };

        if (new FileInfo(pngPath).Length > MaxSkinBytes)
            return new SkinApplyResult { IsSuccess = false, ErrorMessage = "皮肤图片文件过大（上限 2 MB）。" };

        var bytes = await File.ReadAllBytesAsync(pngPath, ct);
        return await SaveSkinBytesAsync(accountId, bytes, model, ct);
    }

    public async Task<SkinApplyResult> SetAccountSkinModelAsync(string accountId, SkinArmModel model, CancellationToken ct = default)
    {
        var modelStr = model == SkinArmModel.Slim ? "slim" : "classic";
        var accounts = await _accounts.LoadAllAsync(ct);
        var target = accounts.FirstOrDefault(a => a.Id.Equals(accountId, StringComparison.OrdinalIgnoreCase));
        if (target is null)
            return new SkinApplyResult { IsSuccess = false, ErrorMessage = "未找到账号。" };
        await _accounts.UpsertAsync(target with { SkinModel = modelStr }, ct);
        return new SkinApplyResult { IsSuccess = true, Model = modelStr };
    }

    public async Task<SkinApplyResult> ApplyRemoteSkinAsync(
        string accountId,
        string textureUrl,
        SkinArmModel model,
        CancellationToken ct = default)
    {
        if (!Uri.TryCreate(textureUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return new SkinApplyResult { IsSuccess = false, ErrorMessage = "仅支持从 HTTPS 皮肤源下载材质。" };

        try
        {
            using var resp = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            if (resp.Content.Headers.ContentLength > MaxSkinBytes)
                return new SkinApplyResult { IsSuccess = false, ErrorMessage = "远程皮肤文件超出 2 MB 限制。" };

            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            using var ms = new MemoryStream();
            var buf = new byte[16384];
            int read;
            while ((read = await src.ReadAsync(buf, ct)) > 0)
            {
                if (ms.Length + read > MaxSkinBytes)
                    return new SkinApplyResult { IsSuccess = false, ErrorMessage = "远程皮肤文件超出 2 MB 限制。" };
                ms.Write(buf, 0, read);
            }
            return await SaveSkinBytesAsync(accountId, ms.ToArray(), model, ct);
        }
        catch (Exception ex)
        {
            return new SkinApplyResult { IsSuccess = false, ErrorMessage = $"下载皮肤材质失败：{ex.Message}" };
        }
    }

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
            req.Headers.UserAgent.ParseAdd("EraLauncher/0.3.5");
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
                        return await ApplyRemoteSkinAsync(accountId, $"https://littleskin.cn/textures/{hash}", isSlim ? SkinArmModel.Slim : SkinArmModel.Classic, ct);
                    }
                }
            }
        }
        catch { }

        // Provider 2: PlayerDB -> Mojang SessionServer (high rate limit, zero 429)
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://playerdb.co/api/player/minecraft/{Uri.EscapeDataString(clean)}");
            req.Headers.UserAgent.ParseAdd("EraLauncher/0.3.5 (https://github.com/era-launcher)");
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
            req.Headers.UserAgent.ParseAdd("EraLauncher/0.3.5");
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
                    return await ApplyRemoteSkinAsync(accountId, httpsUrl, isSlim ? SkinArmModel.Slim : SkinArmModel.Classic, ct);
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
                    return await ApplyRemoteSkinAsync(accountId, httpsUrl, isSlim ? SkinArmModel.Slim : SkinArmModel.Classic, ct);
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
                            return await ApplyRemoteSkinAsync(accountId, httpsUrl, isSlim ? SkinArmModel.Slim : SkinArmModel.Classic, ct);
                        }
                    }
                }
            }
            catch { }
        }

        return null;
    }

    public async Task<string?> GetAccountSkinDataUrlAsync(string accountId, CancellationToken ct = default)
    {
        var acc = (await _accounts.LoadAllAsync(ct)).FirstOrDefault(a => a.Id.Equals(accountId, StringComparison.OrdinalIgnoreCase));
        if (acc is null) return null;
        if (!string.IsNullOrWhiteSpace(acc.SkinPath) && File.Exists(acc.SkinPath))
        {
            var bytes = await File.ReadAllBytesAsync(acc.SkinPath, ct);
            return "data:image/png;base64," + Convert.ToBase64String(bytes);
        }
        return acc.SkinUrl;
    }

    public async Task<SkinGalleryPage> ListFeaturedSkinsAsync(
        string? query = null,
        int page = 1,
        string sort = "likes",
        string filter = "skin",
        CancellationToken ct = default)
    {
        var items = new List<SkinGalleryItem>();
        var safePage = Math.Max(1, page);
        var safeSort = sort.Equals("time", StringComparison.OrdinalIgnoreCase) ? "time" : "likes";
        var safeFilter = filter.Equals("cape", StringComparison.OrdinalIgnoreCase) ? "cape" : "skin";
        var hasMore = false;

        // Live LittleSkin public skin library API (20 rich Chinese community skins/page + 3D preview + raw PNG)
        try
        {
            var kw = Uri.EscapeDataString((query ?? "").Trim());
            var url = $"https://littleskin.cn/skinlib/list?filter={safeFilter}&sort={safeSort}&page={safePage}&keyword={kw}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("EraLauncher/0.2.0 (https://github.com/era-launcher)");
            req.Headers.Accept.ParseAdd("application/json");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(8));

            using var resp = await _http.SendAsync(req, cts.Token);
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
                if (doc.RootElement.TryGetProperty("data", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in arr.EnumerateArray())
                    {
                        if (!el.TryGetProperty("tid", out var tEl) || !tEl.TryGetInt32(out var tid)) continue;
                        var name = el.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? $"皮肤 #{tid}" : $"皮肤 #{tid}";
                        var type = el.TryGetProperty("type", out var tyEl) ? tyEl.GetString() ?? "steve" : "steve";
                        var likes = el.TryGetProperty("likes", out var lEl) && lEl.TryGetInt32(out var lk) ? lk : 0;
                        var author = el.TryGetProperty("nickname", out var auEl) && auEl.ValueKind == JsonValueKind.String
                            ? auEl.GetString() ?? "LittleSkin 社区"
                            : "LittleSkin 社区";
                        var isHd = el.TryGetProperty("hd", out var hdEl) && hdEl.ValueKind == JsonValueKind.True;

                        // Skip HD skins that exceed 64x64 standard when browsing regular skins unless tagged
                        var isSlim = type.Equals("alex", StringComparison.OrdinalIgnoreCase);
                        var tags = new List<string> { isSlim ? "Alex 细臂" : "Steve 粗臂" };
                        if (isHd) tags.Add("高清皮肤");

                        items.Add(new SkinGalleryItem
                        {
                            Id = $"ls-{tid}",
                            Name = name,
                            Author = author,
                            Model = isSlim ? "slim" : "classic",
                            PreviewUrl = $"https://littleskin.cn/preview/{tid}?height=240",
                            TextureUrl = $"https://littleskin.cn/raw/{tid}",
                            SourceUrl = $"https://littleskin.cn/skinlib/show/{tid}",
                            SourceName = "LittleSkin",
                            Likes = likes,
                            IsHd = isHd,
                            Tags = tags
                        });
                    }
                    hasMore = items.Count >= 16;
                }
            }
        }
        catch { }

        // Secondary fallback: MineSkin v2 live public gallery if LittleSkin is unreachable
        if (items.Count == 0 && string.IsNullOrWhiteSpace(query))
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, "https://api.mineskin.org/v2/skins?size=20");
                req.Headers.UserAgent.ParseAdd("EraLauncher/0.2.0");
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(6));
                using var resp = await _http.SendAsync(req, cts.Token);
                if (resp.IsSuccessStatusCode)
                {
                    using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
                    if (doc.RootElement.TryGetProperty("skins", out var skins) && skins.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var s in skins.EnumerateArray())
                        {
                            var uuid = s.TryGetProperty("uuid", out var u) ? u.GetString() ?? "" : "";
                            var shortId = s.TryGetProperty("shortId", out var si) ? si.GetString() ?? uuid : uuid;
                            var tex = s.TryGetProperty("texture", out var tx) ? tx.GetString() ?? "" : "";
                            var name = s.TryGetProperty("name", out var nm) && nm.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(nm.GetString())
                                ? nm.GetString()!
                                : $"MineSkin #{shortId}";
                            if (string.IsNullOrWhiteSpace(tex)) continue;
                            var texUrl = $"https://textures.minecraft.net/texture/{tex}";
                            items.Add(new SkinGalleryItem
                            {
                                Id = $"ms-{shortId}",
                                Name = name,
                                Author = "MineSkin",
                                Model = "classic",
                                PreviewUrl = $"https://visage.surgeplay.com/full/240/{uuid}",
                                TextureUrl = texUrl,
                                SourceUrl = $"https://mineskin.org/{shortId}",
                                SourceName = "MineSkin",
                                Likes = 0,
                                Tags = new() { "MineSkin" }
                            });
                        }
                    }
                }
            }
            catch { }
        }

        return new SkinGalleryPage(safePage, hasMore, items);
    }

    private async Task<SkinApplyResult> SaveSkinBytesAsync(string accountId, byte[] bytes, SkinArmModel model, CancellationToken ct)
    {
        if (!TryValidateMinecraftSkinPng(bytes, out var width, out var height, out var reason))
        {
            return new SkinApplyResult { IsSuccess = false, ErrorMessage = reason };
        }

        _paths.EnsureDirectories();
        var safeId = string.Concat(accountId.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_'));
        if (string.IsNullOrWhiteSpace(safeId)) safeId = "default";
        var destPath = Path.Combine(_paths.SkinsDir, $"{safeId}.png");
        await File.WriteAllBytesAsync(destPath, bytes, ct);

        var modelStr = model == SkinArmModel.Slim ? "slim" : "classic";
        var accounts = await _accounts.LoadAllAsync(ct);
        var target = accounts.FirstOrDefault(a => a.Id.Equals(accountId, StringComparison.OrdinalIgnoreCase));
        if (target is not null)
        {
            await _accounts.UpsertAsync(target with { SkinPath = destPath, SkinModel = modelStr }, ct);
        }

        return new SkinApplyResult
        {
            IsSuccess = true,
            SavedPath = destPath,
            DataUrl = "data:image/png;base64," + Convert.ToBase64String(bytes),
            Model = modelStr
        };
    }

    public static bool TryValidateMinecraftSkinPng(byte[] bytes, out int width, out int height, out string? error)
    {
        width = 0;
        height = 0;
        error = null;

        if (bytes.Length < 45 || bytes.Length > MaxSkinBytes || !bytes.AsSpan(0, 8).SequenceEqual(PngSignature))
        {
            error = "皮肤文件不是有效的 PNG 图片。";
            return false;
        }

        // Walk PNG chunks to verify IHDR (len=13), presence of IDAT and IEND
        var pos = 8;
        var hasIhdr = false;
        var hasIdat = false;
        var hasIend = false;

        while (pos + 12 <= bytes.Length)
        {
            var chunkLen = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(pos, 4));
            var chunkType = Encoding.ASCII.GetString(bytes, pos + 4, 4);
            var nextPos = pos + 12L + chunkLen;
            if (nextPos > bytes.Length)
            {
                error = "皮肤 PNG 数据块截断或损坏。";
                return false;
            }

            if (chunkType == "IHDR")
            {
                if (chunkLen != 13)
                {
                    error = "皮肤 PNG 的 IHDR 区块长度异常。";
                    return false;
                }
                width = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(pos + 8, 4));
                height = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(pos + 12, 4));
                hasIhdr = true;
            }
            else if (chunkType == "IDAT")
            {
                hasIdat = true;
            }
            else if (chunkType == "IEND")
            {
                hasIend = true;
                break;
            }

            pos = (int)nextPos;
        }

        if (!hasIhdr || !hasIdat || !hasIend)
        {
            error = "皮肤 PNG 缺少必要的图像数据块（IHDR/IDAT/IEND），文件可能损坏。";
            return false;
        }

        // Allow standard 64x64 / 64x32 as well as HD multiples (128x128, 256x256, 512x512, 1024x1024) used on LittleSkin
        var valid = (width == 64 && height == 32)
            || (width == height && width is 64 or 128 or 256 or 512 or 1024);
        if (!valid)
        {
            error = $"皮肤尺寸必须为标准 64x64 / 64x32 或高清等比尺寸，当前图片为 {width}x{height}。";
            return false;
        }

        return true;
    }
}

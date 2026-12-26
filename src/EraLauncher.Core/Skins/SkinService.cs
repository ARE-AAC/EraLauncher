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
    public required string TextureUrl { get; init; }
    public required string SourceUrl { get; init; }
    public required string SourceName { get; init; }
    public List<string> Tags { get; init; } = new();
}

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
            return new SkinApplyResult { IsSuccess = false, ErrorMessage = "请输入正版玩家 ID。" };

        try
        {
            // Ashcon public Mojang profile mirror (fast, zero-key, returns decoded texture URL + slim flag)
            var resp = await _http.GetAsync($"https://api.ashcon.app/mojang/v2/user/{Uri.EscapeDataString(clean)}", ct);
            if (!resp.IsSuccessStatusCode)
                return new SkinApplyResult { IsSuccess = false, ErrorMessage = $"未找到玩家「{clean}」的正版皮肤（HTTP {(int)resp.StatusCode}）。" };

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            var textures = doc.RootElement.GetProperty("textures");
            var isSlim = textures.TryGetProperty("slim", out var sl) && sl.ValueKind == JsonValueKind.True;
            var url = textures.GetProperty("skin").GetProperty("url").GetString();
            if (string.IsNullOrWhiteSpace(url))
                return new SkinApplyResult { IsSuccess = false, ErrorMessage = "该玩家未设置自定义皮肤。" };

            var httpsUrl = url.Replace("http://", "https://", StringComparison.OrdinalIgnoreCase);
            return await ApplyRemoteSkinAsync(accountId, httpsUrl, isSlim ? SkinArmModel.Slim : SkinArmModel.Classic, ct);
        }
        catch (Exception ex)
        {
            return new SkinApplyResult { IsSuccess = false, ErrorMessage = $"查询在线皮肤失败：{ex.Message}" };
        }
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

    public async Task<IReadOnlyList<SkinGalleryItem>> ListFeaturedSkinsAsync(string? query = null, int page = 1, CancellationToken ct = default)
    {
        var items = new List<SkinGalleryItem>();

        // Try live LittleSkin public skin closet API first (Chinese community favorite)
        try
        {
            var kw = Uri.EscapeDataString(query ?? "");
            var url = $"https://littleskin.cn/skinlib/list?filter=skin&sort=likes&page={Math.Max(1, page)}&keyword={kw}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("EraLauncher/0.1.0");
            req.Headers.Accept.ParseAdd("application/json");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(4));

            using var resp = await _http.SendAsync(req, cts.Token);
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
                if (doc.RootElement.TryGetProperty("data", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in arr.EnumerateArray().Take(24))
                    {
                        var tid = el.TryGetProperty("tid", out var tEl) ? tEl.GetInt32().ToString() : Guid.NewGuid().ToString("N")[..6];
                        var name = el.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "未命名皮肤" : "未命名皮肤";
                        var type = el.TryGetProperty("type", out var tyEl) ? tyEl.GetString() ?? "steve" : "steve";
                        var hash = el.TryGetProperty("hash", out var hEl) ? hEl.GetString() ?? "" : "";
                        if (string.IsNullOrWhiteSpace(hash)) continue;

                        items.Add(new SkinGalleryItem
                        {
                            Id = $"ls-{tid}",
                            Name = name,
                            Author = "LittleSkin 社区",
                            Model = type.Equals("alex", StringComparison.OrdinalIgnoreCase) ? "slim" : "classic",
                            TextureUrl = $"https://littleskin.cn/textures/{hash}",
                            SourceUrl = $"https://littleskin.cn/skinlib/show/{tid}",
                            SourceName = "LittleSkin",
                            Tags = new() { type.Equals("alex", StringComparison.OrdinalIgnoreCase) ? "细臂 Alex" : "标准 Steve" }
                        });
                    }
                }
            }
        }
        catch { }

        // Always keep curated fallback skins so gallery works even offline / API rate-limited
        if (items.Count == 0)
        {
            var curated = new[]
            {
                new SkinGalleryItem
                {
                    Id = "curated-knight", Name = "波西米亚铁甲骑士", Author = "Mojang / Classic", Model = "classic",
                    TextureUrl = "https://textures.minecraft.net/texture/1a4af718455d4aab528e7a61f86fa25e6a369d1768dcb13f7df319a713eb810b",
                    SourceUrl = "https://namemc.com/minecraft-skins/tag/medieval-knight", SourceName = "NameMC", Tags = new() { "中世纪", "骑士" }
                },
                new SkinGalleryItem
                {
                    Id = "curated-ranger", Name = "林间游侠", Author = "Community", Model = "slim",
                    TextureUrl = "https://textures.minecraft.net/texture/3b60a1f6d562f52aaebbf1434f1de147933a3affe0e764fa49ea057536623cd3",
                    SourceUrl = "https://namemc.com/minecraft-skins/tag/ranger", SourceName = "NameMC", Tags = new() { "冒险", "细臂" }
                }
            };
            items.AddRange(string.IsNullOrWhiteSpace(query)
                ? curated
                : curated.Where(c => c.Name.Contains(query, StringComparison.OrdinalIgnoreCase)));
        }

        return items;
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

        var valid = (width == 64 && (height == 64 || height == 32));
        if (!valid)
        {
            error = $"皮肤尺寸必须为标准 64x64 或 64x32，当前图片为 {width}x{height}。";
            return false;
        }

        return true;
    }
}

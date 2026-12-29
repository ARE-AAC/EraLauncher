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

public sealed record SkinGalleryPage(
    int Page,
    bool HasMore,
    List<SkinGalleryItem> Items,
    int? TotalPages = null,
    int? TotalCount = null);

public sealed class SkinService
{
    internal const long MaxSkinBytes = 2 * 1024 * 1024; // 2 MB cap
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private readonly AppPaths _paths;
    private readonly AccountStore _accounts;
    private readonly HttpClient _http;

    private readonly SkinRemoteLookup _remote;
    private readonly SkinGallery _gallery;

    public SkinService(AppPaths paths, AccountStore accounts, HttpClient http)
    {
        _paths = paths;
        _accounts = accounts;
        _http = http;
        _remote = new(http, this);
        _gallery = new(http);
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
        var target = await _accounts.UpdateSkinAsync(accountId, a => a with { SkinModel = modelStr }, ct);
        if (target is null)
            return new SkinApplyResult { IsSuccess = false, ErrorMessage = "未找到账号。" };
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

    public Task<SkinApplyResult> FetchSkinByUsernameAsync(
        string accountId,
        string username,
        CancellationToken ct = default)
        => _remote.FetchSkinByUsernameAsync(accountId, username, ct);

    public async Task<string?> GetAccountSkinDataUrlAsync(string accountId, CancellationToken ct = default)
    {
        var acc = (await _accounts.LoadAllAsync(ct)).FirstOrDefault(a => a.Id.Equals(accountId, StringComparison.OrdinalIgnoreCase));
        if (acc is null) return null;
        if (!string.IsNullOrWhiteSpace(acc.SkinPath) && File.Exists(acc.SkinPath))
        {
            var bytes = ReadValidatedSkin(acc.SkinPath);
            if (bytes == null) return null;
            return "data:image/png;base64," + Convert.ToBase64String(bytes);
        }
        return acc.SkinUrl;
    }

    public Task<SkinGalleryPage> ListFeaturedSkinsAsync(
        string? query = null,
        int page = 1,
        string sort = "likes",
        string filter = "skin",
        CancellationToken ct = default)
        => _gallery.ListFeaturedSkinsAsync(query, page, sort, filter, ct);

    internal async Task<SkinApplyResult> SaveSkinBytesAsync(string accountId, byte[] bytes, SkinArmModel model, CancellationToken ct)
    {
        if (!TryValidateMinecraftSkinPng(bytes, out var width, out var height, out var reason))
        {
            return new SkinApplyResult { IsSuccess = false, ErrorMessage = reason };
        }

        var modelStr = model == SkinArmModel.Slim ? "slim" : "classic";
        var saved = await _accounts.UpdateSkinAsync(accountId, account =>
        {
            _paths.EnsureDirectories();
            var name = LocalFiles.Hash(account.Id) + ".png";
            var dest = LocalFiles.Child(_paths.SkinsDir, name);
            LocalFiles.Replace(dest, output => output.Write(bytes));
            return account with { SkinPath = dest, SkinModel = modelStr };
        }, ct);
        if (saved == null)
            return new SkinApplyResult { IsSuccess = false, ErrorMessage = "账号已移除，未保存皮肤。" };

        return new SkinApplyResult
        {
            IsSuccess = true,
            SavedPath = saved.SkinPath,
            DataUrl = "data:image/png;base64," + Convert.ToBase64String(bytes),
            Model = modelStr
        };
    }

    internal static byte[]? ReadValidatedSkin(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length is < 45 or > MaxSkinBytes) return null;
        var bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        return TryValidateMinecraftSkinPng(bytes, out _, out _, out _) ? bytes : null;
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
                if (chunkLen != 13 || hasIhdr || pos != 8)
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
                hasIdat |= hasIhdr && chunkLen > 0;
            }
            else if (chunkType == "IEND")
            {
                hasIend = chunkLen == 0;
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

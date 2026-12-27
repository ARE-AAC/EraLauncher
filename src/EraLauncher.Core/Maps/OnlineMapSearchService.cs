using System.Collections.Concurrent;
using System.Text.Json;

namespace EraLauncher.Core.Maps;

internal sealed record OnlineMapQuery(
    string? Query = null,
    int? CategoryId = null,
    string? GameVersion = null,
    string? Sort = "downloads",
    int Page = 1,
    int PageSize = 12);

internal sealed record OnlineMapItem(
    int Id,
    string Name,
    string Summary,
    string Author,
    string? IconUrl,
    string[] Categories,
    string[] GameVersions,
    long DownloadCount,
    string DateModified,
    string WebsiteUrl,
    string? DirectDownloadUrl,
    string? DirectFileName,
    long? DirectFileSize);

internal sealed record OnlineMapSearchResult(
    int TotalCount,
    int Page,
    int PageSize,
    OnlineMapItem[] Items);

internal sealed record OnlineMapFile(
    int FileId,
    string DisplayName,
    string FileName,
    long FileSize,
    string[] GameVersions,
    string ReleaseDate,
    string? DownloadUrl,
    string? Sha1);

internal sealed class OnlineMapSearchService(HttpClient http)
{
    internal const string McimBase = "https://mod.mcimirror.top/curseforge/v1";
    private const int MinecraftGameId = 432;
    private const int WorldsClassId = 17;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);

    private static readonly Dictionary<string, string> CategoryNames = new()
    {
        ["Survival"] = "生存",
        ["Adventure"] = "冒险",
        ["Creation"] = "建筑",
        ["Parkour"] = "跑酷",
        ["Puzzle"] = "解密",
        ["Game Map"] = "玩法地图",
        ["Modded World"] = "模组世界"
    };

    private static readonly (string Zh, string En)[] KeywordGlossary =
    [
        ("单方块", "oneblock"),
        ("空岛", "skyblock"),
        ("跑酷", "parkour"),
        ("解密", "puzzle"),
        ("解谜", "puzzle"),
        ("恐怖", "horror"),
        ("生存", "survival"),
        ("冒险", "adventure"),
        ("建筑", "city"),
        ("城市", "city"),
        ("城堡", "castle"),
        ("中世纪", "medieval"),
        ("地牢", "dungeon"),
        ("密室", "escape"),
        ("海岛", "island"),
        ("红石", "redstone"),
        ("速通", "speedrun"),
        ("小游戏", "minigame"),
        ("多人", "multiplayer"),
        ("末日", "apocalypse"),
        ("丧尸", "zombie"),
        ("宝可梦", "cobblemon"),
        ("像素", "pixel"),
        ("堡垒", "bastion"),
        ("村庄", "village"),
        ("森林", "forest")
    ];

    private readonly ConcurrentDictionary<string, (DateTimeOffset ExpiresUtc, string Json)> _cache = new();

    internal static string TranslateQuery(string? raw)
    {
        var q = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(q)) return string.Empty;
        foreach (var (zh, en) in KeywordGlossary)
        {
            if (q.Contains(zh, StringComparison.Ordinal))
                q = q.Replace(zh, " " + en + " ", StringComparison.Ordinal);
        }
        return string.Join(' ', q.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    internal async Task<OnlineMapSearchResult> SearchAsync(OnlineMapQuery query, CancellationToken ct)
    {
        var page = Math.Clamp(query.Page, 1, 200);
        var pageSize = Math.Clamp(query.PageSize, 1, 24);
        var index = (page - 1) * pageSize;
        var sortField = (query.Sort ?? "downloads").ToLowerInvariant() switch
        {
            "popular" => 2,
            "updated" => 3,
            _ => 6 // TotalDownloads
        };

        var qs = new List<string>
        {
            $"gameId={MinecraftGameId}",
            $"classId={WorldsClassId}",
            $"index={index}",
            $"pageSize={pageSize}",
            $"sortField={sortField}",
            "sortOrder=desc"
        };
        var search = TranslateQuery(query.Query);
        if (!string.IsNullOrWhiteSpace(search)) qs.Add("searchFilter=" + Uri.EscapeDataString(search));
        if (query.CategoryId is > 0) qs.Add($"categoryId={query.CategoryId.Value}");
        if (!string.IsNullOrWhiteSpace(query.GameVersion))
            qs.Add("gameVersion=" + Uri.EscapeDataString(query.GameVersion.Trim()));

        var url = $"{McimBase}/mods/search?{string.Join('&', qs)}";
        var json = await GetJsonWithRetryAsync(url, ct);
        return ParseSearch(json, page, pageSize, query.GameVersion);
    }

    internal async Task<OnlineMapFile[]> ListFilesAsync(int mapId, string? gameVersion, CancellationToken ct)
    {
        if (mapId <= 0) throw new ArgumentException("地图编号无效。");
        var qs = new List<string> { "pageSize=25" };
        if (!string.IsNullOrWhiteSpace(gameVersion))
            qs.Add("gameVersion=" + Uri.EscapeDataString(gameVersion.Trim()));
        var url = $"{McimBase}/mods/{mapId}/files?{string.Join('&', qs)}";
        var json = await GetJsonWithRetryAsync(url, ct);
        return ParseFiles(json);
    }

    private async Task<string> GetJsonWithRetryAsync(string url, CancellationToken ct)
    {
        if (_cache.TryGetValue(url, out var cached) && cached.ExpiresUtc > DateTimeOffset.UtcNow)
            return cached.Json;

        Exception? last = null;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.TryAddWithoutValidation("User-Agent", "EraLauncher/0.6.2");
                using var resp = await http.SendAsync(req, ct);
                if (resp.IsSuccessStatusCode)
                {
                    var text = await resp.Content.ReadAsStringAsync(ct);
                    if (!string.IsNullOrWhiteSpace(text) && text.TrimStart().StartsWith('{'))
                    {
                        _cache[url] = (DateTimeOffset.UtcNow.Add(CacheTtl), text);
                        return text;
                    }
                    last = new InvalidDataException("地图源返回了非 JSON 响应。");
                }
                else
                {
                    last = new HttpRequestException($"在线地图源响应异常 (HTTP {(int)resp.StatusCode})");
                    if ((int)resp.StatusCode is >= 400 and < 500 and not 429) break;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException && !ct.IsCancellationRequested)
            {
                last = ex;
            }
            if (attempt < 3) await Task.Delay(500 * attempt, ct);
        }
        throw new InvalidOperationException("在线地图库暂时繁忙，请稍后重试（" + (last?.Message ?? "网络超时") + "）。", last);
    }

    internal static OnlineMapSearchResult ParseSearch(string json, int page, int pageSize, string? preferredVersion)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var total = root.TryGetProperty("pagination", out var pg) && pg.TryGetProperty("totalCount", out var tc)
            ? tc.GetInt32() : 0;

        var items = new List<OnlineMapItem>();
        if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in data.EnumerateArray())
            {
                var id = el.TryGetProperty("id", out var idEl) ? idEl.GetInt32() : 0;
                var name = Str(el, "name");
                if (id <= 0 || string.IsNullOrWhiteSpace(name)) continue;

                var author = el.TryGetProperty("authors", out var authors) && authors.ValueKind == JsonValueKind.Array && authors.GetArrayLength() > 0
                    ? Str(authors[0], "name") : "未知作者";
                var icon = el.TryGetProperty("logo", out var logo) && logo.ValueKind == JsonValueKind.Object
                    ? SafeHttps(Str(logo, "thumbnailUrl")) ?? SafeHttps(Str(logo, "url")) : null;
                var webUrl = el.TryGetProperty("links", out var links) && links.ValueKind == JsonValueKind.Object
                    ? SafeHttps(Str(links, "websiteUrl")) ?? $"https://www.curseforge.com/minecraft/worlds/{Str(el, "slug")}"
                    : "https://www.curseforge.com/minecraft/worlds";

                var cats = new List<string>();
                if (el.TryGetProperty("categories", out var catArr) && catArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var c in catArr.EnumerateArray())
                    {
                        var cn = Str(c, "name");
                        if (!string.IsNullOrWhiteSpace(cn))
                            cats.Add(CategoryNames.TryGetValue(cn, out var zh) ? zh : cn);
                    }
                }

                var versions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string? dlUrl = null;
                string? dlName = null;
                long? dlSize = null;
                if (el.TryGetProperty("latestFiles", out var files) && files.ValueKind == JsonValueKind.Array)
                {
                    foreach (var f in files.EnumerateArray())
                    {
                        var fVers = ReadVersions(f);
                        foreach (var v in fVers) versions.Add(v);
                        var candidate = SafeHttps(Str(f, "downloadUrl"));
                        if (candidate == null) continue;
                        var matchesPreferred = string.IsNullOrWhiteSpace(preferredVersion) ||
                            fVers.Any(v => v.Equals(preferredVersion, StringComparison.OrdinalIgnoreCase));
                        if (dlUrl == null || matchesPreferred)
                        {
                            dlUrl = candidate;
                            dlName = Str(f, "fileName");
                            dlSize = f.TryGetProperty("fileLength", out var fl) && fl.TryGetInt64(out var sz) ? sz : null;
                            if (matchesPreferred) break;
                        }
                    }
                }

                if (versions.Count == 0 && el.TryGetProperty("latestFilesIndexes", out var idxArr) && idxArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var idx in idxArr.EnumerateArray())
                    {
                        var gv = Str(idx, "gameVersion");
                        if (!string.IsNullOrWhiteSpace(gv)) versions.Add(gv);
                    }
                }

                items.Add(new OnlineMapItem(
                    id,
                    name,
                    Str(el, "summary"),
                    string.IsNullOrWhiteSpace(author) ? "未知作者" : author,
                    icon,
                    cats.Distinct(StringComparer.Ordinal).Take(3).ToArray(),
                    versions.OrderByDescending(v => v, StringComparer.OrdinalIgnoreCase).Take(4).ToArray(),
                    el.TryGetProperty("downloadCount", out var dc) && dc.TryGetInt64(out var d) ? d : 0,
                    Str(el, "dateModified"),
                    webUrl,
                    dlUrl,
                    dlName,
                    dlSize));
            }
        }
        return new OnlineMapSearchResult(total, page, pageSize, items.ToArray());
    }

    internal static OnlineMapFile[] ParseFiles(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<OnlineMapFile>();
        if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in data.EnumerateArray())
            {
                var id = f.TryGetProperty("id", out var idEl) ? idEl.GetInt32() : 0;
                var fileName = Str(f, "fileName");
                if (id <= 0 || string.IsNullOrWhiteSpace(fileName)) continue;
                string? sha1 = null;
                if (f.TryGetProperty("hashes", out var hashes) && hashes.ValueKind == JsonValueKind.Array)
                {
                    foreach (var h in hashes.EnumerateArray())
                    {
                        if (h.TryGetProperty("algo", out var a) && a.GetInt32() == 1)
                            sha1 = Str(h, "value");
                    }
                }
                list.Add(new OnlineMapFile(
                    id,
                    string.IsNullOrWhiteSpace(Str(f, "displayName")) ? fileName : Str(f, "displayName"),
                    fileName,
                    f.TryGetProperty("fileLength", out var fl) && fl.TryGetInt64(out var sz) ? sz : 0,
                    ReadVersions(f),
                    Str(f, "fileDate"),
                    SafeHttps(Str(f, "downloadUrl")),
                    sha1));
            }
        }
        return list.ToArray();
    }

    private static string[] ReadVersions(JsonElement file)
    {
        if (!file.TryGetProperty("gameVersions", out var arr) || arr.ValueKind != JsonValueKind.Array) return [];
        return arr.EnumerateArray()
            .Select(v => v.GetString() ?? "")
            .Where(v => !string.IsNullOrWhiteSpace(v) && char.IsDigit(v[0]))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string Str(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static string? SafeHttps(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.UserInfo.Length == 0
            ? u.AbsoluteUri : null;
    }
}

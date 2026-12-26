using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using EraLauncher.Core.Config;

namespace EraLauncher.Core.News;

public sealed record NewsItem
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Summary { get; init; }
    public required string Category { get; init; } // official | mods | announcement | rss
    public required string SourceName { get; init; }
    public required string Url { get; init; }
    public string? ImageUrl { get; init; }
    public DateTimeOffset PublishedUtc { get; init; }
    public string? RelatedModrinthSlug { get; init; }
}

public sealed record NewsFeedResponse
{
    public List<NewsItem> Items { get; init; } = new();
    public List<string> SourceWarnings { get; init; } = new();
    public DateTimeOffset FetchedUtc { get; init; } = DateTimeOffset.UtcNow;
    public bool FromCache { get; init; }
}

public sealed class NewsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(30);

    private readonly AppPaths _paths;
    private readonly ConfigStore _configStore;
    private readonly HttpClient _http;

    public NewsService(AppPaths paths, ConfigStore configStore, HttpClient http)
    {
        _paths = paths;
        _configStore = configStore;
        _http = http;
    }

    public async Task<NewsFeedResponse> FetchFeedAsync(string? category = null, bool forceRefresh = false, CancellationToken ct = default)
    {
        _paths.EnsureDirectories();
        if (!forceRefresh && File.Exists(_paths.NewsCacheFile))
        {
            try
            {
                var cached = JsonSerializer.Deserialize<NewsFeedResponse>(await File.ReadAllTextAsync(_paths.NewsCacheFile, ct), JsonOptions);
                if (cached is not null && DateTimeOffset.UtcNow - cached.FetchedUtc < CacheTtl)
                {
                    return FilterCategory(cached with { FromCache = true }, category);
                }
            }
            catch { }
        }

        var cfg = await _configStore.LoadAsync(ct);
        var allItems = new List<NewsItem>();
        var warnings = new List<string>();
        var sync = new object();

        var tasks = new List<Task>
        {
            FetchMojangOfficialAsync(allItems, warnings, sync, ct),
            FetchModrinthTrendingAsync(allItems, warnings, sync, ct)
        };

        foreach (var rssUrl in cfg.CustomNewsRssUrls.Where(u => !string.IsNullOrWhiteSpace(u)).Distinct())
        {
            tasks.Add(FetchRssAsync(rssUrl, allItems, warnings, sync, ct));
        }

        await Task.WhenAll(tasks);

        var sorted = allItems
            .GroupBy(i => i.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderByDescending(i => i.PublishedUtc)
            .Take(60)
            .ToList();

        var response = new NewsFeedResponse
        {
            Items = sorted,
            SourceWarnings = warnings,
            FetchedUtc = DateTimeOffset.UtcNow,
            FromCache = false
        };

        try
        {
            await File.WriteAllTextAsync(_paths.NewsCacheFile, JsonSerializer.Serialize(response, JsonOptions), Encoding.UTF8, ct);
        }
        catch { }

        return FilterCategory(response, category);
    }

    private static NewsFeedResponse FilterCategory(NewsFeedResponse resp, string? category)
    {
        if (string.IsNullOrWhiteSpace(category) || category.Equals("all", StringComparison.OrdinalIgnoreCase))
            return resp;

        return resp with
        {
            Items = resp.Items.Where(i => i.Category.Equals(category, StringComparison.OrdinalIgnoreCase)).ToList()
        };
    }

    private async Task FetchMojangOfficialAsync(List<NewsItem> target, List<string> warnings, object sync, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(6));
            using var resp = await _http.GetAsync("https://launchercontent.mojang.com/news.json", cts.Token);
            resp.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
            if (!doc.RootElement.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
                return;

            var batch = new List<NewsItem>();
            foreach (var e in entries.EnumerateArray().Take(18))
            {
                var id = e.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N");
                var title = e.TryGetProperty("title", out var tEl) ? tEl.GetString() ?? "" : "";
                var text = e.TryGetProperty("text", out var txEl) ? txEl.GetString() ?? "" : "";
                var link = e.TryGetProperty("readMoreLink", out var lEl) ? lEl.GetString() ?? "https://www.minecraft.net/" : "https://www.minecraft.net/";
                var dateStr = e.TryGetProperty("date", out var dEl) ? dEl.GetString() : null;
                DateTimeOffset.TryParse(dateStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt);
                if (dt == default) dt = DateTimeOffset.UtcNow.AddDays(-1);

                string? img = null;
                if (e.TryGetProperty("newsPageImage", out var npi) && npi.TryGetProperty("url", out var uEl))
                {
                    var rawUrl = uEl.GetString();
                    if (!string.IsNullOrWhiteSpace(rawUrl))
                        img = rawUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                            ? rawUrl
                            : "https://launchercontent.mojang.com" + rawUrl;
                }

                batch.Add(new NewsItem
                {
                    Id = "mojang-" + id,
                    Title = title,
                    Summary = text,
                    Category = "official",
                    SourceName = "Minecraft 官方",
                    Url = link,
                    ImageUrl = img,
                    PublishedUtc = dt
                });
            }

            lock (sync) { target.AddRange(batch); }
        }
        catch (Exception ex)
        {
            lock (sync) { warnings.Add($"Minecraft 官方资讯暂不可达：{ex.Message}"); }
        }
    }

    private async Task FetchModrinthTrendingAsync(List<NewsItem> target, List<string> warnings, object sync, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(6));
            var url = "https://api.modrinth.com/v2/search?facets=%5B%5B%22project_type:mod%22,%22project_type:modpack%22%5D%5D&index=updated&limit=12";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("EraLauncher/0.1.0");
            using var resp = await _http.SendAsync(req, cts.Token);
            resp.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
            if (!doc.RootElement.TryGetProperty("hits", out var hits) || hits.ValueKind != JsonValueKind.Array)
                return;

            var batch = new List<NewsItem>();
            foreach (var h in hits.EnumerateArray())
            {
                var slug = h.GetProperty("slug").GetString() ?? "";
                var ptype = h.TryGetProperty("project_type", out var pt) ? pt.GetString() ?? "mod" : "mod";
                var title = h.GetProperty("title").GetString() ?? slug;
                var desc = h.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "";
                var dateMod = h.TryGetProperty("date_modified", out var dm) ? dm.GetString() : null;
                DateTimeOffset.TryParse(dateMod, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt);
                if (dt == default) dt = DateTimeOffset.UtcNow;
                var img = h.TryGetProperty("featured_gallery", out var fg) && fg.ValueKind == JsonValueKind.String
                    ? fg.GetString()
                    : (h.TryGetProperty("icon_url", out var ic) ? ic.GetString() : null);

                batch.Add(new NewsItem
                {
                    Id = "mr-" + slug,
                    Title = $"[{(ptype == "modpack" ? "整合包" : "模组")}更新] {title}",
                    Summary = desc,
                    Category = "mods",
                    SourceName = "Modrinth 热门动态",
                    Url = $"https://modrinth.com/{ptype}/{Uri.EscapeDataString(slug)}",
                    ImageUrl = img,
                    PublishedUtc = dt,
                    RelatedModrinthSlug = slug
                });
            }

            lock (sync) { target.AddRange(batch); }
        }
        catch (Exception ex)
        {
            lock (sync) { warnings.Add($"Modrinth 社区动态暂不可达：{ex.Message}"); }
        }
    }

    private async Task FetchRssAsync(string rssUrl, List<NewsItem> target, List<string> warnings, object sync, CancellationToken ct)
    {
        try
        {
            if (!Uri.TryCreate(rssUrl, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps ||
                uri.IsLoopback ||
                IsPrivateHost(uri.Host))
            {
                lock (sync) { warnings.Add($"已拦截不安全的订阅源（仅允许公网 HTTPS）：{rssUrl}"); }
                return;
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(6));
            var xml = await _http.GetStringAsync(uri, cts.Token);
            var xdoc = XDocument.Parse(xml);

            var batch = new List<NewsItem>();
            var items = xdoc.Descendants().Where(e => e.Name.LocalName is "item" or "entry").Take(12);
            foreach (var el in items)
            {
                var title = el.Elements().FirstOrDefault(x => x.Name.LocalName == "title")?.Value.Trim() ?? "未命名资讯";
                var desc = el.Elements().FirstOrDefault(x => x.Name.LocalName is "description" or "summary")?.Value ?? "";
                desc = Regex.Replace(desc, "<.*?>", " ").Trim();
                if (desc.Length > 180) desc = desc[..180] + "…";

                var linkEl = el.Elements().FirstOrDefault(x => x.Name.LocalName == "link");
                var link = linkEl?.Attribute("href")?.Value ?? linkEl?.Value.Trim() ?? rssUrl;
                var dateRaw = el.Elements().FirstOrDefault(x => x.Name.LocalName is "pubDate" or "updated" or "published")?.Value;
                DateTimeOffset.TryParse(dateRaw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt);
                if (dt == default) dt = DateTimeOffset.UtcNow;

                batch.Add(new NewsItem
                {
                    Id = "rss-" + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(link + title)))[..12],
                    Title = title,
                    Summary = desc,
                    Category = "rss",
                    SourceName = new Uri(rssUrl).Host,
                    Url = link,
                    PublishedUtc = dt
                });
            }

            lock (sync) { target.AddRange(batch); }
        }
        catch (Exception ex)
        {
            lock (sync) { warnings.Add($"订阅源 {rssUrl} 拉取失败：{ex.Message}"); }
        }
    }

    private static bool IsPrivateHost(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (!System.Net.IPAddress.TryParse(host, out var ip)) return false;
        if (System.Net.IPAddress.IsLoopback(ip)) return true;
        var b = ip.GetAddressBytes();
        if (b.Length == 4)
        {
            if (b[0] == 10 || b[0] == 127) return true;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
            if (b[0] == 192 && b[1] == 168) return true;
            if (b[0] == 169 && b[1] == 254) return true;
        }
        return false;
    }
}

using EraLauncher.Core.Infrastructure;
using System.Text.Json;
using EraLauncher.Core.Config;

namespace EraLauncher.Core.News;

public sealed record NewsItem
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Summary { get; init; }
    public required string Category { get; init; } // official | changelog | loader | mods | visuals | rss
    public required string SourceName { get; init; }
    public required string Url { get; init; }
    public string? ImageUrl { get; init; }
    public DateTimeOffset PublishedUtc { get; init; }
    public string? RelatedModrinthSlug { get; init; }
}

public sealed record NewsFeedResponse
{
    public string? SourceKey { get; init; }
    public int CacheVersion { get; init; }
    public List<NewsItem> Items { get; init; } = new();
    public List<string> SourceWarnings { get; init; } = new();
    public DateTimeOffset FetchedUtc { get; init; } = DateTimeOffset.UtcNow;
    public bool FromCache { get; init; }
}

public sealed class NewsService
{
    private const int CurrentCacheVersion = 3;
    private static readonly SemaphoreSlim Refresh = new(1, 1);
    private readonly HttpClient _feeds;
    private static readonly JsonSerializerOptions JsonOptions = EraJson.File;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(30);

    private readonly AppPaths _paths;
    private readonly ConfigStore _configStore;
    private readonly HttpClient _http;

    // Injected transports are caller-owned. The production composition root supplies a pinned RSS transport.
    public NewsService(AppPaths paths, ConfigStore configStore, HttpClient http)
        : this(paths, configStore, http, http) { }

    internal NewsService(AppPaths paths, ConfigStore configStore, HttpClient http, HttpClient feeds)
    {
        _feeds = feeds;
        _paths = paths;
        _configStore = configStore;
        _http = http;
    }

    public async Task<NewsFeedResponse> FetchFeedAsync(string? category = null, bool forceRefresh = false, CancellationToken ct = default)
    {
        await Refresh.WaitAsync(ct);
        try { return await ReadOrRefreshAsync(category, forceRefresh, ct); }
        finally { Refresh.Release(); }
    }

    private async Task<NewsFeedResponse> ReadOrRefreshAsync(string? category, bool forceRefresh, CancellationToken ct)
    {
        _paths.EnsureDirectories();
        var cfg = await _configStore.LoadAsync(ct);
        var urls = (cfg.CustomNewsRssUrls ?? []).Where(u => !string.IsNullOrWhiteSpace(u))
            .Distinct(StringComparer.Ordinal).Take(16).ToList();
        var key = LocalFiles.Hash(JsonSerializer.Serialize(new { urls, cfg.ProxyUrl }, EraJson.Web));
        if (!forceRefresh && File.Exists(_paths.NewsCacheFile))
        {
            try
            {
                var cached = JsonSerializer.Deserialize<NewsFeedResponse>(LocalFiles.Read(_paths.NewsCacheFile, 8 << 20), JsonOptions);
                if (cached is not null &&
                    cached.CacheVersion == CurrentCacheVersion &&
                    cached.SourceKey == key && cached.Items is { Count: > 0 } &&
                    cached.Items.All(i => i?.Category != null && i.Url != null) && cached.SourceWarnings != null &&
                    cached.FetchedUtc <= DateTimeOffset.UtcNow &&
                    DateTimeOffset.UtcNow - cached.FetchedUtc < CacheTtl)
                {
                    return FilterCategory(cached with { FromCache = true }, category);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException)
            { System.Diagnostics.Trace.TraceWarning(e.Message); }
        }

        var allItems = new List<NewsItem>();
        var warnings = new List<string>();
        var sync = new object();

        var tasks = new List<Task>
        {
            NewsSourceFetchers.FetchMojangNewsAsync(_http, allItems, warnings, sync, ct),
            NewsSourceFetchers.FetchJavaPatchNotesAsync(_http, allItems, warnings, sync, ct),
            NewsSourceFetchers.FetchFeedXmlAsync(_http, "https://neoforged.net/news/index.xml", "loader", "NeoForge 官方", 15, allItems, warnings, sync, ct),
            NewsSourceFetchers.FetchFeedXmlAsync(_http, "https://fabricmc.net/feed.xml", "loader", "Fabric 官方", 12, allItems, warnings, sync, ct),
            NewsSourceFetchers.FetchModrinthChannelAsync(_http, "[[\"project_type:mod\"]]", "updated", 24, "mods", "Modrinth 热门模组", null, allItems, warnings, sync, ct),
            NewsSourceFetchers.FetchModrinthChannelAsync(_http, "[[\"project_type:mod\"]]", "newest", 14, "mods", "Modrinth 每日新秀", "新秀模组", allItems, warnings, sync, ct),
            NewsSourceFetchers.FetchModrinthChannelAsync(_http, "[[\"project_type:modpack\"]]", "updated", 18, "mods", "Modrinth 热门整合包", null, allItems, warnings, sync, ct),
            NewsSourceFetchers.FetchModrinthChannelAsync(_http, "[[\"project_type:shader\",\"project_type:resourcepack\"]]", "updated", 20, "visuals", "Modrinth 光影/材质", null, allItems, warnings, sync, ct)
        };

        await Task.WhenAll(tasks);
        ct.ThrowIfCancellationRequested();
        if (urls.Count > 0 && !string.IsNullOrWhiteSpace(cfg.ProxyUrl))
            warnings.Add("自定义订阅需要可校验的直连地址；已配置代理，未绕过代理访问。");
        else
        {
            foreach (var group in urls.Chunk(8))
            {
                await Task.WhenAll(group.Select(url => NewsSourceFetchers.FetchFeedXmlAsync(
                    _feeds, url, "rss", null, 16, allItems, warnings, sync, ct)));
                ct.ThrowIfCancellationRequested();
            }
        }

        var sorted = allItems
            .GroupBy(i => i.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderByDescending(i => i.PublishedUtc)
            .Take(200)
            .ToList();

        var response = new NewsFeedResponse
        {
            SourceKey = key,
            CacheVersion = CurrentCacheVersion,
            Items = sorted,
            SourceWarnings = warnings,
            FetchedUtc = DateTimeOffset.UtcNow,
            FromCache = false
        };

        try
        {
            ct.ThrowIfCancellationRequested();
            if (sorted.Count > 0) LocalFiles.Write(_paths.NewsCacheFile, JsonSerializer.Serialize(response, JsonOptions));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { System.Diagnostics.Trace.TraceWarning(e.Message); }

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
}

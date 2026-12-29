using System.Text;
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
    public int CacheVersion { get; init; } = 2;
    public List<NewsItem> Items { get; init; } = new();
    public List<string> SourceWarnings { get; init; } = new();
    public DateTimeOffset FetchedUtc { get; init; } = DateTimeOffset.UtcNow;
    public bool FromCache { get; init; }
}

public sealed class NewsService
{
    private const int CurrentCacheVersion = 2;
    private static readonly JsonSerializerOptions JsonOptions = EraJson.File;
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
                if (cached is not null &&
                    cached.CacheVersion == CurrentCacheVersion &&
                    cached.Items.Count > 0 &&
                    DateTimeOffset.UtcNow - cached.FetchedUtc < CacheTtl)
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
            NewsSourceFetchers.FetchMojangNewsAsync(_http, allItems, warnings, sync, ct),
            NewsSourceFetchers.FetchJavaPatchNotesAsync(_http, allItems, warnings, sync, ct),
            NewsSourceFetchers.FetchFeedXmlAsync(_http, "https://neoforged.net/news/index.xml", "loader", "NeoForge 官方", 15, allItems, warnings, sync, ct),
            NewsSourceFetchers.FetchFeedXmlAsync(_http, "https://fabricmc.net/feed.xml", "loader", "Fabric 官方", 12, allItems, warnings, sync, ct),
            NewsSourceFetchers.FetchModrinthChannelAsync(_http, "[[\"project_type:mod\"]]", "updated", 24, "mods", "Modrinth 热门模组", null, allItems, warnings, sync, ct),
            NewsSourceFetchers.FetchModrinthChannelAsync(_http, "[[\"project_type:mod\"]]", "newest", 14, "mods", "Modrinth 每日新秀", "新秀模组", allItems, warnings, sync, ct),
            NewsSourceFetchers.FetchModrinthChannelAsync(_http, "[[\"project_type:modpack\"]]", "updated", 18, "mods", "Modrinth 热门整合包", null, allItems, warnings, sync, ct),
            NewsSourceFetchers.FetchModrinthChannelAsync(_http, "[[\"project_type:shader\",\"project_type:resourcepack\"]]", "updated", 20, "visuals", "Modrinth 光影/材质", null, allItems, warnings, sync, ct)
        };

        foreach (var rssUrl in cfg.CustomNewsRssUrls.Where(u => !string.IsNullOrWhiteSpace(u)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            tasks.Add(NewsSourceFetchers.FetchFeedXmlAsync(_http, rssUrl, "rss", null, 16, allItems, warnings, sync, ct));
        }

        await Task.WhenAll(tasks);

        var sorted = allItems
            .GroupBy(i => i.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderByDescending(i => i.PublishedUtc)
            .Take(160)
            .ToList();

        var response = new NewsFeedResponse
        {
            CacheVersion = CurrentCacheVersion,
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
}

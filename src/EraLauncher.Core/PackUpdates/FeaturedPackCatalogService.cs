using EraLauncher.Core.Config;
using static EraLauncher.Core.PackUpdates.PackIo;

namespace EraLauncher.Core.PackUpdates;

public sealed record FeaturedPackEntry(
    string Id,
    string Name,
    string Subtitle,
    string Description,
    string Author,
    string Version,
    string McVersion,
    string LoaderType,
    string? LoaderVersion,
    int ModCount,
    int RecommendedMemoryGb,
    string Source,
    string? HomepageUrl = null,
    string? CoverImageUrl = null,
    string? Badge = null,
    string[]? Tags = null);

public sealed record FeaturedPackCatalog(int SchemaVersion, DateTimeOffset UpdatedAt, FeaturedPackEntry[] Packs);

public sealed class FeaturedPackCatalogService(AppPaths paths, ConfigStore config, HttpClient http)
{
    public const string DefaultCatalogUrl = "https://raw.githubusercontent.com/ARE-AAC/EraLauncher/main/catalog/featured-packs.json";

    private readonly PackTransport _net = new(paths, config, http);
    private string CacheFile => At(paths.CacheDir, "featured-packs.json");

    public static FeaturedPackCatalog Validate(FeaturedPackCatalog catalog)
    {
        if (catalog.SchemaVersion != 1 || catalog.Packs is null || catalog.Packs.Length > 200)
            throw new InvalidDataException("精选整合包目录版本或结构无效。");

        var seen = new HashSet<string>(Names);
        var packs = new List<FeaturedPackEntry>(catalog.Packs.Length);
        foreach (var p in catalog.Packs)
        {
            var id = Token(p.Id);
            if (!seen.Add(id) || string.IsNullOrWhiteSpace(p.Name) || string.IsNullOrWhiteSpace(p.Source))
                throw new InvalidDataException("精选整合包条目缺少必填字段或 ID 重复：" + p.Id);
            Source(p.Source);
            if (!string.IsNullOrWhiteSpace(p.HomepageUrl)) Https(p.HomepageUrl);
            if (!string.IsNullOrWhiteSpace(p.CoverImageUrl)) Https(p.CoverImageUrl);
            packs.Add(p with { Id = id });
        }
        return catalog with { Packs = packs.ToArray() };
    }

    public async Task<FeaturedPackCatalog> GetAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        var cfg = await config.LoadAsync(ct);
        var url = cfg.FeaturedPacksUrl?.Trim();
        if (string.IsNullOrEmpty(url))
            return new FeaturedPackCatalog(1, DateTimeOffset.UtcNow, []);

        if (!forceRefresh && File.Exists(CacheFile))
        {
            var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(CacheFile);
            if (age < TimeSpan.FromMinutes(10))
            {
                try { return Validate(Read<FeaturedPackCatalog>(CacheFile)!); }
                catch { /* Re-fetch if local cache is corrupt. */ }
            }
        }

        try
        {
            var catalog = await _net.Document<FeaturedPackCatalog>(Https(url), Validate, ct);
            try { Write(CacheFile, catalog); } catch { }
            return catalog;
        }
        catch
        {
            if (File.Exists(CacheFile))
            {
                try { return Validate(Read<FeaturedPackCatalog>(CacheFile)!); }
                catch { }
            }
            return new FeaturedPackCatalog(1, DateTimeOffset.UtcNow, []);
        }
    }
}

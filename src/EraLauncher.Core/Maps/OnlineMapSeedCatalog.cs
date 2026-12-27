using System.Reflection;
using System.Text.Json;

namespace EraLauncher.Core.Maps;

internal sealed record SeedMapRecord(
    int Id,
    string CategoryKey,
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

internal static class OnlineMapSeedCatalog
{
    private const string ResourceName = "EraLauncher.Core.Maps.online-maps-seed.json";
    private static readonly Lazy<SeedMapRecord[]> AllRecords = new(LoadEmbedded);

    internal static SeedMapRecord[] All => AllRecords.Value;

    internal static OnlineMapSearchResult Query(
        string categoryKey,
        string? rawQuery,
        string? translatedQuery,
        string? gameVersion,
        string? sort,
        int page,
        int pageSize,
        bool isFallback,
        string sourceNote)
    {
        IEnumerable<SeedMapRecord> seq = All;
        if (!string.IsNullOrWhiteSpace(categoryKey) && !categoryKey.Equals("all", StringComparison.OrdinalIgnoreCase))
            seq = seq.Where(m => m.CategoryKey.Equals(categoryKey, StringComparison.OrdinalIgnoreCase));

        var tokens = CollectTokens(rawQuery, translatedQuery);
        if (tokens.Length > 0)
        {
            seq = seq.Where(m =>
            {
                var hay = string.Join(' ', m.Name, m.Summary, m.Author, m.CategoryKey, string.Join(' ', m.Categories));
                return tokens.Any(t => hay.Contains(t, StringComparison.OrdinalIgnoreCase));
            });
        }

        if (!string.IsNullOrWhiteSpace(gameVersion))
        {
            var gv = gameVersion.Trim();
            seq = seq.Where(m => m.GameVersions.Any(v =>
                v.Equals(gv, StringComparison.OrdinalIgnoreCase) ||
                v.StartsWith(gv + ".", StringComparison.OrdinalIgnoreCase) ||
                v.StartsWith(gv + "-", StringComparison.OrdinalIgnoreCase)));
        }

        seq = (sort ?? "downloads").ToLowerInvariant() switch
        {
            "updated" => seq.OrderByDescending(m => m.DateModified, StringComparer.OrdinalIgnoreCase),
            _ => seq.OrderByDescending(m => m.DownloadCount)
        };

        var matched = seq.ToArray();
        var slice = matched
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(m => new OnlineMapItem(
                m.Id, m.Name, m.Summary, m.Author, m.IconUrl,
                m.Categories, m.GameVersions, m.DownloadCount, m.DateModified,
                m.WebsiteUrl, m.DirectDownloadUrl, m.DirectFileName, m.DirectFileSize))
            .ToArray();

        return new OnlineMapSearchResult(matched.Length, page, pageSize, slice, isFallback, sourceNote);
    }

    private static string[] CollectTokens(string? raw, string? translated)
    {
        var list = new List<string>();
        foreach (var src in new[] { raw, translated })
        {
            if (string.IsNullOrWhiteSpace(src)) continue;
            foreach (var part in src.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                list.Add(part);
        }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static SeedMapRecord[] LoadEmbedded()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
        if (stream is null) return [];
        using var reader = new StreamReader(stream);
        var json = reader.ReadToEnd();
        return JsonSerializer.Deserialize<SeedMapRecord[]>(json, EraJson.Web) ?? [];
    }
}

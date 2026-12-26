using System.Text.Json;

namespace EraLauncher.Core.Discover;

public sealed record ExternalResourceLink(string Label, string Platform, string Url);

public sealed record DiscoverSearchQuery
{
    public string Channel { get; init; } = "modpack"; // modpack | mod | shader | resourcepack | world | skin
    public string? Query { get; init; }
    public string? McVersion { get; init; }
    public string? Loader { get; init; } // neoforge | forge | fabric | quilt
    public string Sort { get; init; } = "relevance"; // relevance | downloads | newest | updated
    public int Limit { get; init; } = 20;
    public int Offset { get; init; } = 0;
}

public sealed record DiscoverItem
{
    public required string ProjectId { get; init; }
    public required string Slug { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required string Channel { get; init; }
    public string Author { get; init; } = "";
    public string? IconUrl { get; init; }
    public string? CoverUrl { get; init; }
    public long Downloads { get; init; }
    public List<string> Categories { get; init; } = new();
    public List<string> Versions { get; init; } = new();
    public List<ExternalResourceLink> ExternalLinks { get; init; } = new();
}

public sealed record DiscoverSearchResponse(int TotalHits, List<DiscoverItem> Items);

public sealed record ModrinthVersionDownload(string VersionId, string VersionNumber, string FileName, string DownloadUrl, string? Sha1);

public sealed class DiscoverService
{
    private readonly HttpClient _http;

    public DiscoverService(HttpClient http)
    {
        _http = http;
    }

    public async Task<DiscoverSearchResponse> SearchModrinthAsync(DiscoverSearchQuery query, CancellationToken ct = default)
    {
        var projectType = query.Channel.ToLowerInvariant() switch
        {
            "modpack" => "modpack",
            "shader" => "shader",
            "resourcepack" => "resourcepack",
            "world" => "datapack",
            _ => "mod"
        };

        var facets = new List<string> { $"[\"project_type:{projectType}\"]" };
        if (!string.IsNullOrWhiteSpace(query.McVersion))
            facets.Add($"[\"versions:{query.McVersion}\"]");
        if (!string.IsNullOrWhiteSpace(query.Loader) && projectType is "mod" or "modpack")
            facets.Add($"[\"categories:{query.Loader.ToLowerInvariant()}\"]");

        var facetsParam = "[" + string.Join(",", facets) + "]";
        var index = query.Sort is "downloads" or "newest" or "updated" ? query.Sort : "relevance";
        var q = Uri.EscapeDataString(query.Query ?? "");
        var url = $"https://api.modrinth.com/v2/search?query={q}&facets={Uri.EscapeDataString(facetsParam)}&index={index}&limit={Math.Clamp(query.Limit, 1, 40)}&offset={Math.Max(0, query.Offset)}";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd("EraLauncher/0.1.0 (https://github.com/era-launcher)");

        using var resp = await _http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var total = doc.RootElement.TryGetProperty("total_hits", out var th) ? th.GetInt32() : 0;
        var list = new List<DiscoverItem>();

        if (doc.RootElement.TryGetProperty("hits", out var hits) && hits.ValueKind == JsonValueKind.Array)
        {
            foreach (var h in hits.EnumerateArray())
            {
                var pid = h.GetProperty("project_id").GetString() ?? "";
                var slug = h.GetProperty("slug").GetString() ?? pid;
                var title = h.GetProperty("title").GetString() ?? slug;
                var desc = h.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "";
                var author = h.TryGetProperty("author", out var a) ? a.GetString() ?? "" : "";
                var icon = h.TryGetProperty("icon_url", out var ic) ? ic.GetString() : null;
                var cover = h.TryGetProperty("featured_gallery", out var fg) ? fg.GetString() : null;
                var downloads = h.TryGetProperty("downloads", out var dl) ? dl.GetInt64() : 0;

                var cats = h.TryGetProperty("categories", out var ca) && ca.ValueKind == JsonValueKind.Array
                    ? ca.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).Take(5).ToList()
                    : new List<string>();

                var vers = h.TryGetProperty("versions", out var ve) && ve.ValueKind == JsonValueKind.Array
                    ? ve.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).TakeLast(4).ToList()
                    : new List<string>();

                var links = BuildExternalLinks(projectType, slug, title);

                list.Add(new DiscoverItem
                {
                    ProjectId = pid,
                    Slug = slug,
                    Title = title,
                    Description = desc,
                    Channel = query.Channel,
                    Author = author,
                    IconUrl = icon,
                    CoverUrl = cover,
                    Downloads = downloads,
                    Categories = cats,
                    Versions = vers,
                    ExternalLinks = links
                });
            }
        }

        return new DiscoverSearchResponse(total, list);
    }

    public async Task<IReadOnlyList<ExternalResourceLink>> GetProjectFullLinksAsync(string projectId, string slug, string title, string channel, CancellationToken ct = default)
    {
        var projectType = channel.ToLowerInvariant() switch
        {
            "modpack" => "modpack",
            "shader" => "shader",
            "resourcepack" => "resourcepack",
            _ => "mod"
        };
        var links = BuildExternalLinks(projectType, slug, title);

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.modrinth.com/v2/project/{Uri.EscapeDataString(projectId)}");
            req.Headers.UserAgent.ParseAdd("EraLauncher/0.1.0");
            using var resp = await _http.SendAsync(req, ct);
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
                var r = doc.RootElement;
                TryAppendLink(links, "GitHub / 源码", "github", r, "source_url");
                TryAppendLink(links, "官方 Wiki", "wiki", r, "wiki_url");
                TryAppendLink(links, "问题反馈", "issues", r, "issues_url");
                TryAppendLink(links, "社区 Discord", "discord", r, "discord_url");
            }
        }
        catch { }

        return links;
    }

    public async Task<ModrinthVersionDownload?> ResolveLatestDownloadAsync(string projectId, string? mcVersion, string? loader, CancellationToken ct = default)
    {
        var url = $"https://api.modrinth.com/v2/project/{Uri.EscapeDataString(projectId)}/version";
        var qs = new List<string>();
        if (!string.IsNullOrWhiteSpace(mcVersion))
            qs.Add("game_versions=" + Uri.EscapeDataString($"[\"{mcVersion}\"]"));
        if (!string.IsNullOrWhiteSpace(loader))
            qs.Add("loaders=" + Uri.EscapeDataString($"[\"{loader.ToLowerInvariant()}\"]"));
        if (qs.Count > 0) url += "?" + string.Join("&", qs);

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd("EraLauncher/0.1.0");
        using var resp = await _http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return null;

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            return null;

        var first = doc.RootElement[0];
        var verId = first.GetProperty("id").GetString() ?? "";
        var verNum = first.GetProperty("version_number").GetString() ?? "";
        var files = first.GetProperty("files");
        if (files.GetArrayLength() == 0) return null;

        var file = files[0];
        var fileName = file.GetProperty("filename").GetString() ?? $"{projectId}.zip";
        var dlUrl = file.GetProperty("url").GetString() ?? "";
        string? sha1 = file.TryGetProperty("hashes", out var h) && h.TryGetProperty("sha1", out var s1) ? s1.GetString() : null;
        return new ModrinthVersionDownload(verId, verNum, fileName, dlUrl, sha1);
    }

    public static List<ExternalResourceLink> BuildExternalLinks(string projectType, string slug, string title)
    {
        var mrPath = projectType switch
        {
            "modpack" => "modpack",
            "shader" => "shader",
            "resourcepack" => "resourcepack",
            "datapack" => "datapack",
            _ => "mod"
        };

        var cfClass = projectType switch
        {
            "modpack" => "modpacks",
            "shader" => "shaders",
            "resourcepack" => "texture-packs",
            _ => "mc-mods"
        };

        return new List<ExternalResourceLink>
        {
            new("MC百科", "mcmod", $"https://search.mcmod.cn/s?key={Uri.EscapeDataString(title)}"),
            new("Modrinth", "modrinth", $"https://modrinth.com/{mrPath}/{Uri.EscapeDataString(slug)}"),
            new("CurseForge", "curseforge", $"https://www.curseforge.com/minecraft/search?class={cfClass}&search={Uri.EscapeDataString(title)}")
        };
    }

    private static void TryAppendLink(List<ExternalResourceLink> links, string label, string platform, JsonElement root, string prop)
    {
        if (root.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String)
        {
            var url = el.GetString();
            if (!string.IsNullOrWhiteSpace(url) && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                links.Add(new ExternalResourceLink(label, platform, url));
        }
    }
}

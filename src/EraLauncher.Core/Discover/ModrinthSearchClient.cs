using static EraLauncher.Core.Discover.ModrinthTranslations;
using System.Text.Json;

namespace EraLauncher.Core.Discover;

internal sealed class ModrinthSearchClient(HttpClient http)
{
    private static readonly HashSet<string> VisibleLoaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "neoforge", "forge", "fabric", "quilt", "iris", "optifine", "datapack"
    };

    private static readonly HashSet<string> LoaderCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "neoforge", "forge", "fabric", "quilt", "iris", "optifine", "vanilla", "datapack",
        "babric", "bta-babric", "liteloader", "modloader", "ornithe", "rift", "legacy-fabric",
        "canvas", "minecraft", "sponge", "bukkit", "spigot", "paper", "purpur", "folia", "velocity", "bungeecord", "waterfall"
    };

    public async Task<DiscoverSearchResponse> SearchModrinthAsync(DiscoverSearchQuery query, CancellationToken ct = default)
    {
        var projectType = query.Channel.ToLowerInvariant() switch
        {
            "modpack" => "modpack",
            "shader" => "shader",
            "resourcepack" => "resourcepack",
            "datapack" or "world" => "datapack",
            _ => "mod"
        };

        var facets = new List<string> { $"[\"project_type:{projectType}\"]" };
        if (!string.IsNullOrWhiteSpace(query.McVersion))
            facets.Add($"[\"versions:{query.McVersion.Trim()}\"]");
        if (!string.IsNullOrWhiteSpace(query.Loader) && !query.Loader.Equals("all", StringComparison.OrdinalIgnoreCase))
            facets.Add($"[\"categories:{query.Loader.Trim().ToLowerInvariant()}\"]");
        if (!string.IsNullOrWhiteSpace(query.Category) && !query.Category.Equals("all", StringComparison.OrdinalIgnoreCase))
            facets.Add($"[\"categories:{query.Category.Trim().ToLowerInvariant()}\"]");

        var facetsParam = "[" + string.Join(",", facets) + "]";
        var index = query.Sort is "downloads" or "newest" or "updated" ? query.Sort : "relevance";

        // Translate common Chinese keywords into English slug/term so searching "钠" or "机械动力" hits instantly
        var effectiveQuery = TranslateChineseQueryIfMatched(query.Query);
        var q = Uri.EscapeDataString(effectiveQuery);
        var url = $"https://api.modrinth.com/v2/search?query={q}&facets={Uri.EscapeDataString(facetsParam)}&index={index}&limit={Math.Clamp(query.Limit, 1, 40)}&offset={Math.Max(0, query.Offset)}";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd("EraLauncher/0.2.0 (https://github.com/era-launcher)");

        using var resp = await http.SendAsync(req, ct);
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
                var cover = h.TryGetProperty("featured_gallery", out var fg) && fg.ValueKind == JsonValueKind.String ? fg.GetString() : null;
                var downloads = h.TryGetProperty("downloads", out var dl) ? dl.GetInt64() : 0;

                DateTimeOffset? modified = null;
                if (h.TryGetProperty("date_modified", out var dm) && dm.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(dm.GetString(), out var parsedMod))
                    modified = parsedMod;

                var allCats = h.TryGetProperty("categories", out var ca) && ca.ValueKind == JsonValueKind.Array
                    ? ca.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList()
                    : new List<string>();

                var loaders = allCats.Where(c => VisibleLoaders.Contains(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var featureCats = allCats.Where(c => !LoaderCategories.Contains(c)).Take(5).ToList();
                var zhCats = featureCats
                    .Select(c => CategoryToChinese.TryGetValue(c, out var zh) ? zh : c)
                    .Distinct()
                    .ToList();

                var vers = h.TryGetProperty("versions", out var ve) && ve.ValueKind == JsonValueKind.Array
                    ? ve.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList()
                    : new List<string>();

                var versionRange = FormatVersionRange(vers);
                SlugToChinese.TryGetValue(slug, out var zhTitle);

                list.Add(new DiscoverItem
                {
                    ProjectId = pid,
                    Slug = slug,
                    Title = title,
                    ChineseTitle = zhTitle,
                    Description = desc,
                    Channel = query.Channel,
                    Author = author,
                    SourceName = "Modrinth",
                    IconUrl = icon,
                    CoverUrl = cover,
                    Downloads = downloads,
                    DateModified = modified,
                    VersionRange = versionRange,
                    Loaders = loaders,
                    Categories = featureCats,
                    ChineseCategories = zhCats,
                    Versions = vers.TakeLast(6).ToList(),
                    ExternalLinks = BuildExternalLinks(projectType, slug, title)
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
            "datapack" or "world" => "datapack",
            _ => "mod"
        };
        var links = BuildExternalLinks(projectType, slug, title);

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.modrinth.com/v2/project/{Uri.EscapeDataString(projectId)}");
            req.Headers.UserAgent.ParseAdd("EraLauncher/0.2.0");
            using var resp = await http.SendAsync(req, ct);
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
            qs.Add("game_versions=" + Uri.EscapeDataString($"[\"{mcVersion.Trim()}\"]"));
        if (!string.IsNullOrWhiteSpace(loader) && !loader.Equals("all", StringComparison.OrdinalIgnoreCase) && !loader.Equals("vanilla", StringComparison.OrdinalIgnoreCase))
            qs.Add("loaders=" + Uri.EscapeDataString($"[\"{loader.Trim().ToLowerInvariant()}\"]"));
        if (qs.Count > 0) url += "?" + string.Join("&", qs);

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd("EraLauncher/0.2.0");
        using var resp = await http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return null;

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            return null;

        var first = doc.RootElement[0];
        var verId = first.GetProperty("id").GetString() ?? "";
        var verNum = first.GetProperty("version_number").GetString() ?? "";
        var files = first.GetProperty("files");
        if (files.GetArrayLength() == 0) return null;

        JsonElement chosenFile = files[0];
        foreach (var f in files.EnumerateArray())
        {
            if (f.TryGetProperty("primary", out var pr) && pr.ValueKind == JsonValueKind.True)
            {
                chosenFile = f;
                break;
            }
        }

        var fileName = chosenFile.GetProperty("filename").GetString() ?? $"{projectId}.jar";
        var dlUrl = chosenFile.GetProperty("url").GetString() ?? "";
        string? sha1 = chosenFile.TryGetProperty("hashes", out var h) && h.TryGetProperty("sha1", out var s1) ? s1.GetString() : null;

        var requiredDeps = new List<string>();
        if (first.TryGetProperty("dependencies", out var deps) && deps.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in deps.EnumerateArray())
            {
                var depType = d.TryGetProperty("dependency_type", out var dt) ? dt.GetString() : null;
                var depPid = d.TryGetProperty("project_id", out var dp) ? dp.GetString() : null;
                if (string.Equals(depType, "required", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(depPid))
                {
                    requiredDeps.Add(depPid);
                }
            }
        }

        return new ModrinthVersionDownload(verId, verNum, fileName, dlUrl, sha1, requiredDeps)
        {
            Sha512 = h.ValueKind == JsonValueKind.Object && h.TryGetProperty("sha512", out var sha) ? sha.GetString() : null
        };
    }

    /// <summary>
    /// Downloads a Mod / Shader / ResourcePack / Datapack directly into the target instance,
    /// recursively installing missing required Mod dependencies while skipping already-installed ones.
    /// </summary>
    private static string FormatVersionRange(List<string> versions)
    {
        var releases = versions.Where(v => v.StartsWith("1.", StringComparison.Ordinal) || char.IsDigit(v.FirstOrDefault())).ToList();
        if (releases.Count == 0) return "全版本";
        if (releases.Count == 1) return releases[0];
        var first = releases.First();
        var last = releases.Last();
        return first == last ? first : $"{first} ~ {last}";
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
            "datapack" => "data-packs",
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

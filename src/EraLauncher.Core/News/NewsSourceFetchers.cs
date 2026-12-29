using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace EraLauncher.Core.News;

/// <summary>
/// Isolated per-source HTTP fetchers for Minecraft official news, Java patch notes,
/// NeoForge / Fabric loader blogs, Modrinth ecosystem channels, and custom HTTPS RSS/Atom feeds.
/// </summary>
internal static class NewsSourceFetchers
{
    private static readonly TimeSpan SourceTimeout = TimeSpan.FromSeconds(7);
    private static readonly Regex HtmlTagPattern = new("<[^>]+>", RegexOptions.NonBacktracking);

    internal static async Task FetchMojangNewsAsync(HttpClient http, List<NewsItem> target, List<string> warnings, object sync, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(SourceTimeout);
            using var resp = await http.GetAsync("https://launchercontent.mojang.com/v2/news.json", cts.Token);
            resp.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
            if (!doc.RootElement.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
                return;

            var batch = new List<NewsItem>();
            foreach (var e in entries.EnumerateArray().Take(36))
            {
                var id = GetStr(e, "id") ?? Guid.NewGuid().ToString("N");
                var title = GetStr(e, "title") ?? "";
                if (string.IsNullOrWhiteSpace(title)) continue;
                var text = GetStr(e, "text") ?? "";
                var link = SafeHttps(GetStr(e, "readMoreLink")) ?? "https://www.minecraft.net/";
                var dt = ParseDate(GetStr(e, "date"), DateTimeOffset.UtcNow.AddDays(-1));

                string? img = null;
                if (e.TryGetProperty("newsPageImage", out var npi) && npi.ValueKind == JsonValueKind.Object)
                    img = ResolveMojangImage(GetStr(npi, "url"));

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

    internal static async Task FetchJavaPatchNotesAsync(HttpClient http, List<NewsItem> target, List<string> warnings, object sync, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(SourceTimeout);
            using var resp = await http.GetAsync("https://launchercontent.mojang.com/v2/javaPatchNotes.json", cts.Token);
            resp.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
            if (!doc.RootElement.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
                return;

            var batch = new List<NewsItem>();
            foreach (var e in entries.EnumerateArray().Take(24))
            {
                var version = GetStr(e, "version");
                if (string.IsNullOrWhiteSpace(version)) continue;
                var id = GetStr(e, "id") ?? version;
                var type = GetStr(e, "type") ?? "release";
                var title = GetStr(e, "title") ?? $"Minecraft Java {version}";
                var summary = (GetStr(e, "shortText") ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
                if (summary.Length > 200) summary = summary[..200] + "…";
                var dt = ParseDate(GetStr(e, "date"), DateTimeOffset.UtcNow.AddDays(-2));

                string? img = null;
                if (e.TryGetProperty("image", out var im) && im.ValueKind == JsonValueKind.Object)
                    img = ResolveMojangImage(GetStr(im, "url"));

                var badge = type.Equals("snapshot", StringComparison.OrdinalIgnoreCase) ? "快照" : "正式版";
                var wikiUrl = $"https://minecraft.wiki/w/Java_Edition_{Uri.EscapeDataString(version.Replace(' ', '_'))}";

                batch.Add(new NewsItem
                {
                    Id = "patch-" + id,
                    Title = $"[{badge}] {title}",
                    Summary = string.IsNullOrWhiteSpace(summary) ? $"Minecraft Java 版 {version} 更新日志与改动详情。" : summary,
                    Category = "changelog",
                    SourceName = "Java 更新日志",
                    Url = wikiUrl,
                    ImageUrl = img,
                    PublishedUtc = dt
                });
            }

            lock (sync) { target.AddRange(batch); }
        }
        catch (Exception ex)
        {
            lock (sync) { warnings.Add($"Java 更新日志暂不可达：{ex.Message}"); }
        }
    }

    internal static async Task FetchModrinthChannelAsync(
        HttpClient http,
        string facetsJson,
        string index,
        int limit,
        string category,
        string sourceName,
        string? badgeOverride,
        List<NewsItem> target,
        List<string> warnings,
        object sync,
        CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(SourceTimeout);
            var url = $"https://api.modrinth.com/v2/search?facets={Uri.EscapeDataString(facetsJson)}&index={index}&limit={limit}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd(Infrastructure.EraHttp.UserAgent);
            using var resp = await http.SendAsync(req, cts.Token);
            resp.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
            if (!doc.RootElement.TryGetProperty("hits", out var hits) || hits.ValueKind != JsonValueKind.Array)
                return;

            var batch = new List<NewsItem>();
            foreach (var h in hits.EnumerateArray())
            {
                var slug = GetStr(h, "slug") ?? "";
                if (string.IsNullOrWhiteSpace(slug)) continue;
                var ptype = GetStr(h, "project_type") ?? "mod";
                var title = GetStr(h, "title") ?? slug;
                var desc = GetStr(h, "description") ?? "";
                var dateField = index == "newest" ? "date_created" : "date_modified";
                var dt = ParseDate(GetStr(h, dateField) ?? GetStr(h, "date_modified"), DateTimeOffset.UtcNow);
                var img = SafeHttps(GetStr(h, "featured_gallery")) ?? SafeHttps(GetStr(h, "icon_url"));

                var badge = badgeOverride ?? ptype switch
                {
                    "modpack" => "整合包更新",
                    "shader" => "光影更新",
                    "resourcepack" => "资源包更新",
                    "datapack" => "数据包更新",
                    _ => "模组更新"
                };

                batch.Add(new NewsItem
                {
                    Id = $"mr-{ptype}-{slug}",
                    Title = $"[{badge}] {title}",
                    Summary = desc,
                    Category = category,
                    SourceName = sourceName,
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
            lock (sync) { warnings.Add($"{sourceName} 暂不可达：{ex.Message}"); }
        }
    }

    internal static async Task FetchFeedXmlAsync(
        HttpClient http,
        string rssUrl,
        string category,
        string? sourceNameOverride,
        int maxItems,
        List<NewsItem> target,
        List<string> warnings,
        object sync,
        CancellationToken ct)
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
            cts.CancelAfter(SourceTimeout);
            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            req.Headers.UserAgent.ParseAdd(Infrastructure.EraHttp.UserAgent);
            using var resp = await http.SendAsync(req, cts.Token);
            resp.EnsureSuccessStatusCode();
            var xml = await resp.Content.ReadAsStringAsync(cts.Token);
            var xdoc = XDocument.Parse(xml);

            var batch = new List<NewsItem>();
            var items = xdoc.Descendants().Where(e => e.Name.LocalName is "item" or "entry").Take(maxItems);
            foreach (var el in items)
            {
                var title = WebUtility.HtmlDecode(el.Elements().FirstOrDefault(x => x.Name.LocalName == "title")?.Value.Trim() ?? "未命名资讯");
                var rawDesc = el.Elements().FirstOrDefault(x => x.Name.LocalName is "description" or "summary" or "content")?.Value ?? "";
                var desc = WebUtility.HtmlDecode(HtmlTagPattern.Replace(rawDesc, " "));
                desc = Regex.Replace(desc, @"\s+", " ").Trim();
                if (desc.Length > 200) desc = desc[..200] + "…";

                var linkEl = el.Elements().FirstOrDefault(x => x.Name.LocalName == "link");
                var rawLink = linkEl?.Attribute("href")?.Value ?? linkEl?.Value.Trim() ?? rssUrl;
                var link = SafeHttps(rawLink) ?? rssUrl;
                var dateRaw = el.Elements().FirstOrDefault(x => x.Name.LocalName is "pubDate" or "updated" or "published")?.Value;
                var dt = ParseDate(dateRaw, DateTimeOffset.UtcNow);

                batch.Add(new NewsItem
                {
#pragma warning disable CA5350 // Feed item deduplication key; not a security boundary
                    Id = $"{category}-" + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(link + title)))[..12],
#pragma warning restore CA5350
                    Title = title,
                    Summary = desc,
                    Category = category,
                    SourceName = sourceNameOverride ?? uri.Host,
                    Url = link,
                    PublishedUtc = dt
                });
            }

            lock (sync) { target.AddRange(batch); }
        }
        catch (Exception ex)
        {
            lock (sync) { warnings.Add($"{sourceNameOverride ?? rssUrl} 拉取失败：{ex.Message}"); }
        }
    }

    private static string? GetStr(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static DateTimeOffset ParseDate(string? raw, DateTimeOffset fallback)
        => DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt) && dt != default
            ? dt
            : fallback;

    private static string? ResolveMojangImage(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? raw
            : "https://launchercontent.mojang.com" + (raw.StartsWith('/') ? raw : "/" + raw);
    }

    private static string? SafeHttps(string? raw)
        => !string.IsNullOrWhiteSpace(raw) && Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            ? uri.AbsoluteUri
            : null;

    private static bool IsPrivateHost(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (!IPAddress.TryParse(host, out var ip)) return false;
        if (IPAddress.IsLoopback(ip)) return true;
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

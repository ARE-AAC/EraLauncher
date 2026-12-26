using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EraLauncher.Core.Config;

namespace EraLauncher.Core.Localization;

// Network is opt-in and confined to SyncAsync. Translation itself only reads the local index.
public sealed class CommunityCatalog(AppPaths paths, HttpClient http)
{
    public const string Credit = "社区译文：CFPAOrg / Minecraft-Mod-Language-Package · CC BY-NC-SA 4.0（署名、非商业、相同方式共享）";
    public const string Repo = "https://github.com/CFPAOrg/Minecraft-Mod-Language-Package";
    private const string Tree = "https://api.github.com/repos/CFPAOrg/Minecraft-Mod-Language-Package/git/trees/main?recursive=1";
    private const string Raw = "https://raw.githubusercontent.com/CFPAOrg/Minecraft-Mod-Language-Package/main/";

    private string Location(string version, string domain) => Path.Combine(paths.CacheDir, "cfpa", LocalFiles.Hash(version + "/" + domain) + ".json");

    public Dictionary<string, string> Lookup(string version, string domain)
    {
        var file = Location(version, domain);
        try { return File.Exists(file) ? NonDestructiveResourcePackWriter.Strings(LocalFiles.Read(file, 16 << 20)) : []; }
        catch (JsonException) { return []; }
    }

    public async Task<int> SyncAsync(string version, IEnumerable<string> domains, string mirror, Action<int, int> report, CancellationToken ct)
    {
        var wanted = domains.Where(d => d.Length > 0).ToHashSet();
        if (wanted.Count == 0) return 0;
        var minor = string.Join(".", version.Split('.').Take(2));
        using var tree = JsonDocument.Parse(await FetchAsync(Tree, mirror, 48 << 20, ct));
        var index = new Dictionary<string, (string Path, string Version)>();
        foreach (var node in tree.RootElement.GetProperty("tree").EnumerateArray())
        {
            var path = node.GetProperty("path").GetString() ?? "";
            if (!path.EndsWith("/lang/zh_cn.json", StringComparison.OrdinalIgnoreCase)) continue;
            var parts = path.Split('/');
            if (parts.Length != 7 || parts[0] != "projects" || !wanted.Contains(parts[4])) continue;
            var v = parts[1] == "assets" ? parts[3] : parts[2] == "assets" ? parts[1] : "";
            if (v != version && v != minor || parts.Any(p => p is "." or ".." || !Regex.IsMatch(p, @"^[\w.-]+$"))) continue;
            if (!index.TryGetValue(parts[4], out var prev) || prev.Version != version) index[parts[4]] = (path, v);
        }
        int done = 0;
        foreach (var (domain, entry) in index)
        {
            var json = await FetchAsync(Raw + entry.Path, mirror, 16 << 20, ct);
            _ = NonDestructiveResourcePackWriter.Strings(json);
            LocalFiles.Write(Location(version, domain), json);
            report(++done, index.Count);
        }
        if (tree.RootElement.TryGetProperty("truncated", out var cut) && cut.GetBoolean())
            throw new InvalidDataException($"上游索引不完整，已缓存 {done} 个命名空间。");
        return done;
    }

    private async Task<string> FetchAsync(string url, string mirror, int limit, CancellationToken ct)
    {
        foreach (var source in mirror == "official" ? new[] { url } : new[] { "https://gh-proxy.com/" + url, url })
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(60));
                using var req = new HttpRequestMessage(HttpMethod.Get, source);
                req.Headers.UserAgent.ParseAdd("EraLauncher/0.4");
                using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                resp.EnsureSuccessStatusCode();
                await using var stream = await resp.Content.ReadAsStreamAsync(timeout.Token);
                using var bytes = new MemoryStream();
                var chunk = new byte[81920];
                int n;
                while ((n = await stream.ReadAsync(chunk, timeout.Token)) > 0)
                {
                    if (bytes.Length + n > limit) throw new InvalidDataException("社区词库响应过大。");
                    bytes.Write(chunk, 0, n);
                }
                var text = Encoding.UTF8.GetString(bytes.GetBuffer(), 0, (int)bytes.Length).TrimStart('\uFEFF');
                if (!text.TrimStart().StartsWith('{')) throw new InvalidDataException("词库响应无效。");
                return text;
            }
            catch (Exception ex) when (source != url && !ct.IsCancellationRequested &&
                ex is HttpRequestException or IOException or InvalidDataException or OperationCanceledException) { }
        }
        throw new IOException("社区词库下载失败。");
    }
}

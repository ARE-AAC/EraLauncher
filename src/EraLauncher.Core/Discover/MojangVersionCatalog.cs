using System.Text.Json;

namespace EraLauncher.Core.Discover;

internal sealed class MojangVersionCatalog(HttpClient http)
{
    private static readonly HashSet<string> KnownAprilFoolsIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "2.0", "15w14a", "1.RV-Pre1", "3D Shareware v1.34", "20w14infinite",
        "22w13oneblockatatime", "23w13a_or_b", "24w14potato", "25w14craftmine"
    };

    private MinecraftVersionManifestResponse? _cachedManifest;
    private DateTimeOffset _manifestFetchedUtc;

    public async Task<MinecraftVersionManifestResponse> GetMinecraftVersionManifestAsync(bool forceRefresh = false, bool preferOfficial = false, CancellationToken ct = default)
    {
        if (!forceRefresh && _cachedManifest is not null && DateTimeOffset.UtcNow - _manifestFetchedUtc < TimeSpan.FromMinutes(30))
            return _cachedManifest;

        var urls = MirrorPolicy.Sources("https://piston-meta.mojang.com/mc/game/version_manifest_v2.json",
            preferOfficial ? "official" : "balanced", officialFallback: true);
        Exception? lastErr = null;
        foreach (var url in urls)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(10));
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.UserAgent.ParseAdd("EraLauncher/0.2.0");
                using var resp = await http.SendAsync(req, cts.Token);
                resp.EnsureSuccessStatusCode();

                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
                var root = doc.RootElement;
                var latestRel = root.GetProperty("latest").GetProperty("release").GetString() ?? "1.21.1";
                var latestSnap = root.GetProperty("latest").GetProperty("snapshot").GetString() ?? latestRel;

                var releases = new List<MinecraftVersionEntry>();
                var snapshots = new List<MinecraftVersionEntry>();
                var olds = new List<MinecraftVersionEntry>();
                var aprilFools = new List<MinecraftVersionEntry>();

                foreach (var v in root.GetProperty("versions").EnumerateArray())
                {
                    var id = v.GetProperty("id").GetString() ?? "";
                    var type = v.GetProperty("type").GetString() ?? "release";
                    var timeStr = v.TryGetProperty("releaseTime", out var rt) ? rt.GetString() : null;
                    _ = DateTimeOffset.TryParse(timeStr, out var dt);
                    var isApril = KnownAprilFoolsIds.Contains(id) || (dt.Month == 4 && dt.Day == 1 && type == "snapshot");

                    var entry = new MinecraftVersionEntry(id, type, dt, isApril);
                    if (isApril) aprilFools.Add(entry);
                    else if (type == "release") releases.Add(entry);
                    else if (type == "snapshot") snapshots.Add(entry);
                    else olds.Add(entry);
                }

                _cachedManifest = new MinecraftVersionManifestResponse(latestRel, latestSnap, releases, snapshots, olds, aprilFools);
                _manifestFetchedUtc = DateTimeOffset.UtcNow;
                return _cachedManifest;
            }
            catch (Exception ex)
            {
                lastErr = ex;
            }
        }

        throw new InvalidOperationException($"无法获取 Minecraft 官方版本列表：{lastErr?.Message}");
    }

}

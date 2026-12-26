using System.Text.Json;
using EraLauncher.Core.Config;

namespace EraLauncher.Core.Maps;

internal sealed record FeaturedMap(string Id, string Name, string Summary, string Author, string McVersion,
    string Category, string DownloadUrl, string Sha256, long SizeBytes, string? HomepageUrl, string? CoverImageUrl,
    string[] Tags);
internal sealed record MapCatalog(int SchemaVersion, FeaturedMap[] Maps);
internal sealed record MapDownload(string Url, string? Name = null, string? Sha256 = null, long? SizeBytes = null);

internal sealed class MapCatalogService(AppPaths paths, ConfigStore config, HttpClient http)
{
    internal static MapCatalog Validate(MapCatalog input)
    {
        if (input is not { SchemaVersion: 1, Maps.Length: <= 2000 }) throw new InvalidDataException("地图目录版本或数量错误。");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var map in input.Maps)
        {
            if (map == null || string.IsNullOrWhiteSpace(map.Id) || !ids.Add(map.Id) ||
                string.IsNullOrWhiteSpace(map.Name) || string.IsNullOrWhiteSpace(map.McVersion) ||
                map.Category is not ("生存" or "冒险" or "解密" or "跑酷" or "建筑" or "空岛") ||
                map.Tags is null || map.SizeBytes is <= 0 or > MapArchiveInstaller.MaxSize ||
                map.Sha256 is not { Length: 64 } || !map.Sha256.All(Uri.IsHexDigit))
                throw new InvalidDataException("精选地图条目无效。");
            MirrorPolicy.Https(map.DownloadUrl);
            if (!string.IsNullOrEmpty(map.HomepageUrl)) MirrorPolicy.Https(map.HomepageUrl);
            if (!string.IsNullOrEmpty(map.CoverImageUrl)) MirrorPolicy.Https(map.CoverImageUrl);
        }
        return input;
    }

    internal async Task<MapCatalog> FeaturedAsync(bool refresh, CancellationToken ct)
    {
        var cfg = await config.LoadAsync(ct);
        var url = cfg.FeaturedMapsUrl?.Trim();
        if (string.IsNullOrEmpty(url)) return new(1, []);
        var cache = LocalFiles.Child(paths.CacheDir, "maps-" + LocalFiles.Hash(url) + ".json");
        MapCatalog? fallback = null;
        if (File.Exists(cache))
        {
            try
            {
                fallback = Validate(EraJson.Read<MapCatalog>(LocalFiles.Read(cache, 16 << 20)));
                if (!refresh && DateTime.UtcNow - File.GetLastWriteTimeUtc(cache) < TimeSpan.FromMinutes(10))
                    return fallback;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
        }
        try
        {
            var result = await new ResilientDownloadClient(http, cfg.DownloadTimeoutSec).DocumentAsync(
                MirrorPolicy.Sources(url, cfg.MirrorSource), text => Validate(EraJson.Read<MapCatalog>(text)), ct);
            try { LocalFiles.Write(cache, JsonSerializer.Serialize(result, EraJson.Web)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return result;
        }
        catch (InvalidDataException) { return fallback ?? new MapCatalog(1, []); }
    }

    internal async Task<WorldEntry> InstallAsync(MapArchiveInstaller installer, string game, MapDownload request, CancellationToken ct)
    {
        var cfg = await config.LoadAsync(ct);
        var urls = MirrorPolicy.Sources(request.Url, cfg.MirrorSource);
        if (request.SizeBytes is <= 0 or > MapArchiveInstaller.MaxSize ||
            request.Sha256 != null && (request.Sha256.Length != 64 || !request.Sha256.All(Uri.IsHexDigit)))
            throw new InvalidDataException("下载参数错误。");
        Directory.CreateDirectory(paths.CacheDir);
        var zip = LocalFiles.Child(paths.CacheDir, $"map-{Guid.NewGuid():N}.zip");
        try
        {
            var client = new ResilientDownloadClient(http, cfg.DownloadTimeoutSec);
            await client.DownloadAsync(urls.Select(url => ("地图", url)).ToArray(), request.Sha256, zip,
                request.SizeBytes ?? MapArchiveInstaller.MaxSize, 1, (_, _) => { }, ct, request.SizeBytes);
            var name = request.Name ?? Path.GetFileNameWithoutExtension(Uri.UnescapeDataString(new Uri(request.Url).AbsolutePath));
            return installer.Install(game, zip, name, ct);
        }
        finally { File.Delete(zip); }
    }
}

using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;

namespace EraLauncher.Core.Discover;

public sealed class DiscoverService
{
    private readonly MojangVersionCatalog _versions;
    private readonly ModrinthSearchClient _search;
    private readonly ResourceInstaller _resources;

    public DiscoverService(HttpClient http)
    {
        _versions = new(http);
        _search = new(http);
        _resources = new(_search);
    }

    public Task<MinecraftVersionManifestResponse> GetMinecraftVersionManifestAsync(bool forceRefresh = false, bool preferOfficial = false, CancellationToken ct = default)
        => _versions.GetMinecraftVersionManifestAsync(forceRefresh, preferOfficial, ct);

    public Task<DiscoverSearchResponse> SearchModrinthAsync(DiscoverSearchQuery query, CancellationToken ct = default)
        => _search.SearchModrinthAsync(query, ct);

    public Task<IReadOnlyList<ExternalResourceLink>> GetProjectFullLinksAsync(string projectId, string slug, string title, string channel, CancellationToken ct = default)
        => _search.GetProjectFullLinksAsync(projectId, slug, title, channel, ct);

    public Task<ModrinthVersionDownload?> ResolveLatestDownloadAsync(string projectId, string? mcVersion, string? loader, CancellationToken ct = default)
        => _search.ResolveLatestDownloadAsync(projectId, mcVersion, loader, ct);

    internal Task<string> DownloadPackAsync(string projectId, string? version, string? loader, string cache,
        HttpClient http, IProgress<TransferProgress> progress, CancellationToken ct)
        => _resources.DownloadPackAsync(projectId, version, loader, cache, http, progress, ct);

    public Task<ResourceInstallResult> DownloadResourceToInstanceAsync(
        string projectId,
        string channel,
        EraInstance instance,
        HttpClient downloadHttp,
        IProgress<TransferProgress>? progress = null,
        CancellationToken ct = default)
        => _resources.DownloadResourceToInstanceAsync(projectId, channel, instance, downloadHttp, progress, ct);

    public static List<ExternalResourceLink> BuildExternalLinks(string projectType, string slug, string title)
        => ModrinthSearchClient.BuildExternalLinks(projectType, slug, title);
}

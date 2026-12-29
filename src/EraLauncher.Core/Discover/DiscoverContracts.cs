namespace EraLauncher.Core.Discover;

public sealed record ExternalResourceLink(string Label, string Platform, string Url);

public sealed record MinecraftVersionEntry(string Id, string Type, DateTimeOffset ReleaseTimeUtc, bool IsAprilFools);

public sealed record MinecraftVersionManifestResponse(
    string LatestRelease,
    string LatestSnapshot,
    List<MinecraftVersionEntry> Releases,
    List<MinecraftVersionEntry> Snapshots,
    List<MinecraftVersionEntry> OldVersions,
    List<MinecraftVersionEntry> AprilFools);

public sealed record DiscoverSearchQuery
{
    public string Channel { get; init; } = "mod"; // mod | modpack | datapack | resourcepack | shader | skin
    public string? Query { get; init; }
    public string? McVersion { get; init; }
    public string? Loader { get; init; } // neoforge | forge | fabric | quilt | iris | optifine
    public string? Category { get; init; } // Modrinth category slug
    public string? Source { get; init; } // all | modrinth
    public string Sort { get; init; } = "downloads"; // relevance | downloads | newest | updated
    public int Limit { get; init; } = 24;
    public int Offset { get; init; }
}

public sealed record DiscoverItem
{
    public required string ProjectId { get; init; }
    public required string Slug { get; init; }
    public required string Title { get; init; }
    public string? ChineseTitle { get; init; }
    public required string Description { get; init; }
    public required string Channel { get; init; }
    public string Author { get; init; } = "";
    public string SourceName { get; init; } = "Modrinth";
    public string? IconUrl { get; init; }
    public string? CoverUrl { get; init; }
    public long Downloads { get; init; }
    public DateTimeOffset? DateModified { get; init; }
    public string VersionRange { get; init; } = "";
    public List<string> Loaders { get; init; } = new();
    public List<string> Categories { get; init; } = new();
    public List<string> ChineseCategories { get; init; } = new();
    public List<string> Versions { get; init; } = new();
    public List<ExternalResourceLink> ExternalLinks { get; init; } = new();
}

public sealed record DiscoverSearchResponse(int TotalHits, List<DiscoverItem> Items);

public sealed record ModrinthVersionDownload(
    string VersionId,
    string VersionNumber,
    string FileName,
    string DownloadUrl,
    string? Sha1,
    List<string> RequiredDependencyProjectIds)
{
    public string? Sha512 { get; init; }
}

public sealed record ResourceInstallResult
{
    public bool IsSuccess { get; init; }
    public required string PrimaryFileName { get; init; }
    public required string TargetDirectory { get; init; }
    public bool HasChineseLang { get; init; } = true;
    public List<string> InstalledDependencies { get; init; } = new();
    public List<string> SkippedExistingDependencies { get; init; } = new();
    public string? Message { get; init; }
}

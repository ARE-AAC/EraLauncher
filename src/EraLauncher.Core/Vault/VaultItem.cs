namespace EraLauncher.Core.Vault;

public sealed record VaultItem
{
    public required string Kind { get; init; } // mod | shader | resourcepack | datapack | map | modpack
    public required string FileName { get; init; }
    public required string FilePath { get; init; }
    public long SizeBytes { get; init; }
    public DateTimeOffset AddedUtc { get; init; }
    public string DisplayName { get; init; } = "";
    public string? Loader { get; init; }
    public string? Version { get; init; }
    public string? McVersion { get; init; }
    public string? SourceUrl { get; init; }
    public bool HasChineseLang { get; init; }
}

public sealed record VaultSummary(int TotalCount, long TotalBytes, Dictionary<string, int> Counts);

public sealed record VaultDeployRef(string Kind, string FileName);

public sealed record VaultDeployReport(
    int InstalledCount,
    int SkippedCount,
    List<string> InstalledNames,
    List<string> Errors);

internal sealed record VaultMetaEntry
{
    public string? DisplayName { get; init; }
    public string? Loader { get; init; }
    public string? Version { get; init; }
    public string? McVersion { get; init; }
    public string? SourceUrl { get; init; }
    public DateTimeOffset AddedUtc { get; init; }
}


namespace EraLauncher.Core.Maintenance;

public sealed record InstanceStorageSummary(
    string InstanceId,
    string InstanceName,
    bool IsExternalManaged,
    string GameDir,
    long TotalBytes,
    long ModsBytes,
    long SavesBytes,
    long BackupsBytes,
    int WorldCount,
    int ModCount,
    int ShaderCount,
    int ResourcePackCount);

public sealed record InstanceContentItem(
    string Kind,
    string Name,
    long SizeBytes,
    bool Enabled,
    bool IsDirectory,
    DateTimeOffset LastModifiedUtc);

public sealed record UninstallInstanceResult(
    bool Deleted,
    bool RemovedFromDisk,
    long FreedBytes,
    string? SavesBackupPath);

public sealed record StorageOverview(
    long CacheBytes,
    long StoreBytes,
    long ModelBytes,
    long InstancesBytes,
    long TotalBytes,
    bool HasTranslationModel,
    int ManagedInstanceCount);

public sealed record StorageCleanupResult(
    string Target,
    long FreedBytes,
    int RemovedItems);

public sealed record ModDependencyInfo(
    string ModId,
    string VersionRange,
    bool Mandatory);

public sealed record InstalledModDetail(
    string FileName,
    string FilePath,
    long SizeBytes,
    bool Enabled,
    DateTimeOffset LastModifiedUtc,
    string Sha1,
    string Loader,
    string ModId,
    string DisplayName,
    string Version,
    string Authors,
    string License,
    string Description,
    string? HomepageUrl,
    string? IssueUrl,
    string? IconDataUrl,
    bool HasChineseLang,
    int LangKeyCount,
    IReadOnlyList<ModDependencyInfo> Dependencies,
    string? ModrinthUrl,
    string? McmodSearchUrl);

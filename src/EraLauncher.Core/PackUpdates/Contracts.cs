using EraLauncher.Core.Instances;

namespace EraLauncher.Core.PackUpdates;

public sealed record PackFile(string Path, string Sha256, long SizeBytes, string Url, string Mode = "managed",
    string[]? MirrorUrls = null);

public sealed record PackManifest(int SchemaVersion, string PackId, string Name, string Version, string McVersion,
    ModLoaderType LoaderType, string? LoaderVersion, DateTimeOffset PublishedAt, string Changelog,
    string MinLauncherVersion, string? DlcCatalogUrl, PackFile[] Files);

public sealed record PackUpdatePlan(string PackId, string Name, string? CurrentVersion, string Version,
    string McVersion, ModLoaderType LoaderType, string? LoaderVersion, string Changelog,
    string[] ToAdd, string[] ToUpdate, string[] ToRemove, string[] SkippedUserModified,
    long DownloadBytes, long SavedBytes, string Fingerprint)
{
    public bool HasUpdate => CurrentVersion != Version || ToAdd.Length + ToUpdate.Length + ToRemove.Length > 0;
}

public sealed record PackBackup(string Id, string? Version, string TargetVersion, DateTimeOffset CreatedAt);
public record PackProgress(string Stage, double Percent, string? Detail = null);

internal record PackMetadata(string? Source, string? PackId, string? Version, string? Catalog,
    string Mc, ModLoaderType Loader, string? LoaderVersion, string? VersionId)
{
    public static PackMetadata From(EraInstance i) => new(i.UpdateManifestUrl, i.PackId, i.PackVersion,
        i.DlcCatalogUrl, i.McVersion, i.LoaderType, i.LoaderVersion, i.VersionId);
}

internal record Ledger(string PackId, string Version, string? BackupId, Dictionary<string, string> Managed);
internal record Change(string Path, string? Before, string? After, bool Seed = false);
internal record Recovery(PackBackup Backup, PackMetadata Previous, Ledger? OldLedger, Change[] Changes);

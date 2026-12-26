using System.Text.Json.Serialization;
using EraLauncher.Core.Instances;

namespace EraLauncher.Core.Modpacks;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ModpackFormat
{
    ModrinthMrpack,
    McbbsHmcl,
    CurseForge,
    MultiMcPrism,
    Pcl2Package,
    ServerPackUnsupported,
    Unknown
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ExportTargetFormat
{
    UniversalOfflineZip,
    Pcl2LiteImport,
    Pcl2OfflineEulaSafe,
    ModrinthMrpack,
    CurseForgeZip,
    McbbsHmclZip,
    PrismMultiMcZip
}

public sealed record ModpackRemoteFile
{
    public required string RelativePath { get; init; }
    public List<string> DownloadUrls { get; init; } = new();
    public string? Sha1 { get; init; }
    public string? Sha512 { get; init; }
    public long? FileSize { get; init; }
    public int? CurseProjectId { get; init; }
    public int? CurseFileId { get; init; }
}

public sealed record UnifiedModpackPlan
{
    public required ModpackFormat Format { get; init; }
    public required string SourcePath { get; init; }
    public string Name { get; init; } = "未命名整合包";
    public string Version { get; init; } = "1.0.0";
    public string Author { get; init; } = "";
    public string Summary { get; init; } = "";
    public string McVersion { get; init; } = "1.21.1";
    public ModLoaderType LoaderType { get; init; } = ModLoaderType.Vanilla;
    public string? LoaderVersion { get; init; }
    public int RecommendedMemoryMb { get; init; } = 5120;
    public string? JvmArgs { get; init; }
    public string? OverridesRootInZip { get; init; }
    public string? ClientOverridesRootInZip { get; init; }
    public List<ModpackRemoteFile> RemoteFiles { get; init; } = new();
    public int OverrideEntryCount { get; init; }
    public bool HasOptiFineAddon { get; init; }
    public List<string> Warnings { get; init; } = new();
}

public sealed record ImportOptions
{
    public string? CustomInstanceName { get; init; }
    public int? OverrideMemoryMb { get; init; }
}

public sealed record ImportResult
{
    public required EraInstance Instance { get; init; }
    public required UnifiedModpackPlan Plan { get; init; }
    public int ExtractedFiles { get; init; }
    public int DownloadedRemoteFiles { get; init; }
    public List<string> Warnings { get; init; } = new();
}

public sealed record ExportOptions
{
    public required ExportTargetFormat TargetFormat { get; init; }
    public required string OutputZipPath { get; init; }
    public string? PackName { get; init; }
    public string PackVersion { get; init; } = "1.0.0";
    public string Author { get; init; } = "EraLauncher User";
    public bool IncludeSaves { get; init; } = false;
    public bool IncludeVanillaRuntimeForPersonalBackup { get; init; } = false;
}

public sealed record ExportReport
{
    public required string OutputZipPath { get; init; }
    public required ExportTargetFormat TargetFormat { get; init; }
    public int IncludedOverrideFiles { get; init; }
    public int MatchedRemoteMods { get; init; }
    public int BundledLocalMods { get; init; }
    public int StrippedPrivateFiles { get; init; }
    public long OutputSizeBytes { get; init; }
}

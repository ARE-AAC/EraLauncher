using System.Text.Json.Serialization;

namespace EraLauncher.Core.Instances;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ModLoaderType
{
    Vanilla,
    NeoForge,
    Forge,
    Fabric,
    Quilt
}

public sealed record EraThemeConfig
{
    public string? BackgroundImage { get; init; }
    public string? AccentColor { get; init; }
    public string? SurfaceTint { get; init; }
    public string? LogoImage { get; init; }
    public string? Tagline { get; init; }
}

public sealed record EraInstance
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string McVersion { get; init; } = "1.21.1";
    public ModLoaderType LoaderType { get; init; } = ModLoaderType.Vanilla;
    public string? LoaderVersion { get; init; }
    public required string MinecraftRootDir { get; init; }
    public required string GameDir { get; init; }
    public string? VersionId { get; init; }
    public bool IsExternalManaged { get; init; }
    public int MemoryMb { get; init; } = 5120;
    public string? JvmArgs { get; init; }
    public string? JavaPath { get; init; }
    public string? PackId { get; init; }
    public string? PackVersion { get; init; }
    public string? DlcCatalogUrl { get; init; }
    public string? UpdateManifestUrl { get; init; }
    public EraThemeConfig? Theme { get; init; }
    public DateTimeOffset CreatedUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastPlayedUtc { get; init; }
    public int ModCount { get; init; }
    public int ShaderCount { get; init; }
    public int ResourcePackCount { get; init; }
    public int DlcCount { get; init; }
}

public sealed record CreateInstanceRequest
{
    public required string Name { get; init; }
    public string McVersion { get; init; } = "1.21.1";
    public ModLoaderType LoaderType { get; init; } = ModLoaderType.Vanilla;
    public string? LoaderVersion { get; init; }
    public int MemoryMb { get; init; } = 5120;
    public string? JvmArgs { get; init; }
    public EraThemeConfig? Theme { get; init; }
}

public sealed record InstanceSettingsPatch
{
    public string? Name { get; init; }
    public int? MemoryMb { get; init; }
    public string? JvmArgs { get; init; }
    public string? JavaPath { get; init; }
    public string? UpdateManifestUrl { get; init; }
    public EraThemeConfig? Theme { get; init; }
}

using System.Text.Encodings.Web;
using System.Text.Json;

namespace EraLauncher.Core.Config;

public sealed record LauncherConfig
{
    // Personalization & UI
    public string UiLanguage { get; init; } = "zh-CN"; // zh-CN | zh-TW | en-US
    public string ThemeMode { get; init; } = "light";
    public string ThemePreset { get; init; } = "starlight"; // starlight | midnight | bohemia | meadow
    public string? CustomHeroBackgroundPath { get; init; }
    public int HeroDimStrength { get; init; } = 55; // 20..85
    public bool ShowMascotGuide { get; init; } = true;
    public bool EnableAnimations { get; init; } = true;

    // Download & Mirrors (Defaults to domestic BMCLAPI mirror for China; switchable to official for overseas)
    public string MirrorSource { get; init; } = "bmclapi"; // bmclapi | balanced | official
    public int DownloadConcurrency { get; init; } = 16; // 4..64
    public int DownloadTimeoutSec { get; init; } = 30;
    public bool AutoInstallModDependencies { get; init; } = true;
    public bool SkipExistingDependencies { get; init; } = true;
    public string? ProxyUrl { get; init; }

    // Game Launch & JVM (PCL-grade settings)
    public string? CustomDataDir { get; init; }
    public bool AutoSelectJava { get; init; } = true;
    public string? DefaultJavaPath { get; init; }
    public string MemoryAllocationMode { get; init; } = "auto"; // auto | manual
    public int DefaultMemoryMb { get; init; } = 5120;
    public int MinMemoryMb { get; init; } = 1024;
    public int GameWindowWidth { get; init; } = 1280;
    public int GameWindowHeight { get; init; } = 720;
    public bool StartFullscreen { get; init; }
    public string? CustomWindowTitle { get; init; }
    public string VersionIsolationMode { get; init; } = "all"; // all | modded | none
    public string LauncherActionAfterLaunch { get; init; } = "keep"; // keep | minimize | hide
    public string GameProcessPriority { get; init; } = "Normal"; // High | AboveNormal | Normal | BelowNormal
    public string GcPreset { get; init; } = "g1gc"; // g1gc | zgc | shenandoah | none
    public string? GlobalJvmArgs { get; init; }
    public bool SkipAssetVerification { get; init; }

    // Diagnostics, Multiplayer, Updates, Auth & Future M3
    public bool AutoOpenCrashAnalyzer { get; init; } = true;
    public bool RedactCrashReports { get; init; } = true;
    public bool ShutdownTerracottaOnExit { get; init; } = true;
    public bool CloseToTray { get; init; }
    public bool AutoCheckUpdates { get; init; } = true;
    public string UpdateRepository { get; init; } = "ARE-AAC/EraLauncher";
    public string? FeaturedMapsUrl { get; init; } = "https://raw.githubusercontent.com/ARE-AAC/EraLauncher/main/catalog/featured-maps.json";
    public string? FeaturedPacksUrl { get; init; } = "https://raw.githubusercontent.com/ARE-AAC/EraLauncher/main/catalog/featured-packs.json";
    public string? MicrosoftClientId { get; init; }
    public bool AutoTranslateShaders { get; init; } = true;
    public string? TranslationModelPath { get; init; }
    public string? TranslationServerPath { get; init; }
    public string TranslationEngine { get; init; } = "hy-mt1.5-1.8b";
    public string? ActiveInstanceId { get; init; }
    public string? ActiveAccountId { get; init; }
    public List<string> CustomNewsRssUrls { get; init; } = new();
}

public sealed class ConfigStore : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = EraJson.File;

    private readonly AppPaths _paths;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    private volatile LauncherConfig _current = new();
    internal event Action? Changed;
    public LauncherConfig Current
    {
        get => _current;
        private set
        {
            var previous = _current;
            _current = value;
            if (previous.UiLanguage != value.UiLanguage || previous.CloseToTray != value.CloseToTray)
                Changed?.Invoke();
        }
    }

    public ConfigStore(AppPaths paths)
    {
        _paths = paths;
    }

    public async Task<LauncherConfig> LoadAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            _paths.EnsureDirectories();
            if (!File.Exists(_paths.ConfigFile))
            {
                Current = new LauncherConfig();
                return Current;
            }

            try
            {
                await using var stream = File.OpenRead(_paths.ConfigFile);
                var cfg = await JsonSerializer.DeserializeAsync<LauncherConfig>(stream, JsonOptions, ct);
                if (cfg is null)
                {
                    Current = new LauncherConfig();
                    return Current;
                }
                // Migrate legacy "auto" mirror value cleanly to domestic-first "bmclapi"
                if (string.Equals(cfg.MirrorSource, "auto", StringComparison.OrdinalIgnoreCase))
                    cfg = cfg with { MirrorSource = "bmclapi" };
                Current = cfg;
                return cfg;
            }
            catch (JsonException)
            {
                TryBackupCorruptFile(_paths.ConfigFile);
                Current = new LauncherConfig();
                return Current;
            }
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveAsync(LauncherConfig config, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            _paths.EnsureDirectories();
            _ = Infrastructure.EraHttp.ExplicitProxy(config.ProxyUrl);
            ct.ThrowIfCancellationRequested();
            LocalFiles.Write(_paths.ConfigFile, JsonSerializer.Serialize(config, JsonOptions));
            Current = config;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private static void TryBackupCorruptFile(string path)
    {
        try
        {
            var bak = path + ".corrupt." + DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture) + ".bak";
            File.Copy(path, bak, overwrite: true);
        }
        catch { }
    }

    public void Dispose() => _ioLock.Dispose();
}

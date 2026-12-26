using System.Text.Encodings.Web;
using System.Text.Json;

namespace EraLauncher.Core.Config;

public sealed record LauncherConfig
{
    public string ThemeMode { get; init; } = "light";
    public string ThemePreset { get; init; } = "starlight"; // starlight | midnight | bohemia | meadow
    public string? CustomDataDir { get; init; }
    public string MirrorSource { get; init; } = "auto";
    public string? DefaultJavaPath { get; init; }
    public int DefaultMemoryMb { get; init; } = 5120;
    public string? MicrosoftClientId { get; init; }
    public bool AutoTranslateShaders { get; init; } = true;
    public string TranslationEngine { get; init; } = "hy-mt1.5-1.8b";
    public string? ActiveInstanceId { get; init; }
    public string? ActiveAccountId { get; init; }
    public List<string> CustomNewsRssUrls { get; init; } = new();
}

public sealed class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly AppPaths _paths;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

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
                return new LauncherConfig();
            }

            try
            {
                await using var stream = File.OpenRead(_paths.ConfigFile);
                var cfg = await JsonSerializer.DeserializeAsync<LauncherConfig>(stream, JsonOptions, ct);
                return cfg ?? new LauncherConfig();
            }
            catch (JsonException)
            {
                TryBackupCorruptFile(_paths.ConfigFile);
                return new LauncherConfig();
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
            var tmpFile = _paths.ConfigFile + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            var json = JsonSerializer.Serialize(config, JsonOptions);
            await File.WriteAllTextAsync(tmpFile, json, System.Text.Encoding.UTF8, ct);
            File.Move(tmpFile, _paths.ConfigFile, overwrite: true);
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
            var bak = path + ".corrupt." + DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmss") + ".bak";
            File.Copy(path, bak, overwrite: true);
        }
        catch { }
    }
}

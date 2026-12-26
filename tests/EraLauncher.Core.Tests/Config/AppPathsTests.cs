using EraLauncher.Core.Config;

namespace EraLauncher.Core.Tests.Config;

public sealed class AppPathsTests : IDisposable
{
    private readonly string _tempDir;

    public AppPathsTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "EraLauncherTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }

    [Fact]
    public void Resolve_UsesLocalData_WhenPortableFlagExists()
    {
        var baseDir = Path.Combine(_tempDir, "app");
        var localAppData = Path.Combine(_tempDir, "localAppData");
        Directory.CreateDirectory(baseDir);
        File.WriteAllText(Path.Combine(baseDir, "portable.flag"), "1");

        var paths = AppPaths.Resolve(baseDir, localAppData, isProtectedInstallDir: true);

        Assert.True(paths.IsPortable);
        Assert.Equal(Path.Combine(baseDir, "data"), paths.DataRoot);
        Assert.Equal(Path.Combine(baseDir, "data", "config.json"), paths.ConfigFile);
        Assert.Equal(Path.Combine(baseDir, "data", "accounts.dpapi.json"), paths.AccountsFile);
    }

    [Fact]
    public void Resolve_UsesLocalAppData_WhenInProtectedDirWithoutFlag()
    {
        var baseDir = Path.Combine(_tempDir, "ProgramFiles", "EraLauncher");
        var localAppData = Path.Combine(_tempDir, "localAppData");
        Directory.CreateDirectory(baseDir);

        var paths = AppPaths.Resolve(baseDir, localAppData, isProtectedInstallDir: true);

        Assert.False(paths.IsPortable);
        Assert.Equal(Path.Combine(localAppData, "EraLauncher", "data"), paths.DataRoot);
    }

    [Fact]
    public async Task ConfigStore_RoundTripsUnicodeAndDefaults()
    {
        var baseDir = Path.Combine(_tempDir, "波西米亚启动器测试");
        Directory.CreateDirectory(baseDir);
        File.WriteAllText(Path.Combine(baseDir, "portable.flag"), "1");
        var paths = AppPaths.Resolve(baseDir, _tempDir, isProtectedInstallDir: false);
        var store = new ConfigStore(paths);

        var initial = await store.LoadAsync();
        Assert.Equal("light", initial.ThemeMode);
        Assert.Equal("starlight", initial.ThemePreset);
        Assert.True(initial.AutoTranslateShaders);

        var updated = initial with
        {
            ThemeMode = "dark",
            ThemePreset = "bohemia",
            DefaultMemoryMb = 5120,
            CustomDataDir = @"D:\Games\波西米亚纪年",
            MicrosoftClientId = "test-client-id"
        };
        await store.SaveAsync(updated);

        var reloaded = await store.LoadAsync();
        Assert.Equal("dark", reloaded.ThemeMode);
        Assert.Equal("bohemia", reloaded.ThemePreset);
        Assert.Equal(5120, reloaded.DefaultMemoryMb);
        Assert.Equal(@"D:\Games\波西米亚纪年", reloaded.CustomDataDir);
        Assert.Equal("test-client-id", reloaded.MicrosoftClientId);
        Assert.False(File.Exists(paths.ConfigFile + ".tmp"));
    }
}

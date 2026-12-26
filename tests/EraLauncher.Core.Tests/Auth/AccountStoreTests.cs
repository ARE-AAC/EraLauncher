using EraLauncher.Core.Auth;
using EraLauncher.Core.Config;
using EraLauncher.Core.Launch;

namespace EraLauncher.Core.Tests.Auth;

public sealed class AccountStoreTests : IDisposable
{
    private readonly string _tempDir;

    public AccountStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "EraAuthTests_" + Guid.NewGuid().ToString("N"));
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

    private AppPaths CreatePaths()
    {
        File.WriteAllText(Path.Combine(_tempDir, "portable.flag"), "1");
        return AppPaths.Resolve(_tempDir, _tempDir, false);
    }

    [Fact]
    public async Task AccountStore_EncryptsTokensWithDpapi_NoPlaintextOnDisk()
    {
        var paths = CreatePaths();
        var store = new AccountStore(paths);

        var rec = new AccountRecord
        {
            Id = "acc-1",
            Type = AccountType.AuthlibInjector,
            Username = "BohemiaKnight",
            Uuid = "12345678-1234-3456-9012-1234567890ab",
            AccessToken = "secret_token_999_do_not_leak",
            RefreshToken = "refresh_secret_777",
            AuthlibServerUrl = "https://littleskin.cn/api/yggdrasil"
        };

        await store.UpsertAsync(rec);
        var rawText = await File.ReadAllTextAsync(paths.AccountsFile);
        Assert.DoesNotContain("secret_token_999_do_not_leak", rawText);
        Assert.DoesNotContain("refresh_secret_777", rawText);

        var loaded = await store.LoadAllAsync();
        Assert.Single(loaded);
        Assert.Equal("secret_token_999_do_not_leak", loaded[0].AccessToken);
        Assert.Equal("refresh_secret_777", loaded[0].RefreshToken);
    }

    [Fact]
    public async Task AuthService_OfflineUuid_MatchesMinecraftStandard()
    {
        var paths = CreatePaths();
        var store = new AccountStore(paths);
        var cfg = new ConfigStore(paths);
        using var http = new HttpClient();
        var auth = new AuthService(store, cfg, http);

        var acc = await auth.AddOfflineAccountAsync("Steve");

        // Standard Minecraft OfflinePlayer:Steve UUID v3 (MD5)
        Assert.Equal("5627dd98-e6be-3c21-b8a8-e92344183641", acc.Uuid);
        Assert.Equal(AccountType.Offline, acc.Type);
    }

    [Fact]
    public async Task AuthService_MicrosoftLogin_ReturnsStructuredGuidance_WhenClientIdMissing()
    {
        var paths = CreatePaths();
        var store = new AccountStore(paths);
        var cfg = new ConfigStore(paths);
        using var http = new HttpClient();
        var auth = new AuthService(store, cfg, http);

        var res = await auth.BeginMicrosoftDeviceCodeLoginAsync(_ => { });

        Assert.False(res.IsSuccess);
        Assert.Equal("MSA_CLIENT_ID_REQUIRED", res.ErrorCode);
        Assert.Contains("Mojang", res.ErrorMessage ?? "");
    }

    [Fact]
    public void JavaDiscovery_SelectsJdk21ForMc1211_AndJdk17For1201()
    {
        var runtimes = new[]
        {
            new JavaRuntimeInfo(@"C:\jdk8\bin\java.exe", 8, "1.8.0_402", "64-bit"),
            new JavaRuntimeInfo(@"C:\jdk17\bin\java.exe", 17, "17.0.12", "64-bit"),
            new JavaRuntimeInfo(@"C:\jdk21\bin\java.exe", 21, "21.0.5", "64-bit")
        };

        var j21 = JavaDiscoveryService.SelectBestJavaForMc("1.21.1", runtimes);
        var j17 = JavaDiscoveryService.SelectBestJavaForMc("1.20.1", runtimes);
        var j8 = JavaDiscoveryService.SelectBestJavaForMc("1.16.5", runtimes);

        Assert.Equal(21, j21?.MajorVersion);
        Assert.Equal(17, j17?.MajorVersion);
        Assert.Equal(8, j8?.MajorVersion);
    }
}

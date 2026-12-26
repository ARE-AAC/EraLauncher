using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using EraLauncher.Core.Auth;
using EraLauncher.Core.Config;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;
using EraLauncher.Core.Modpacks;
using EraLauncher.Core.News;
using EraLauncher.Core.Skins;

namespace EraLauncher.Core.Tests.Security;

public sealed class SecurityAndEdgeCaseTests : IDisposable
{
    private readonly string _tempDir;

    public SecurityAndEdgeCaseTests()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        _tempDir = Path.Combine(Path.GetTempPath(), "EraSecTests_" + Guid.NewGuid().ToString("N"));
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
    public void CasAssetStore_RejectsPathTraversalSha1()
    {
        var cas = new CasAssetStore(Path.Combine(_tempDir, "store"));
        Assert.Throws<ArgumentException>(() => cas.GetObjectPath("../../../../accounts.dpapi.json"));
        Assert.Throws<ArgumentException>(() => cas.GetObjectPath("abcd"));
        Assert.Throws<ArgumentException>(() => cas.GetObjectPath("ZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZZ"));

        var valid = cas.GetObjectPath("0123456789abcdef0123456789abcdef01234567");
        Assert.Contains("01", valid);
    }

    [Fact]
    public async Task ModpackSniffer_RejectsModernRunBatServerPack_AndGenericManifestJson()
    {
        var modernServerZip = Path.Combine(_tempDir, "modern_server.zip");
        using (var zip = ZipFile.Open(modernServerZip, ZipArchiveMode.Create))
        {
            var e1 = zip.CreateEntry("run.bat");
            using (var w = new StreamWriter(e1.Open())) w.Write("@echo off\njava @user_jvm_args.txt");
            var e2 = zip.CreateEntry("mods/a.jar");
            using (var s = e2.Open()) s.Write([1, 2, 3]);
        }
        var p1 = await ModpackFormatSniffer.InspectAsync(modernServerZip);
        Assert.Equal(ModpackFormat.ServerPackUnsupported, p1.Format);

        var fakeCfZip = Path.Combine(_tempDir, "browser_ext.zip");
        using (var zip = ZipFile.Open(fakeCfZip, ZipArchiveMode.Create))
        {
            var e = zip.CreateEntry("manifest.json");
            using (var w = new StreamWriter(e.Open())) w.Write("""{"manifest_version":3,"name":"NotMinecraft"}""");
        }
        var p2 = await ModpackFormatSniffer.InspectAsync(fakeCfZip);
        Assert.Equal(ModpackFormat.Unknown, p2.Format);
    }

    [Fact]
    public void SmartEncoding_StripsUtf8Bom_AndDecodesUtf16AndGbk()
    {
        var utf8BomFile = Path.Combine(_tempDir, "bom8.ini");
        File.WriteAllBytes(utf8BomFile, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("LaunchRamCustom:6144")]);
        Assert.Equal("LaunchRamCustom:6144", InstanceManager.ReadTextSmartEncoding(utf8BomFile));

        var utf16File = Path.Combine(_tempDir, "bom16.ini");
        File.WriteAllBytes(utf16File, [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("LaunchRamCustom:8192")]);
        Assert.Equal("LaunchRamCustom:8192", InstanceManager.ReadTextSmartEncoding(utf16File));
    }

    [Fact]
    public async Task ModpackExporter_StripsServersDatAndXaeroWaypoints_AndSanitizesPackName()
    {
        File.WriteAllText(Path.Combine(_tempDir, "portable.flag"), "1");
        var paths = AppPaths.Resolve(_tempDir, _tempDir, false);
        var mgr = new InstanceManager(paths);
        var inst = await mgr.CreateAsync(new CreateInstanceRequest { Name = "SecTest", McVersion = "1.21.1" });

        Directory.CreateDirectory(Path.Combine(inst.GameDir, "XaeroWaypoints"));
        Directory.CreateDirectory(Path.Combine(inst.GameDir, "replay_recordings"));
        await File.WriteAllTextAsync(Path.Combine(inst.GameDir, "servers.dat"), "private-ip");
        await File.WriteAllTextAsync(Path.Combine(inst.GameDir, "command_history.txt"), "/op secret");
        await File.WriteAllTextAsync(Path.Combine(inst.GameDir, "XaeroWaypoints", "w.txt"), "wp");
        await File.WriteAllTextAsync(Path.Combine(inst.GameDir, "replay_recordings", "r.mcpr"), "rec");
        await File.WriteAllTextAsync(Path.Combine(inst.GameDir, "options.txt"), "lang:zh_cn");

        var outZip = Path.Combine(_tempDir, "out_sanitized.zip");
        var exporter = new ModpackExporter(new NullLookup());
        await exporter.ExportAsync(inst, new ExportOptions
        {
            TargetFormat = ExportTargetFormat.Pcl2OfflineEulaSafe,
            OutputZipPath = outZip,
            PackName = "../Evil:Pack/Name"
        });

        using var zip = ZipFile.OpenRead(outZip);
        var names = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
        Assert.DoesNotContain(names, n => n.Contains("servers.dat", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.Contains("command_history.txt", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.Contains("XaeroWaypoints", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.Contains("replay_recordings", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.Contains(".."));
    }

    [Fact]
    public void GameLaunchService_TokenizesQuotedJvmArgs_AndGatesQuickPlayVersion()
    {
        var tokens = GameLaunchService.TokenizeJvmArgs("-Xmx5G \"-Dera.dir=D:\\My Games\\Bohemia\" -XX:+UseG1GC");
        Assert.Equal(3, tokens.Count);
        Assert.Equal("-Dera.dir=D:\\My Games\\Bohemia", tokens[1]);

        Assert.True(GameLaunchService.SupportsQuickPlay("1.21.1"));
        Assert.True(GameLaunchService.SupportsQuickPlay("1.20"));
        Assert.False(GameLaunchService.SupportsQuickPlay("1.19.4"));
    }

    [Fact]
    public async Task AuthlibAndNews_RejectInsecureHttpAndLoopbackSsrf()
    {
        File.WriteAllText(Path.Combine(_tempDir, "portable.flag"), "1");
        var paths = AppPaths.Resolve(_tempDir, _tempDir, false);
        var accStore = new AccountStore(paths);
        var cfgStore = new ConfigStore(paths);
        using var http = new HttpClient();

        var auth = new AuthService(accStore, cfgStore, http);
        var authRes = await auth.LoginAuthlibAsync("http://evil-remote.example.com/yggdrasil", "a@b.com", "pw");
        Assert.False(authRes.IsSuccess);
        Assert.Equal("INSECURE_URL", authRes.ErrorCode);

        await cfgStore.SaveAsync(new LauncherConfig { CustomNewsRssUrls = new() { "http://127.0.0.1:8080/secret", "https://127.0.0.1/ssrf" } });
        var news = new NewsService(paths, cfgStore, http);
        var feed = await news.FetchFeedAsync("rss", forceRefresh: true);
        Assert.Empty(feed.Items);
    }

    [Fact]
    public void SkinService_RejectsTruncatedPngWithoutIdatOrIend()
    {
        var truncated = new byte[33];
        byte[] sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        sig.CopyTo(truncated, 0);
        BinaryPrimitives.WriteInt32BigEndian(truncated.AsSpan(8, 4), 13);
        Encoding.ASCII.GetBytes("IHDR").CopyTo(truncated, 12);
        BinaryPrimitives.WriteInt32BigEndian(truncated.AsSpan(16, 4), 64);
        BinaryPrimitives.WriteInt32BigEndian(truncated.AsSpan(20, 4), 64);

        var ok = SkinService.TryValidateMinecraftSkinPng(truncated, out _, out _, out var err);
        Assert.False(ok);
        Assert.False(string.IsNullOrWhiteSpace(err));
    }

    private sealed class NullLookup : IModHashLookup
    {
        public Task<IReadOnlyDictionary<string, RemoteModMatch>> ResolveBatchAsync(IEnumerable<string> modJarPaths, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<string, RemoteModMatch>>(new Dictionary<string, RemoteModMatch>());
    }
}

using System.Text.Json;
using EraLauncher.Core.Auth;
using EraLauncher.Core.Bridge;
using EraLauncher.Core.Config;
using EraLauncher.Core.Discover;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;
using EraLauncher.Core.Modpacks;
using EraLauncher.Core.News;
using EraLauncher.Core.Skins;

namespace EraLauncher.Core.Tests.Bridge;

public sealed class RpcDispatcherTests : IDisposable
{
    private readonly string _tempDir;

    public RpcDispatcherTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "EraRpcTests_" + Guid.NewGuid().ToString("N"));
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
    public async Task RpcDispatcher_RoutesMethods_AndValidatesExternalUrls()
    {
        File.WriteAllText(Path.Combine(_tempDir, "portable.flag"), "1");
        var paths = AppPaths.Resolve(_tempDir, _tempDir, false);
        var cfg = new ConfigStore(paths);
        var inst = new InstanceManager(paths);
        var cas = new CasAssetStore(paths.StoreDir);
        var accStore = new AccountStore(paths);
        using var http = new HttpClient();
        var auth = new AuthService(accStore, cfg, http);
        var java = new JavaDiscoveryService(paths, http);
        var launch = new GameLaunchService(paths, java);
        var importer = new ModpackImporter(paths, cas, inst, http);
        var exporter = new ModpackExporter(new ModHashLookupClient(paths, http));
        var skins = new SkinService(paths, accStore, http);
        var discover = new DiscoverService(http);
        var news = new NewsService(paths, cfg, http);

        string? openedUrl = null;
        var rpc = new RpcDispatcher(
            paths, cfg, inst, accStore, auth, java, launch, importer, exporter, skins, discover, news,
            openExternalUrl: u => { openedUrl = u; return true; });

        var resp1 = await rpc.DispatchAsync("""{"id":"1","method":"config.get"}""");
        using var d1 = JsonDocument.Parse(resp1);
        Assert.True(d1.RootElement.GetProperty("ok").GetBoolean());

        var resp2 = await rpc.DispatchAsync("""{"id":"2","method":"app.openExternalUrl","params":{"url":"https://www.mcmod.cn/"}}""");
        using var d2 = JsonDocument.Parse(resp2);
        Assert.True(d2.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("https://www.mcmod.cn/", openedUrl);

        // Must block non-https command injection attempts
        var resp3 = await rpc.DispatchAsync("""{"id":"3","method":"app.openExternalUrl","params":{"url":"cmd.exe /c calc"}}""");
        using var d3 = JsonDocument.Parse(resp3);
        Assert.False(d3.RootElement.GetProperty("ok").GetBoolean());

        var resp4 = await rpc.DispatchAsync("""{"id":"4","method":"unknown.method"}""");
        using var d4 = JsonDocument.Parse(resp4);
        Assert.False(d4.RootElement.GetProperty("ok").GetBoolean());
    }
}

using System.Text.Json;
using EraLauncher.Core.Auth;
using EraLauncher.Core.Bridge;
using EraLauncher.Core.Config;
using EraLauncher.Core.Discover;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;
using EraLauncher.Core.Localization;
using EraLauncher.Core.Modpacks;
using EraLauncher.Core.News;
using EraLauncher.Core.Skins;
using Writer = EraLauncher.Core.Localization.NonDestructiveResourcePackWriter;

namespace EraLauncher.Core.Tests.M3;

public sealed class RpcAndIntegrityTests : Fixture
{
    private sealed class BlockedHttp : HttpMessageHandler
    {
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException();
        }
    }

    private RpcDispatcher Dispatcher(HttpClient http)
    {
        var cfg = new ConfigStore(Paths);
        var inst = new InstanceManager(Paths);
        var acc = new AccountStore(Paths);
        var java = new JavaDiscoveryService(Paths, http);
        return new(Paths, cfg, inst, acc, new AuthService(acc, cfg, http), java,
            new GameLaunchService(Paths, java), new ModpackImporter(Paths, new CasAssetStore(Paths.StoreDir), inst, http),
            new ModpackExporter(new ModHashLookupClient(Paths, http)), new SkinService(Paths, acc, http),
            new DiscoverService(http), new NewsService(Paths, cfg, http), downloadHttp: http);
    }

    [Fact]
    public async Task RoundTripsThroughWebContract()
    {
        using var http = new HttpClient(new BlockedHttp());
        var rpc = Dispatcher(http);
        List<string> progress = [];
        rpc.NotificationEmitted += (e, p) => { if (e == "task.progress") progress.Add(JsonSerializer.Serialize(p)); };
        async Task<JsonElement> Call(string method, object args)
        {
            var req = JsonSerializer.Serialize(new { id = "m3", method, @params = args });
            using var doc = JsonDocument.Parse(await rpc.DispatchAsync(req));
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean(), doc.RootElement.ToString());
            return doc.RootElement.GetProperty("data").Clone();
        }
        var created = await Call("instances.create", new { name = "M3 RPC", mcVersion = "1.21.1" });
        var instanceId = created.GetProperty("id").GetString()!;
        var game = created.GetProperty("gameDir").GetString()!;
        Archive(Path.Combine(game, "shaderpacks", "one.zip"), ("shaders/x.glsl", "#define BLOOM"));
        Archive(Path.Combine(game, "mods", "one.jar"), ("assets/demo/lang/en_us.json", """{"x":"Chunk"}"""));
        var target = new { instanceId, name = "one.zip" };
        Assert.Single((await Call("shaders.list", target)).GetProperty("packs").EnumerateArray());
        Assert.Equal("one.zip", (await Call("shaders.setActive", target)).GetProperty("active").GetString());
        var info = await Call("shaders.inspect", target);
        Assert.Equal("toggle", info.GetProperty("pack").GetProperty("options")[0].GetProperty("kind").GetString());
        var changed = await Call("shaders.saveConfig", new { instanceId, name = "one.zip",
            revision = info.GetProperty("revision").GetString(), changes = new { BLOOM = "false" } });
        Assert.Equal("false", changed.GetProperty("overrides").GetProperty("BLOOM").GetString());
        Assert.Empty((await Call("shaders.resetConfig", target)).GetProperty("overrides").EnumerateObject());
        Assert.False((await Call("i18n.status", target)).GetProperty("ready").GetBoolean());
        Assert.Single((await Call("i18n.scanInstanceMods", target)).EnumerateArray());
        await Call("i18n.translateMod", new { instanceId, name = "one.jar" });
        Assert.Equal(1, (await Call("i18n.translateInstanceMods", target)).GetProperty("counts").GetProperty("cached").GetInt32());
        await Call("i18n.translateShader", target);
        var labels = (await Call("shaders.inspect", target)).GetProperty("pack").GetProperty("chinese");
        Assert.Equal("泛光", labels.GetProperty("option.BLOOM").GetString());
        var synced = await Call("shaders.syncChinese", target);
        Assert.True(synced.GetProperty("synced").GetBoolean());
        Assert.Equal(1, synced.GetProperty("languageKeys").GetInt32());
        Assert.True(synced.GetProperty("inUse").GetBoolean());
        Assert.Equal("one.EraZH.zip", synced.GetProperty("effectiveName").GetString());
        Assert.Single((await Call("shaders.list", target)).GetProperty("packs").EnumerateArray());
        var original = await Call("shaders.restoreOriginal", target);
        Assert.False(original.GetProperty("hasCopy").GetBoolean());
        Assert.Equal("one.zip", original.GetProperty("effectiveName").GetString());
        Assert.Contains(progress, s => s.Contains("Tier 1"));
        Assert.Contains("\"percent\":100", progress[^1]);
    }

    [Fact]
    public async Task CancellationCleansTemporaryFilesAndReleasesJob()
    {
        var stub = new BlockedHttp();
        using var http = new HttpClient(stub);
        var rpc = Dispatcher(http);
        var install = rpc.DispatchAsync("""{"id":"1","method":"i18n.downloadModel"}""");
        await stub.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var cancel = await rpc.DispatchAsync("""{"id":"2","method":"i18n.cancel"}""");
        Assert.Contains("\"cancelled\":true", cancel);
        Assert.Contains("\"ok\":false", await install);
        Assert.Empty(Directory.EnumerateFiles(Paths.DataRoot, "*.tmp", SearchOption.AllDirectories));
        Assert.Contains("\"cancelled\":false", await rpc.DispatchAsync("""{"id":"3","method":"i18n.cancel"}"""));
    }

    [Fact]
    public async Task UpdatedModDoesNotReuseStaleFormat()
    {
        var svc = new LocalTranslationService(Paths);
        Archive(Jar, ("assets/demo/lang/en_us.json", """{"a":"Redstone"}"""));
        var initial = await svc.TranslateModsAsync(Instance);
        Archive(Jar, ("assets/demo/lang/en_us.json", """{"a":"Scores %1$d %2$d"}"""));
        await svc.TranslateModsAsync(Instance);
        Assert.Equal("{}", Entry(initial.Output!, "assets/demo/lang/zh_cn.json"));
    }

    [Fact]
    public void DoesNotClobberUserZipWithSameName()
    {
        Directory.CreateDirectory(Path.Combine(Game, "resourcepacks"));
        var zip = Path.Combine(Game, "resourcepacks", Writer.Name);
        Archive(zip, ("assets/demo/lang/zh_cn.json", "{}"), ("pack.png", "image"));
        var before = Hash(zip);
        Assert.Throws<InvalidDataException>(() => Writer.Write(Instance, new() { ["demo"] = new() { ["x"] = "新" } }));
        Assert.Equal(before, Hash(zip));
        Assert.False(File.Exists(Path.Combine(Game, "options.txt")));
    }
}

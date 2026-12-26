using System.Text.Json;
using EraLauncher.Core.Auth;
using EraLauncher.Core.Bridge;
using EraLauncher.Core.Discover;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;
using EraLauncher.Core.Modpacks;
using EraLauncher.Core.News;
using EraLauncher.Core.Skins;

namespace EraLauncher.Core.Tests.M4;

public sealed class RpcTests : PackFixture
{
    [Fact]
    public async Task WebContractThroughAllPackAndDlcRoutes()
    {
        var accounts = new AccountStore(Paths);
        var java = new JavaDiscoveryService(Paths, Client);
        var rpc = new RpcDispatcher(Paths, Config, Instances, accounts, new AuthService(accounts, Config, Client),
            java, new GameLaunchService(Paths, java), new ModpackImporter(Paths, new CasAssetStore(Paths.StoreDir), Instances, Client),
            new ModpackExporter(new ModHashLookupClient(Paths, Client)), new SkinService(Paths, accounts, Client),
            new DiscoverService(Client), new NewsService(Paths, Config, Client), downloadHttp: Client);
        var tasks = new List<JsonElement>();
        rpc.NotificationEmitted += (name, data) =>
        {
            if (name == "task.progress") tasks.Add(JsonSerializer.SerializeToElement(data, Json));
        };
        async Task<JsonElement> Call(string method, object args)
        {
            var result = await rpc.DispatchAsync(JsonSerializer.Serialize(new { id = "test", method, @params = args }));
            using var json = JsonDocument.Parse(result);
            Assert.True(json.RootElement.GetProperty("ok").GetBoolean(), result);
            return json.RootElement.GetProperty("data").Clone();
        }

        Publish("1.0", FileSpec("mods/a.jar", "old"));
        var installed = await Call("packUpdate.installFromManifest", new { source = Url });
        var instanceId = installed.GetProperty("id").GetString()!;
        var game = installed.GetProperty("gameDir").GetString()!;
        await Call("packUpdate.unbind", new { instanceId });
        await Call("packUpdate.bind", new { instanceId, source = Url });
        Publish("2.0", FileSpec("mods/a.jar", "new"));
        var preview = await Call("packUpdate.check", new { instanceId });
        Assert.Equal("mods/a.jar", preview.GetProperty("toUpdate")[0].GetString());
        var fingerprint = preview.GetProperty("fingerprint").GetString();
        await Call("packUpdate.apply", new { instanceId, fingerprint });
        var backups = await Call("packUpdate.listBackups", new { instanceId });
        await Call("packUpdate.rollback", new { instanceId, backupId = backups[0].GetProperty("id").GetString() });
        Assert.Equal("old", File.ReadAllText(Path.Combine(game, "mods/a.jar")));

        var item = Addon("world", 3);
        Send(Catalog, new { packId = "sample", schemaVersion = 1, items = new[] {item} });
        var dlcId = item.Id;
        await Call("dlc.syncCatalog", new { instanceId });
        var list = await Call("dlc.list", new { instanceId });
        Assert.Equal(3, list.GetProperty("catalog")[0].GetProperty("tier").GetInt32());
        await Call("dlc.enable", new { instanceId, dlcId });
        Put(game, "saves/test/level.dat", "data");
        await Call("dlc.bindSave", new { instanceId, dlcId, world = "test" });
        await Call("dlc.disable", new { instanceId, dlcId, worlds = new List<string> {"test"} });
        Assert.Equal("world/test", (await Call("dlc.listVault", new { instanceId }))[0].GetString());

        var publish = new { input = game, output = Path.Combine(Root,"publication"), baseUrl = "https://fixtures.test/",
            name = "Demo", packId = "sample", version = "3", dlcId = "story", tier = 1, loaderType = "Fabric" };
        var report = await Call("packPublish.buildManifest", publish);
        Assert.True(File.Exists(report.GetProperty("manifest").GetString()));
        Assert.Single(report.GetProperty("added").EnumerateArray());
        Assert.True(File.Exists((await Call("packPublish.buildDlc", publish)).GetProperty("bundle").GetString()));
        Assert.False((await Call("packUpdate.cancel", new { })).GetProperty("cancelled").GetBoolean());
        Assert.Contains(tasks, t => t.GetProperty("job").GetString() == "pack" && t.GetProperty("percent").GetDouble() == 100);
    }

    [Fact]
    public async Task RollbackRefusesToDestroyNewUserFile()
    {
        var i = await Install(FileSpec("mods/old.jar", "original"));
        Publish("2");
        await Apply(i);
        Put(i.GameDir, "mods/old.jar", "player");
        var id = (await Packs.ListBackups(i.Id)).Single().Id;
        await Assert.ThrowsAsync<IOException>(() => Packs.RollbackAsync(i.Id, id));
        Assert.Equal("player", Read(i, "mods/old.jar"));
        Assert.Equal("2", (await Instances.GetAsync(i.Id))!.PackVersion);
    }

    [Fact]
    public async Task JumpingBackAcrossTwoUpdatesRestoresOriginalAndRemovesNewFiles()
    {
        var i = await Install(FileSpec("mods/a.jar", "original"));
        Publish("2", FileSpec("mods/a.jar", "other"), FileSpec("mods/b.jar", "b"));
        await Apply(i);
        Publish("3", FileSpec("mods/a.jar", "third"), FileSpec("mods/b.jar", "b2"));
        await Apply(i);
        var backup = (await Packs.ListBackups(i.Id)).Last();
        await Packs.RollbackAsync(i.Id, backup.Id);
        Assert.Equal("original", Read(i, "mods/a.jar"));
        Assert.False(File.Exists(PathIn(i, "mods/b.jar")));
        Assert.Empty(await Packs.ListBackups(i.Id));
    }
}

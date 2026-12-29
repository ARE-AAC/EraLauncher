using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using EraLauncher.Core.Auth;
using EraLauncher.Core.Bridge;
using EraLauncher.Core.Config;
using EraLauncher.Core.Discover;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;
using EraLauncher.Core.Maps;
using EraLauncher.Core.Modpacks;
using EraLauncher.Core.News;
using EraLauncher.Core.Skins;
using EraLauncher.Core.Tests.M4;

namespace EraLauncher.Core.Tests.Maps;

public sealed class MapTests : PackFixture
{
    private const string MapUrl = "https://fixtures.test/world.zip";
    private const string Feed = "https://raw.githubusercontent.com/sample/maps/main/catalog.json";
    private readonly MapArchiveInstaller _installer = new();
    private MapCatalogService Service => new(Paths, Config, Client);
    private string Archive => Path.Combine(Root, "岛屿.zip");
    private string Saves => Path.Combine(Root, "saves");

    private static byte[] Level()
    {
        using var stream = new MemoryStream();
        using (var gzip = new GZipStream(stream, CompressionLevel.Fastest, true))
            gzip.Write([10, 0, 0, 10, 0, 4, 68, 97, 116, 97, 3, 0, 1, 120, 0, 0, 0, 2, 0, 0]);
        return stream.ToArray();
    }

    private static byte[] Zip(string prefix = "", string? extra = null, int attributes = 0,
        Encoding? encoding = null, byte[]? level = null)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true, encoding))
        {
            using (var output = zip.CreateEntry(prefix + "level.dat").Open()) output.Write(level ?? Level());
            using (var output = zip.CreateEntry(prefix + "region/测试.mca").Open()) output.Write("chunks"u8);
            if (extra != null) zip.CreateEntry(extra).ExternalAttributes = attributes;
        }
        return memory.ToArray();
    }

    private WorldEntry Import(byte[] zip, string? name = null)
    {
        File.WriteAllBytes(Archive, zip);
        return _installer.Install(Root, Archive, name, default);
    }

    private static FeaturedMap Item(byte[] payload) =>
        new("island", "岛屿", "test", "test", "1.21", "生存", MapUrl, Sha(payload), payload.Length, null, null, []);

    [Theory]
    [InlineData("", "岛屿")]
    [InlineData("世界/", "世界")]
    [InlineData("下载/世界/", "世界")]
    [InlineData("下载\\世界\\", "世界")]
    public void ImportsSupportedRoots(string prefix, string expected)
    {
        var world = Import(Zip(prefix));
        Assert.Equal(expected, world.Name);
        Assert.Equal("chunks", File.ReadAllText(Path.Combine(Saves, expected, "region", "测试.mca")));
        Assert.Equal(world.SizeBytes, Assert.Single(MapArchiveInstaller.List(Root, default)).SizeBytes);
    }

    [Fact]
    public void ChineseLegacyEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Assert.Equal("测试地图", Import(Zip("测试地图/", encoding: Encoding.GetEncoding("GB18030"))).Name);
        Assert.True(File.Exists(Path.Combine(Saves, "测试地图", "region", "测试.mca")));
    }

    [Fact]
    public void NeverOverwritesExistingWorld()
    {
        Put(Saves, "岛屿/level.dat", "user-owned");
        Assert.Equal("岛屿 (2)", Import(Zip()).Name);
        Assert.Equal("岛屿 (3)", Import(Zip()).Name);
        Assert.Equal("user-owned", File.ReadAllText(Path.Combine(Saves, "岛屿", "level.dat")));
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("A/../../data")]
    [InlineData(@"a\..\file")]
    [InlineData("D:/tmp/file")]
    [InlineData("/root")]
    [InlineData("aux.txt")]
    [InlineData("dir/CON")]
    [InlineData("lpt2.zip")]
    [InlineData("com¹")]
    [InlineData("dir/file:stream")]
    [InlineData("dir./file")]
    [InlineData("dir /file")]
    [InlineData("a//b")]
    [InlineData("S/LEVEL.DAT")]
    [InlineData("level.dat")]
    public void RejectsUnsafeOrAmbiguousNames(string extra)
    {
        Assert.Throws<InvalidDataException>(() => Import(Zip("s/", extra)));
        Assert.False(Directory.Exists(Saves));
    }

    [Theory]
    [InlineData(0xa000 << 16)]
    [InlineData((int)FileAttributes.ReparsePoint)]
    public void RejectsLinkEntries(int attributes)
        => Assert.Throws<InvalidDataException>(() => Import(Zip(extra: "link", attributes: attributes)));

    [Fact]
    public void RefusesDeclaredBombBeforeExtraction()
    {
        var zip = Zip();
        int offset = zip.AsSpan().IndexOf("PK\x01\x02"u8);
        BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(offset + 24), 0x80000001);
        Assert.Throws<InvalidDataException>(() => Import(zip));
        Assert.False(Directory.Exists(Saves));
    }

    [Fact]
    public void InvalidNbtDoesNotLeaveStage()
    {
        Assert.Throws<InvalidDataException>(() => Import(Zip(level: [1, 2, 3])));
        Assert.Empty(Directory.GetDirectories(Root, ".era-map-*"));
        Assert.False(Directory.Exists(Saves));
    }

    [Fact]
    public void MissingRootIsNotInstalled()
        => Assert.Throws<InvalidDataException>(() => Import(Zip("a/b/c/")));

    [Fact]
    public void RejectsNameFromOutsideSaves()
        => Assert.Throws<InvalidDataException>(() => Import(Zip(), "../x"));

    [Fact]
    public void BackupOmitsLocksAndCanBeImported()
    {
        var world = Import(Zip());
        Put(Saves, world.Name + "/session.lock", "private");
        var dest = Path.Combine(Root, "export.zip");
        MapArchiveInstaller.Backup(Root, world.Name, dest, default);
        using (var zip = ZipFile.OpenRead(dest))
        {
            Assert.NotNull(zip.GetEntry("level.dat"));
            Assert.Null(zip.GetEntry("session.lock"));
        }
        Assert.Equal("export", _installer.Install(Root, dest, null, default).Name);
        Assert.Throws<IOException>(() => MapArchiveInstaller.Backup(Root, world.Name, dest, default));
        Assert.Throws<IOException>(() => MapArchiveInstaller.Backup(Root, world.Name, Path.Combine(Saves, world.Name, "x.zip"), default));
        Assert.Throws<InvalidDataException>(() => MapArchiveInstaller.Backup(Root, "..", dest, default));
    }

    [Fact]
    public async Task CachedForTenMinutesWithOfflineFallbackAndSourceIsolation()
    {
        await Config.SaveAsync(new LauncherConfig { FeaturedMapsUrl = Feed });
        Send(Feed, new MapCatalog(1, [Item(Zip())]));
        var service = Service;
        Assert.Single((await service.FeaturedAsync(false, default)).Maps);
        Assert.Equal(6, Mock.Calls.Count);
        Assert.StartsWith("https://edgeone.gh-proxy.org/", Mock.Calls[0]);
        Mock.Data.Clear();
        Assert.Single((await service.FeaturedAsync(false, default)).Maps);
        Assert.Equal(6, Mock.Calls.Count);
        File.SetLastWriteTimeUtc(Assert.Single(Directory.GetFiles(Paths.CacheDir, "maps-*.json")), DateTime.UtcNow.AddMinutes(-11));
        Assert.Single((await service.FeaturedAsync(false, default)).Maps);
        Assert.Equal(12, Mock.Calls.Count);
        await Config.SaveAsync(new LauncherConfig { FeaturedMapsUrl = "" });
        Assert.Empty((await service.FeaturedAsync(true, default)).Maps);
        Assert.Equal(12, Mock.Calls.Count);
        await Config.SaveAsync(new LauncherConfig { FeaturedMapsUrl = Feed + ".new" });
        Assert.Empty((await service.FeaturedAsync(false, default)).Maps);
    }

    [Fact]
    public void SchemaAndHashAreRequired()
    {
        var map = Item(Zip());
        Assert.Throws<InvalidDataException>(() => MapCatalogService.Validate(new(2, [])));
        Assert.Throws<InvalidDataException>(() => MapCatalogService.Validate(new(1, [map, map])));
        Assert.Throws<InvalidDataException>(() => MapCatalogService.Validate(new(1, [map with { Sha256 = "bad" }])));
        Assert.Throws<InvalidDataException>(() => MapCatalogService.Validate(new(1, [map with { DownloadUrl = "http://host/file" }])));
    }

    [Fact]
    public async Task BrokenDownloadLeavesNoWorldOrZip()
    {
        Mock.Data[MapUrl] = Zip();
        await Assert.ThrowsAsync<InvalidDataException>(() => Service.InstallAsync(_installer, Root, new(MapUrl, "bad", new string('a', 64)), default));
        await Assert.ThrowsAsync<InvalidDataException>(() => Service.InstallAsync(_installer, Root, new(MapUrl, SizeBytes: 2), default));
        Assert.Empty(Directory.GetFiles(Paths.CacheDir, "map-*.zip"));
        Assert.False(Directory.Exists(Saves));
    }

    [Fact]
    public async Task MapRoutesWithOfflineTransport()
    {
        using var accounts = new AccountStore(Paths);
        var java = new JavaDiscoveryService(Paths, Client);
        var rpc = new RpcDispatcher(Paths, Config, Instances, accounts, new AuthService(accounts, Config, Client),
            java, new GameLaunchService(Paths, java), new ModpackImporter(Paths, new CasAssetStore(Paths.StoreDir), Instances, Client),
            new ModpackExporter(new ModHashLookupClient(Paths, Client)), new SkinService(Paths, accounts, Client),
            new DiscoverService(Client), new NewsService(Paths, Config, Client), downloadHttp: Client);
        async Task<JsonElement> Call(string method, object args)
        {
            var json = await rpc.DispatchAsync(JsonSerializer.Serialize(new { id = "map", method, @params = args }));
            using var doc = JsonDocument.Parse(json);
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean(), json);
            return doc.RootElement.GetProperty("data").Clone();
        }
        var instance = await Install();
        var instanceId = instance.Id;
        await Config.SaveAsync(new LauncherConfig { FeaturedMapsUrl = Feed, MirrorSource = "official" });
        var bytes = Zip("wrapper/world/");
        File.WriteAllBytes(Archive, bytes);
        Mock.Data[MapUrl] = bytes;
        Send(Feed, new MapCatalog(1, [Item(bytes)]));
        var feed = await Call("maps.featured", new { });
        Assert.Equal("island", feed.GetProperty("maps")[0].GetProperty("id").GetString());
        await Call("maps.importZip", new { instanceId, path = Archive });
        await Call("maps.installFromUrl", new { instanceId, url = MapUrl, sha256 = Sha(bytes), sizeBytes = bytes.Length, name = "world" });
        Assert.Equal(2, (await Call("maps.listInstalled", new { instanceId })).GetArrayLength());
        string outputPath = Path.Combine(Root, "rpc.zip");
        await Call("maps.backupWorld", new { instanceId, world = "world", outputPath });
        Assert.True(File.Exists(outputPath));
        Assert.False(File.Exists(PathIn(instance, ".era-dlc/state.json")));
        Assert.True(File.Exists(PathIn(instance, ".era-pack/ledger.json")));
    }

    [Fact]
    public void ShippedFeaturedMapsCatalogPassesValidation()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "EraLauncher.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var path = Path.Combine(dir!.FullName, "catalog", "featured-maps.json");
        var catalog = MapCatalogService.Validate(EraLauncher.Core.Infrastructure.EraJson.Read<MapCatalog>(File.ReadAllText(path)));
        Assert.NotEmpty(catalog.Maps);
    }

    private static readonly string[] SampleMcVersion = ["1.21.1"];

    [Fact]
    public async Task OnlineMapSearchTranslatesChineseAndParsesCurseForgeWorlds()
    {
        Assert.Equal("skyblock", OnlineMapSearchService.TranslateQuery("空岛"));
        Assert.Equal("oneblock 1.21", OnlineMapSearchService.TranslateQuery("单方块 1.21"));

        var searchUrl = $"{OnlineMapSearchService.McimBase}/mods/search?gameId=432&classId=17&index=0&pageSize=12&sortField=6&sortOrder=desc&searchFilter=skyblock&categoryId=253&gameVersion=1.21.1";
        Send(searchUrl, new
        {
            pagination = new { totalCount = 6860 },
            data = new object[]
            {
                new
                {
                    id = 307740,
                    name = "Oneblock Sky",
                    summary = "Classic island survival",
                    slug = "oneblock-sky",
                    downloadCount = 11010430,
                    dateModified = "2026-12-20T00:00:00Z",
                    authors = new[] { new { name = "Crimson" } },
                    logo = new { thumbnailUrl = "https://media.forgecdn.net/icon.png" },
                    links = new { websiteUrl = "https://www.curseforge.com/minecraft/worlds/oneblock-sky" },
                    categories = new[] { new { name = "Survival" } },
                    latestFiles = new[]
                    {
                        new { fileName = "Oneblock.zip", fileLength = 123456L, downloadUrl = "https://edge.forgecdn.net/files/1/2/Oneblock.zip", gameVersions = SampleMcVersion }
                    }
                },
                new
                {
                    id = 674973,
                    name = "OptOut World",
                    summary = "No direct link",
                    slug = "optout-world",
                    downloadCount = 5000,
                    dateModified = "2026-12-21T00:00:00Z",
                    authors = new[] { new { name = "AuthorB" } },
                    links = new { websiteUrl = "https://www.curseforge.com/minecraft/worlds/optout-world" },
                    categories = new[] { new { name = "Parkour" } },
                    latestFiles = new[]
                    {
                        new { fileName = "OptOut.zip", fileLength = 5000L, downloadUrl = (string?)null, gameVersions = SampleMcVersion }
                    }
                }
            }
        });

        var filesUrl = $"{OnlineMapSearchService.McimBase}/mods/307740/files?pageSize=25&gameVersion=1.21.1";
        Send(filesUrl, new
        {
            data = new[]
            {
                new { id = 9991, displayName = "Oneblock v4.3", fileName = "Oneblock.zip", fileLength = 123456L, fileDate = "2026-12-20T00:00:00Z", gameVersions = SampleMcVersion, downloadUrl = "https://edge.forgecdn.net/files/1/2/Oneblock.zip" }
            }
        });

        var service = new OnlineMapSearchService(Client, Paths);
        var result = await service.SearchAsync(new OnlineMapQuery("空岛", null, 253, "1.21.1", "downloads", 1, 12, ForceLive: true), default);
        Assert.Equal(6860, result.TotalCount);
        Assert.Single(result.Items); // OneBlock/SkyBlock noise filtered out for non-skyblock categoryId=253 (survival)
        Assert.Equal("OptOut World", result.Items[0].Name);
        Assert.Null(result.Items[0].DirectDownloadUrl);

        // Second identical search hits in-memory/disk cache
        var cached = await service.SearchAsync(new OnlineMapQuery("空岛", null, 253, "1.21.1", "downloads", 1, 12, ForceLive: true), default);
        Assert.Single(cached.Items);
        Assert.Single(Mock.Calls);

        var files = await service.ListFilesAsync(307740, "1.21.1", default);
        Assert.Single(files);
        Assert.Equal(9991, files[0].FileId);
    }

    private static readonly string[] SeedCategories = ["skyblock", "survival", "adventure", "creation", "parkour", "puzzle", "horror", "modded"];

    [Fact]
    public async Task EmbeddedSeedCoversAllEightCategoriesAndServesFallbackWhenMirrorFails()
    {
        var service = new OnlineMapSearchService(Client, Paths);
        foreach (var key in SeedCategories)
        {
            var res = await service.SearchAsync(new OnlineMapQuery(CategoryKey: key), default);
            Assert.True(res.Items.Length >= 6, $"Category {key} had only {res.Items.Length} seed maps.");
            if (key != "skyblock")
                Assert.DoesNotContain(res.Items, m => m.Name.Contains("Oneblock", StringComparison.OrdinalIgnoreCase));
        }

        // Force live on empty mock (simulated 522/404) -> cleanly falls back to matching category seed instead of throwing
        var fallback = await service.SearchAsync(new OnlineMapQuery(CategoryKey: "creation", ForceLive: true), default);
        Assert.True(fallback.IsFallback);
        Assert.NotEmpty(fallback.Items);
    }
}

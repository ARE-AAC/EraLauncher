using EraLauncher.Core.Config;
using EraLauncher.Core.PackUpdates;

namespace EraLauncher.Core.Tests.M4;

public sealed class FeaturedPackTests : PackFixture
{
    private const string CatalogUrl = "https://raw.githubusercontent.com/ARE-AAC/EraLauncher/main/catalog/featured-packs.json";

    [Fact]
    public async Task LoadsCatalogWithMirrorFallbackAndCachesOffline()
    {
        await Config.SaveAsync(new LauncherConfig { MirrorSource = "bmclapi", FeaturedPacksUrl = CatalogUrl });
        var payload = new FeaturedPackCatalog(1, DateTimeOffset.UtcNow,
        [
            new("bohemia-chronicles", "波西米亚纪年", "低魔中世纪", "简介", "ARE-AAC", "1.0.0",
                "1.21.1", "NeoForge", "21.1.268", 231, 6, "ARE-AAC/BohemiaChronicles-Pack",
                "https://github.com/ARE-AAC/BohemiaChronicles-Pack",
                "https://raw.githubusercontent.com/ARE-AAC/BohemiaChronicles-Pack/main/cover.jpg",
                "旗舰主推", ["低魔中世纪", "增量更新"])
        ]);
        Send(CatalogUrl, payload);

        var service = new FeaturedPackCatalogService(Paths, Config, Client);
        var loaded = await service.GetAsync(forceRefresh: true);
        Assert.Single(loaded.Packs);
        Assert.Equal("bohemia-chronicles", loaded.Packs[0].Id);
        Assert.StartsWith("https://edgeone.gh-proxy.org/", Mock.Calls[0]);

        // Cached within 10 minutes without hitting network again
        Mock.Calls.Clear();
        var cached = await service.GetAsync(forceRefresh: false);
        Assert.Single(cached.Packs);
        Assert.Empty(Mock.Calls);

        // Falls back to last known good cache if upstream goes offline
        Mock.Data.Clear();
        var offline = await service.GetAsync(forceRefresh: true);
        Assert.Single(offline.Packs);
    }

    [Fact]
    public async Task EmptyCatalogUrlDisablesFeaturedSection()
    {
        await Config.SaveAsync(new LauncherConfig { FeaturedPacksUrl = "" });
        var service = new FeaturedPackCatalogService(Paths, Config, Client);
        var result = await service.GetAsync(forceRefresh: true);
        Assert.Empty(result.Packs);
        Assert.Empty(Mock.Calls);
    }

    [Fact]
    public void RejectsUnsafeOrDuplicateFeaturedEntries()
    {
        var badHttp = new FeaturedPackCatalog(1, DateTimeOffset.UtcNow,
            [new("demo", "Demo", "", "", "a", "1.0", "1.21.1", "NeoForge", null, 10, 4, "http://insecure.example/pack.json")]);
        Assert.Throws<InvalidDataException>(() => FeaturedPackCatalogService.Validate(badHttp));

        var duplicate = new FeaturedPackCatalog(1, DateTimeOffset.UtcNow,
        [
            new("demo", "Demo 1", "", "", "a", "1.0", "1.21.1", "NeoForge", null, 10, 4, "owner/repo"),
            new("DEMO", "Demo 2", "", "", "a", "1.0", "1.21.1", "NeoForge", null, 10, 4, "owner/repo2")
        ]);
        Assert.Throws<InvalidDataException>(() => FeaturedPackCatalogService.Validate(duplicate));
    }
}

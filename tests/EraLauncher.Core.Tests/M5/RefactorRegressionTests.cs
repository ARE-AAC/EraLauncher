using System.Text.Json;
using EraLauncher.Core.Bridge;
using EraLauncher.Core.Composition;
using EraLauncher.Core.Discover;
using EraLauncher.Core.Infrastructure;
using EraLauncher.Core.Tests.M4;
using EraLauncher.Core.Updates;

namespace EraLauncher.Core.Tests.M5;

public sealed class RefactorRegressionTests : PackFixture
{
    [Theory]
    [InlineData("https://github.com/sample/repo", "balanced", 6)]
    [InlineData("https://raw.githubusercontent.com/sample/repo/main/pack.json", "bmclapi", 6)]
    [InlineData("https://github.com/sample/repo", "official", 1)]
    [InlineData("https://github.com.example.org/sample/repo", "balanced", 1)]
    [InlineData("https://piston-meta.mojang.com/mc/game/version_manifest_v2.json", "bmclapi", 2)]
    public void PolicyRetainsDirectOrigin(string url, string mode, int count)
    {
        var result = MirrorPolicy.Sources(url, mode);
        Assert.Equal(count, result.Length);
        Assert.Equal(url, result[^1]);
        if (count > 1) Assert.NotEqual(url, result[0]);
    }

    [Theory]
    [InlineData("http://example.org/world")]
    [InlineData("file:///tmp/world")]
    [InlineData("https://userid@example.org")]
    [InlineData("../relative")]
    public void RefusesUnsafeUrlBeforeRequest(string url)
        => Assert.Throws<InvalidDataException>(() => MirrorPolicy.Https(url));

    [Fact]
    public async Task AtomicDownloadsKeepPriorBytesOnChecksumFailure()
    {
        var dest = Path.Combine(Root, "old.zip");
        File.WriteAllText(dest, "previous");
        Mock.Data[Url] = "bad"u8.ToArray();
        var downloads = new ResilientDownloadClient(Client);
        await Assert.ThrowsAsync<InvalidDataException>(() => downloads.DownloadAsync(
            [("primary", Url)], Sha("expected"u8.ToArray()), dest, 100, 1, (_, _) => { }, default));
        Assert.Equal("previous", File.ReadAllText(dest));
        Assert.Empty(Directory.GetFiles(Root, "*.tmp"));
    }

    [Fact]
    public async Task MirrorChecksumFailureRetriesDirect()
    {
        Mock.Data[Url] = "bad"u8.ToArray();
        Mock.Data[Catalog] = "valid"u8.ToArray();
        var dest = Path.Combine(Root, "ok.zip");
        await new ResilientDownloadClient(Client).DownloadAsync([("mirror", Url), ("direct", Catalog)],
            Sha(Mock.Data[Catalog]), dest, 5, 1, (_, _) => { }, default);
        Assert.Equal("valid", File.ReadAllText(dest));
        Assert.Equal(2, Mock.Calls.Count);
    }

    [Fact]
    public async Task CancellationDoesNotRetryOrPublish()
    {
        using var cancel = new CancellationTokenSource();
        Mock.Trigger = _ => cancel.Cancel();
        var dest = Path.Combine(Root, "cancel.zip");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ResilientDownloadClient(Client).DownloadAsync(
            [("first", Url), ("second", Catalog)], null, dest, 100, 1, (_, _) => { }, cancel.Token));
        Assert.False(File.Exists(dest));
        Assert.Single(Mock.Calls);
    }

    [Fact]
    public async Task OldConfigurationMigratesWithoutLosingChoices()
    {
        File.WriteAllText(Paths.ConfigFile, """{"mirrorSource":"official","activeAccountId":"A","activeInstanceId":"B","defaultMemoryMb":6144}""");
        var cfg = await Config.LoadAsync();
        Assert.Equal("zh-CN", cfg.UiLanguage);
        Assert.EndsWith("/catalog/featured-maps.json", cfg.FeaturedMapsUrl);
        await Config.SaveAsync(cfg with { FeaturedMapsUrl = "", UiLanguage = "en-US" });
        var saved = await Config.LoadAsync();
        Assert.Equal("en-US", saved.UiLanguage);
        Assert.Equal("A", saved.ActiveAccountId);
        Assert.Equal("B", saved.ActiveInstanceId);
        Assert.Equal(6144, saved.DefaultMemoryMb);
        Assert.Equal("official", saved.MirrorSource);
        Assert.Equal("", saved.FeaturedMapsUrl);
    }

    [Fact]
    public void JsonKeepsChineseAndRejectsEmptyPayloads()
    {
        Assert.Equal("""{"displayName":"纪元"}""", JsonSerializer.Serialize(new { DisplayName = "纪元" }, EraJson.Web));
        Assert.Throws<InvalidDataException>(() => EraJson.Read<object>("null"));
        Assert.Throws<InvalidDataException>(() => EraJson.Read<object>("{"));
        Assert.True(EraJson.Web.IsReadOnly);
    }

    [Fact]
    public async Task UnknownRoutesPreserveLegacyErrorEnvelope()
    {
        using var graph = EraServices.Create(Paths, new NativeDialogHooks());
        using var doc = JsonDocument.Parse(await graph.Dispatcher.DispatchAsync("""{"id":"7","method":"unknown"}"""));
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("7", doc.RootElement.GetProperty("id").GetString());
        Assert.Contains("unknown", doc.RootElement.GetProperty("error").GetString());
        Assert.Equal(-32601, doc.RootElement.GetProperty("code").GetInt32());
        Assert.Equal("0.8.11", UpdateService.CurrentVersion);
    }

    [Fact]
    public async Task DiscoveryFacadeReusesCachedVersionCatalog()
    {
        const string url = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
        Send(url, new
        {
            latest = new { release = "1.21", snapshot = "24w01a" },
            versions = new[] { new { id = "1.21", type = "release", releaseTime = "2024-06-13T00:00:00Z" } }
        });
        var service = new DiscoverService(Client);
        var first = await service.GetMinecraftVersionManifestAsync(preferOfficial: true);
        Assert.Equal("1.21", Assert.Single(first.Releases).Id);
        Assert.Same(first, await service.GetMinecraftVersionManifestAsync());
        Assert.Single(Mock.Calls);
    }
}

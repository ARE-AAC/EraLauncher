using System.IO.Compression;
using System.Text.Json;
using EraLauncher.Core.Dlc;
using EraLauncher.Core.Modpacks;
using EraLauncher.Core.PackUpdates;

namespace EraLauncher.Core.Tests.M4;

public sealed class PublisherTests : PackFixture
{
    private PublishRequest Request => new(Path.Combine(Root,"input"), Path.Combine(Root, "out"), "sample", "Demo", "1.0",
        "https://github.com/owner/repo/releases/download/v1/", DlcCatalogUrl: Catalog);
    private static T Parse<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    private sealed class Lookup : IModHashLookup
    {
        public Task<IReadOnlyDictionary<string, RemoteModMatch>> ResolveBatchAsync(IEnumerable<string> paths, CancellationToken ct)
            => Task.FromResult<IReadOnlyDictionary<string, RemoteModMatch>>(paths.ToDictionary(p => p, p =>
                new RemoteModMatch { FilePath = p, Sha1 = "", Sha512 = "", DownloadUrl = "https://cdn.modrinth.com/data/public.jar" }));
    }

    [Fact]
    public async Task FiltersPrivateDataAndCreatesFullThenIncrementalAssets()
    {
        var request = Request;
        var source = request.Input;
        foreach (var p in new[] { "saves/private/level.dat", "logs/latest.log", "screenshots/picture.png", "config/DistantHorizons.sqlite",
            "essential/data", "PCL/user", "XaeroWaypoints/home", "accounts.json", "launcher_profiles.json", ".era-backups/save",
            "resourcepacks/EraAutoChinese.zip", "servers.dat", "config/password.txt", ".era-dlc/vault_saves/world/world.dat" })
            Put(source, p, "private");
        Put(source, "mods/a.jar", "a");
        Put(source, "options.txt", "options");
        Put(source, "kubejs/start.js", "old");
        var service = new PackPublisherService();
        var report = await service.BuildManifestAsync(request);
        Assert.Equal(3, report.Added.Length);
        Assert.True(report.PrivateSkipped >= 12);
        Assert.Equal(4, report.UploadFiles);
        var manifest = Parse<PackManifest>(report.Manifest);
        Assert.Equal(3, manifest.Files.Length);
        Assert.Equal("seed-only", manifest.Files.Single(f => f.Path == "options.txt").Mode);
        foreach (var file in manifest.Files)
        {
            var asset = Path.Combine(Path.GetDirectoryName(report.Manifest)!, file.Sha256 + ".bin");
            Assert.Equal(file.Sha256, Sha(File.ReadAllBytes(asset)));
            Mock.Data[file.Url] = File.ReadAllBytes(asset);
        }
        File.Delete(Path.Combine(source, "mods/a.jar"));
        Put(source, "mods/b.jar", "b");
        Put(source, "kubejs/start.js", "new");
        var delta = await service.BuildManifestAsync(request with { Version = "2", Previous = report.Manifest, BaseUrl = "https://fixtures.test/v2/" });
        Assert.Equal(["mods/b.jar"], delta.Added);
        Assert.Equal(["kubejs/start.js"], delta.Updated);
        Assert.Equal(["mods/a.jar"], delta.Removed);
        Assert.Equal(3, delta.UploadFiles);
        var updated = Parse<PackManifest>(delta.Manifest);
        foreach (var file in updated.Files.Where(x => x.Url.Contains("/v2/")))
            Mock.Data[file.Url] = File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(delta.Manifest)!, file.Sha256 + ".bin"));
        Send(Url, updated);
        var i = await Packs.InstallFromManifestAsync(Url);
        Assert.Equal("options", Read(i, "options.txt"));
        Assert.Equal("new", Read(i, "kubejs/start.js"));
    }

    [Fact]
    public async Task PublicModsUseCdnNotUploadPayload()
    {
        Put(Request.Input, "mods/public.jar", "upstream");
        var report = await new PackPublisherService(new Lookup()).BuildManifestAsync(Request with { Modrinth = true });
        var file = Assert.Single(Parse<PackManifest>(report.Manifest).Files);
        Assert.StartsWith("https://cdn.modrinth.com/", file.Url);
        Assert.Equal(1, report.PublicHits);
        Assert.Equal(1, report.UploadFiles);
    }

    [Fact]
    public async Task DlcPackageRoundTripsThroughVerifiedInstaller()
    {
        Put(Request.Input, "saves/world/level.dat", "private");
        Put(Request.Input, "datapacks/story.zip", "story");
        var report = new PackPublisherService().BuildDlc(Request with { DlcId = "story", Tier = 1 });
        var item = Assert.Single(Parse<DlcCatalog>(report.Manifest).Items);
        Assert.Equal(Sha(File.ReadAllBytes(report.Bundle)), item.Sha256);
        using var zip = ZipFile.OpenRead(report.Bundle);
        Assert.Equal("datapacks/story.zip", Assert.Single(zip.Entries).FullName);
        var inst = await Install();
        Mock.Data[item.ArchiveUrl] = File.ReadAllBytes(report.Bundle);
        await Sync(inst, item);
        await Dlc.EnableAsync(inst.Id, "story");
        Assert.Equal("story", Read(inst, "datapacks/story.zip"));
    }

    [Fact]
    public async Task ConfigFilesUpdateWhenUntouchedAndStayProtectedWhenEditedByPlayer()
    {
        var req = Request;
        Put(req.Input, "config/balance.toml", "boss_hp = 100");
        Put(req.Input, "config/custom.toml", "hud_scale = 1.0");
        var service = new PackPublisherService();
        var r1 = await service.BuildManifestAsync(req);
        var m1 = Parse<PackManifest>(r1.Manifest);
        Assert.All(m1.Files, f => Assert.Equal("managed", f.Mode));
        foreach (var file in m1.Files)
            Mock.Data[file.Url] = File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(r1.Manifest)!, file.Sha256 + ".bin"));
        Send(Url, m1);
        var inst = await Packs.InstallFromManifestAsync(Url);

        // Player customizes config/custom.toml, leaves config/balance.toml untouched.
        Put(inst.GameDir, "config/custom.toml", "hud_scale = 2.0");

        // Creator updates both configs and adds a new mod config in v2.0.
        Put(req.Input, "config/balance.toml", "boss_hp = 150");
        Put(req.Input, "config/custom.toml", "hud_scale = 1.2");
        Put(req.Input, "config/newmod.toml", "enabled = true");
        var r2 = await service.BuildManifestAsync(req with { Version = "2.0", Previous = r1.Manifest, BaseUrl = "https://fixtures.test/v2/" });
        var m2 = Parse<PackManifest>(r2.Manifest);
        foreach (var file in m2.Files.Where(x => x.Url.Contains("/v2/")))
            Mock.Data[file.Url] = File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(r2.Manifest)!, file.Sha256 + ".bin"));
        Send(Url, m2);

        var plan = await Packs.CheckAsync(inst.Id);
        Assert.Contains("config/balance.toml", plan.ToUpdate);
        Assert.Contains("config/newmod.toml", plan.ToAdd);
        Assert.Contains("config/custom.toml", plan.SkippedUserModified);
        await Packs.ApplyAsync(inst.Id, plan.Fingerprint);

        Assert.Equal("boss_hp = 150", Read(inst, "config/balance.toml"));
        Assert.Equal("enabled = true", Read(inst, "config/newmod.toml"));
        Assert.Equal("hud_scale = 2.0", Read(inst, "config/custom.toml"));
    }

    [Fact]
    public async Task RefusesNestedOutputOrOverwritingExistingRelease()
    {
        Put(Request.Input, "mods/one.jar", "one");
        var publisher = new PackPublisherService();
        await Assert.ThrowsAsync<IOException>(() => publisher.BuildManifestAsync(Request with { Output = Request.Input }));
        await publisher.BuildManifestAsync(Request);
        await Assert.ThrowsAsync<IOException>(() => publisher.BuildManifestAsync(Request));
    }
}

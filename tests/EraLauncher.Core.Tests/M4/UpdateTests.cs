using EraLauncher.Core.Config;
using EraLauncher.Core.Instances;
using EraLauncher.Core.PackUpdates;

namespace EraLauncher.Core.Tests.M4;

public sealed class UpdateTests : PackFixture
{
    [Fact]
    public async Task PlansBytesTransfersAndRestoresVersions()
    {
        var stable = FileSpec("mods/static.jar", "stable");
        var inst = await Install(stable, FileSpec("mods/old.jar", "old"), FileSpec("kubejs/main.js", "first"));
        var changed = Publish("2.0", stable, FileSpec("kubejs/main.js", "second"), FileSpec("datapacks/new.zip", "extra"));
        Send(Url, changed with { McVersion = "1.21.1", LoaderType = ModLoaderType.NeoForge, LoaderVersion = "21.1.0" });
        Mock.Calls.Clear();
        var plan = await Packs.CheckAsync(inst.Id);
        Assert.Equal(["datapacks/new.zip"], plan.ToAdd);
        Assert.Equal(["mods/old.jar"], plan.ToRemove);
        Assert.Equal(["kubejs/main.js"], plan.ToUpdate);
        Assert.Equal(11, plan.DownloadBytes);
        Assert.Equal(6, plan.SavedBytes);
        Assert.Equal("first", Read(inst, "kubejs/main.js"));
        Assert.Equal([Url], Mock.Calls);
        var updated = await Packs.ApplyAsync(inst.Id, plan.Fingerprint);
        Assert.Equal("1.21.1", updated.McVersion);
        Assert.Equal("21.1.0", updated.LoaderVersion);
        Assert.Equal(ModLoaderType.NeoForge, updated.LoaderType);
        Assert.DoesNotContain(stable.Url, Mock.Calls);
        Assert.False(File.Exists(PathIn(inst, "mods/old.jar")));
        Assert.Equal("second", Read(inst, "kubejs/main.js"));
        var backup = Assert.Single(await Packs.ListBackups(inst.Id));
        Assert.Equal("old", Read(inst, $".era-backups/{backup.Id}/files/mods/old.jar"));
        var restored = await Packs.RollbackAsync(inst.Id, backup.Id);
        Assert.Equal("1.0", restored.PackVersion);
        Assert.Equal("1.20.1", restored.McVersion);
        Assert.Equal("0.15.0", restored.LoaderVersion);
        Assert.Equal("old", Read(inst, "mods/old.jar"));
        Assert.Equal("first", Read(inst, "kubejs/main.js"));
        Assert.False(File.Exists(PathIn(inst, "datapacks/new.zip")));
    }

    [Fact]
    public async Task ConcurrentPackApplyDeduplicatesBlobsAndReportsSpeed()
    {
        var sharedA = FileSpec("mods/a.jar", "same-payload-bytes");
        var sharedB = FileSpec("mods/b.jar", "same-payload-bytes");
        var other = FileSpec("config/c.toml", "distinct-config-payload");
        var inst = await Install();
        Publish("2.0", sharedA, sharedB, other);
        Mock.Calls.Clear();
        var plan = await Packs.CheckAsync(inst.Id);
        var reports = new List<PackProgress>();
        await Packs.ApplyAsync(inst.Id, plan.Fingerprint, p => { lock (reports) reports.Add(p); });
        Assert.Equal("same-payload-bytes", Read(inst, "mods/a.jar"));
        Assert.Equal("same-payload-bytes", Read(inst, "mods/b.jar"));
        Assert.Equal("distinct-config-payload", Read(inst, "config/c.toml"));
        Assert.Single(Mock.Calls, u => u == sharedA.Url);
        Assert.Contains(reports, r => r.Stage == "后台更新整合包" && (r.Detail?.Contains("/2 文件", StringComparison.Ordinal) ?? false));
    }

    [Fact]
    public async Task BindsExistingWithoutTakingOwnershipOfMatchingPlayerMods()
    {
        var i = await Instances.CreateAsync(new() { Name = "existing" });
        Put(i.GameDir, "mods/player.jar", "my mod");
        Put(i.GameDir, "options.txt", "key_jump:space");
        Publish("1", FileSpec("mods/player.jar", "my mod"), FileSpec("options.txt", "preset", "seed-only"));
        await Packs.BindAsync(i.Id, Url);
        await Apply(i);
        Publish("2", FileSpec("mods/player.jar", "new"), FileSpec("options.txt", "new"));
        await Apply(i);
        Publish("3");
        await Apply(i);
        Assert.Equal("my mod", Read(i, "mods/player.jar"));
        Assert.Equal("key_jump:space", Read(i, "options.txt"));
        var result = await Packs.UnbindAsync(i.Id);
        Assert.Null(result.UpdateManifestUrl);
        Assert.Null((await Instances.GetAsync(i.Id))!.UpdateManifestUrl);
    }

    [Theory]
    [InlineData("saves/world/level.dat")]
    [InlineData("SCREENSHOTS/picture.png")]
    [InlineData("logs/latest.log")]
    [InlineData("xaero/cache.bin")]
    [InlineData("XaeroWaypoints/personal.txt")]
    [InlineData("journeymap/map.bin")]
    [InlineData("crash-reports/dump.txt")]
    [InlineData("replay_recordings/run.mcpr")]
    [InlineData("resourcepacks/EraAutoChinese.zip")]
    [InlineData(".era-dlc/state.json")]
    [InlineData(".era-pack/ledger.json.bak")]
    [InlineData("options.txt")]
    [InlineData("servers.dat")]
    public async Task ProtectedPathsAreNeverManaged(string path)
    {
        var i = await Install();
        var original = path == ".era-dlc/state.json" ? """{"packId":"sample","entries":[]}""" : "mine";
        Put(i.GameDir, path, original);
        var spec = FileSpec(path, "malicious");
        Publish("2", spec);
        var plan = await Packs.CheckAsync(i.Id);
        Assert.Contains(path, plan.SkippedUserModified);
        Assert.Equal(0, plan.DownloadBytes);
        await Packs.ApplyAsync(i.Id, plan.Fingerprint);
        Assert.Equal(original, Read(i, path));
        Assert.DoesNotContain(spec.Url, Mock.Calls);
    }

    [Theory]
    [InlineData("../outside.jar")]
    [InlineData("mods\\..\\bad.jar")]
    [InlineData("C:/escape.jar")]
    [InlineData("/escape.jar")]
    [InlineData("mods/f.jar:stream")]
    [InlineData("mods/CON.jar")]
    [InlineData("saves./world")]
    [InlineData("mods//test")]
    public async Task RejectsUnsafePathsBeforeRegistration(string path)
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => Install(FileSpec(path, "a")));
        Assert.Empty(await Instances.ListAsync());
    }

    [Fact]
    public async Task FirstSeedOnlyNeverRecreatesDeletedSettings()
    {
        var i = await Install(FileSpec("options.txt", "suggested", "seed-only"), FileSpec("servers.dat", "demo", "seed-only"));
        Assert.Equal("suggested", Read(i, "options.txt"));
        Put(i.GameDir, "options.txt", "player");
        File.Delete(PathIn(i, "servers.dat"));
        Publish("2", FileSpec("options.txt", "new", "seed-only"), FileSpec("servers.dat", "other", "seed-only"));
        await Apply(i);
        Assert.Equal("player", Read(i, "options.txt"));
        Assert.False(File.Exists(PathIn(i, "servers.dat")));
        Assert.DoesNotContain("options.txt", Read(i, ".era-pack/ledger.json"));
    }

    [Fact]
    public async Task SkipsUserEditsForOverwriteAndRemoval()
    {
        var i = await Install(FileSpec("mods/a.jar", "a"), FileSpec("mods/b.jar", "b"));
        Put(i.GameDir, "mods/a.jar", "mine");
        Put(i.GameDir, "mods/b.jar", "mine");
        Put(i.GameDir, "mods/local.jar", "local");
        Publish("2", FileSpec("mods/a.jar", "updated"));
        Assert.Equal(2, (await Packs.CheckAsync(i.Id)).SkippedUserModified.Length);
        await Apply(i);
        Assert.Equal("mine", Read(i, "mods/a.jar"));
        Assert.Equal("mine", Read(i, "mods/b.jar"));
        Assert.Equal("local", Read(i, "mods/local.jar"));
    }

    [Fact]
    public async Task InvalidDigestNeverPublishesEvenFirstStagedFile()
    {
        var i = await Install(FileSpec("mods/base.jar", "old"));
        var bad = FileSpec("mods/b.jar", "clean");
        Publish("2", FileSpec("mods/base.jar", "new"), bad);
        Mock.Data[bad.Url] = "dirty"u8.ToArray();
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => Apply(i));
        Assert.Contains("SHA-256", error.Message);
        Assert.Equal("old", Read(i, "mods/base.jar"));
        Assert.False(File.Exists(PathIn(i, "mods/b.jar")));
        Assert.Equal("1.0", (await Instances.GetAsync(i.Id))!.PackVersion);
    }

    [Fact]
    public async Task WriteFailureAfterFirstReplacementRestoresLedgerAndBytes()
    {
        var i = await Install(FileSpec("mods/a.jar", "old"));
        var before = Read(i, ".era-pack/ledger.json");
        Put(i.GameDir, "blocked", "regular file");
        Publish("2", FileSpec("mods/a.jar", "new"), FileSpec("blocked/file", "fails"));
        await Assert.ThrowsAnyAsync<IOException>(() => Apply(i));
        Assert.Equal("old", Read(i, "mods/a.jar"));
        Assert.Equal("regular file", Read(i, "blocked"));
        Assert.Equal(before, Read(i, ".era-pack/ledger.json"));
        Assert.False(File.Exists(PathIn(i, ".era-pack/pending.json")));
    }

    [Fact]
    public async Task PreviewFingerprintRejectsManifestDrift()
    {
        var i = await Install();
        Publish("2", FileSpec("mods/a.jar", "a"));
        var p = await Packs.CheckAsync(i.Id);
        Publish("2", FileSpec("mods/b.jar", "b"));
        await Assert.ThrowsAsync<IOException>(() => Packs.ApplyAsync(i.Id, p.Fingerprint));
        Assert.False(File.Exists(PathIn(i, "mods/b.jar")));
    }

    [Fact]
    public async Task DuplicateAndPreviouslyCachedObjectsCostNoExtraBytes()
    {
        var f = FileSpec("mods/a.jar", "same");
        var i = await Install(f, f with { Path = "mods/b.jar" });
        Assert.Single(Mock.Calls.Where(c => c == f.Url));
        File.Delete(PathIn(i, "mods/a.jar"));
        Assert.Equal(0, (await Packs.CheckAsync(i.Id)).DownloadBytes);
        await Apply(i);
        Assert.Equal("same", Read(i, "mods/a.jar"));
        Assert.Single(Mock.Calls.Where(c => c == f.Url));
    }

    [Fact]
    public async Task CancelDuringDownloadPreservesOldVersion()
    {
        var i = await Install();
        var f = FileSpec("mods/a.jar", "new");
        Publish("2", f);
        var plan = await Packs.CheckAsync(i.Id);
        using var cancel = new CancellationTokenSource();
        Mock.Trigger = url => { if (url == f.Url) cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Packs.ApplyAsync(i.Id, plan.Fingerprint, ct: cancel.Token));
        Assert.False(File.Exists(PathIn(i, "mods/a.jar")));
        Assert.Empty(Directory.GetDirectories(PathIn(i, ".era-pack"), "stage-*"));
    }

    [Theory]
    [InlineData("official", false)]
    [InlineData("bmclapi", true)]
    [InlineData("balanced", true)]
    public async Task GithubMirrorPreferenceAppliesToFilesAndManifest(string mirror, bool accelerated)
    {
        await Config.SaveAsync(new LauncherConfig { MirrorSource = mirror });
        const string url = "https://github.com/owner/repo/releases/latest/download/pack-manifest.json";
        const string asset = "https://github.com/owner/repo/releases/download/v1/asset.bin";
        var f = FileSpec("mods/a.jar", "hello");
        Mock.Data[asset] = Mock.Data[f.Url];
        Send(url, Publish("1", f with { Url = asset }));
        await Packs.InstallFromManifestAsync("owner/repo");
        Assert.Equal(accelerated, Mock.Calls[0].StartsWith("https://edgeone.gh-proxy.org/", StringComparison.Ordinal));
        Assert.Equal(accelerated, Mock.Calls.Contains("https://edgeone.gh-proxy.org/" + asset));
        Assert.Equal(asset, Mock.Calls.Last());
    }

    [Fact]
    public async Task SchemaAndMinimumLauncherGate()
    {
        var m = Publish("1");
        foreach (var invalid in new[] {m with { SchemaVersion = 2 }, m with { MinLauncherVersion = "99.0" },
            m with { Files = [FileSpec("a", "1"), FileSpec("A", "2")] },
            m with { Files = [FileSpec("a","b") with { Url = "http://invalid.test" }] }})
        {
            Send(Url, invalid);
            await Assert.ThrowsAsync<InvalidDataException>(() => Packs.InstallFromManifestAsync(Url));
        }
        Assert.Empty(await Instances.ListAsync());
    }
}

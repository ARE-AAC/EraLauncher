using EraLauncher.Core.Bridge;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using EraLauncher.Core.Composition;
using EraLauncher.Core.Config;
using EraLauncher.Core.Discover;
using EraLauncher.Core.Infrastructure;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Tests.M3;
using EraLauncher.Core.Vault;

namespace EraLauncher.Core.Tests.M7;

public sealed class VaultAuditTests : Fixture
{
    private string WriteJar(string name)
    {
        string path = Path.Combine(Paths.CacheDir, name);
        Archive(path, ("fabric.mod.json", """{"name":"Test","id":"demo","version":"1.0"}"""));
        return path;
    }

    [Fact]
    public async Task NativeDialogDefaultsFollowCurrentLanguageAndKeepExplicitLabels()
    {
        var seen = new List<string>();
        using var graph = EraServices.Create(Paths, new NativeDialogHooks
        {
            PickFileAsync = (title, filter) => { seen.Add(title + "|" + filter); return Task.FromResult<string?>(null); },
            PickFolderAsync = title => { seen.Add(title); return Task.FromResult<string?>(null); },
            SaveFileAsync = (title, _, filter) => { seen.Add(title + "|" + filter); return Task.FromResult<string?>(null); }
        });
        async Task Call(string method, object args)
        {
            var msg = JsonSerializer.Serialize(new { id = "dialog", method, @params = args });
            await graph.Dispatcher.DispatchAsync(msg);
        }
        await graph.Config.SaveAsync(graph.Config.Current with { UiLanguage = "en-US" });
        await Call("dialog.pickFile", new { });
        await graph.Config.SaveAsync(graph.Config.Current with { UiLanguage = "zh-TW" });
        await Call("dialog.pickFolder", new { });
        await graph.Config.SaveAsync(graph.Config.Current with { UiLanguage = "zh-CN" });
        await Call("dialog.saveFile", new { });
        await Call("dialog.pickFile", new { title = "Map", filter = "ZIP|*.zip" });
        Assert.Collection(seen,
            row => Assert.Equal("Choose a file|All files|*.*", row),
            row => Assert.Equal("選擇資料夾", row),
            row => Assert.Equal("保存文件|ZIP 压缩包|*.zip", row),
            row => Assert.Equal("Map|ZIP|*.zip", row));
    }

    [Fact]
    public void HistorySurvivesConcurrentSavesAndDropsIncompleteOrInvalidRows()
    {
        var path = Path.Combine(Paths.CacheDir, "test.json");
        File.WriteAllText(path, "{");
        Assert.Empty(BrowserDownloads.Load(path, Paths.CacheDir));
        var file = WriteJar("ok.jar");
        DownloadRecord record = new("ok.jar", file, "https://example.org/item?token=private", 1, 1, "completed", DateTimeOffset.UtcNow);
        Parallel.For(0, 12, i => BrowserDownloads.Save(path,
            [record with { State = "in_progress" }, record with { ReceivedBytes = i }, record with { FileName = "other.jar" }]));
        Assert.Equal("https://example.org/item", Assert.Single(BrowserDownloads.Load(path, Paths.CacheDir)).SourceUrl);
        Assert.DoesNotContain("private", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(Paths.CacheDir, "*.tmp"));
    }

    [Fact]
    public void ConcurrentNamesAreReservedBeforeDiskCreationAndOpenIsOptIn()
    {
        var first = BrowserDownloads.Destination(Paths.CacheDir, "read me.txt", []);
        var second = BrowserDownloads.Destination(Paths.CacheDir, "read me.txt", [first]);
        Assert.NotEqual(first, second);
        File.WriteAllText(first, "read");
        Assert.True(BrowserDownloads.CanOpen(Paths.CacheDir, first));
        Assert.False(BrowserDownloads.CanOpen(Paths.DataRoot, first));
        foreach (var ext in new[] { ".exe", ".bat", ".cmd", ".ps1", ".vbs", ".msi", ".jar", ".lnk", ".html" })
        {
            var path = first + ext;
            File.WriteAllText(path, "");
            Assert.False(BrowserDownloads.CanOpen(Paths.CacheDir, path));
        }
    }

    [Fact]
    public void CategoriesAreBasedOnCompleteStructureNotHintOrSuffix()
    {
        foreach (var name in new[] { "fake.jar", "missing.mrpack", "unrelated.zip" })
        {
            var path = Path.Combine(Paths.CacheDir, name);
            Archive(path, ("readme.txt", "plain text"));
            Assert.Throws<InvalidDataException>(() => ResourceVaultClassifier.DetectKind(path, "mod"));
        }
        var mixed = Path.Combine(Paths.CacheDir, "both.zip");
        Archive(mixed, ("data/test/a", "1"), ("pack.mcmeta", "{}"), ("assets/test/a", "1"));
        Assert.Throws<InvalidDataException>(() => ResourceVaultClassifier.DetectKind(mixed));
        Assert.Equal("datapack", ResourceVaultClassifier.DetectKind(mixed, "datapack"));
        var deep = Path.Combine(Paths.CacheDir, "long.zip");
        Archive(deep, (string.Concat(Enumerable.Repeat("folder/", 35)) + "a", "1"));
        Assert.Throws<InvalidDataException>(() => ResourceVaultClassifier.DetectKind(deep));
    }

    [Fact]
    public void ColdListInspectsTwoHundredJarsThenOnlyChangedFiles()
    {
        using var graph = EraServices.Create(Paths, new NativeDialogHooks());
        var first = WriteJar("cold.jar");
        var dir = Directory.CreateDirectory(Path.Combine(Paths.VaultDir, "mods"));
        for (int i = 0; i < 200; i++) File.Copy(first, Path.Combine(dir.FullName, i + ".jar"));
        Assert.Equal(200, graph.Vault.Summary().TotalCount);
        Assert.Equal(0, graph.Vault.Inspections);
        Assert.Equal(200, graph.Vault.List().Count);
        Assert.Equal(200, graph.Vault.List().Count);
        Assert.Equal(200, graph.Vault.Inspections);
        File.SetLastWriteTimeUtc(Path.Combine(dir.FullName, "9.jar"), DateTime.UtcNow.AddMinutes(-3));
        Assert.Equal(200, graph.Vault.List().Count);
        Assert.Equal(201, graph.Vault.Inspections);
    }

    [Fact]
    public async Task ConcurrentImportsPreserveOriginalMetadataAndLockedFilesAreNotPublished()
    {
        using var graph = EraServices.Create(Paths, new NativeDialogHooks());
        var file = WriteJar("sample.jar");
        using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Throws<IOException>(() => graph.SaveDownloadToVault(file));
        await Task.WhenAll(Enumerable.Range(0, 12).Select(i => Task.Run(() => graph.SaveDownloadToVault(file))));
        var saved = Assert.Single(graph.Vault.List());
        Assert.Throws<InvalidDataException>(() => graph.Vault.Delete("mod", "other/" + saved.FileName));
        Assert.True(File.Exists(saved.FilePath));
        Assert.Empty(Directory.EnumerateFiles(Paths.VaultDir, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task TargetGuardConflictsAndWorldSemanticsAreSharedByBothPaths()
    {
        using var graph = EraServices.Create(Paths, new NativeDialogHooks());
        var inst = await graph.Instances.CreateAsync(new CreateInstanceRequest { Name = "Audit", McVersion = "1.21.1" });
        var file = WriteJar("item.jar");
        await graph.Config.SaveAsync(graph.Config.Current with { ActiveInstanceId = "missing" });
        Assert.False((await graph.InstallDownloadToActiveInstanceAsync(file)).Ok);
        await graph.Config.SaveAsync(graph.Config.Current with { ActiveInstanceId = inst.Id });
        var item = graph.SaveDownloadToVault(file);
        VaultDeployRef[] refs = [new("mod", item.FileName)];
        using (graph.Launch.ReserveInstall(inst))
        {
            Assert.True(graph.Launch.IsRunning(inst.Id));
            await Assert.ThrowsAsync<InvalidOperationException>(() => graph.InstallDownloadToActiveInstanceAsync(file));
            await Assert.ThrowsAsync<InvalidOperationException>(() => graph.Vault.InstallToInstanceAsync(inst.Id, refs));
        }
        Assert.False(graph.Launch.IsRunning(inst.Id));
        var dir = Directory.CreateDirectory(Path.Combine(inst.GameDir, "mods"));
        var target = Path.Combine(dir.FullName, item.FileName);
        File.WriteAllText(target, "not the same");
        Assert.Single((await graph.Vault.InstallToInstanceAsync(inst.Id, refs)).Errors);
        Assert.Equal("not the same", File.ReadAllText(target));
        var dp = Path.Combine(Paths.CacheDir, "data.zip");
        Archive(dp, ("pack.mcmeta", "{}"), ("data/example/a", "{}"));
        var saved = graph.SaveDownloadToVault(dp);
        Assert.False((await graph.InstallDownloadToActiveInstanceAsync(dp)).Ok);
        var result = await graph.Vault.InstallToInstanceAsync(inst.Id, [new("datapack", saved.FileName)]);
        Assert.Contains("datapacks", Assert.Single(result.Errors));
        Assert.False(File.Exists(Path.Combine(inst.GameDir, "datapacks", saved.FileName)));
    }

    [Theory]
    [InlineData("bad")]
    [InlineData("missing")]
    [InlineData("good")]
    [InlineData("cancel")]
    public async Task DownloadChecksDigestAndLeavesNoTemporaryFiles(string mode)
    {
        var bytes = File.ReadAllBytes(WriteJar("network.jar"));
        using var graph = EraServices.Create(Paths, new NativeDialogHooks());
        using var cancel = new CancellationTokenSource();
        using var http = new HttpClient(new FakeResource(bytes, mode, cancel));
        var vault = new ResourceVaultService(Paths, graph.Instances, new DiscoverService(http),
            graph.Worlds, graph.Importer, graph.Launch, http);
        Task<VaultItem> Download() => vault.DownloadModrinthToVaultAsync("example", "mod", null, null, null, null, cancel.Token);
        if (mode == "good") Assert.Equal("demo.jar", (await Download()).FileName);
        else if (mode == "cancel") await Assert.ThrowsAnyAsync<OperationCanceledException>(Download);
        else await Assert.ThrowsAsync<InvalidDataException>(Download);
        Assert.Equal(mode == "good" ? 1 : 0, vault.Summary().TotalCount);
        Assert.Empty(Directory.GetFiles(Paths.CacheDir, "vault-*"));
    }

    private sealed class FakeResource(byte[] bytes, string mode, CancellationTokenSource stop) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            if (req.RequestUri!.Host != "api.modrinth.com")
            {
                if (mode == "cancel") stop.Cancel();
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
            }
            string? sha512 = mode switch { "missing" => null, "bad" => new string('0', 128), _ => Convert.ToHexString(SHA512.HashData(bytes)) };
            var file = new { filename = "demo.jar", url = "https://example.org/download", hashes = new { sha512 } };
            var doc = new[] { new { id = "version", version_number = "1", files = new[] { file } } };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(doc)) });
        }
    }
}

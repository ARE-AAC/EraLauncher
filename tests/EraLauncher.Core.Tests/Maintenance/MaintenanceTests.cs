using System.IO.Compression;
using System.Text.Json;
using EraLauncher.Core.Bridge;
using EraLauncher.Core.Composition;
using EraLauncher.Core.Config;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Maintenance;

namespace EraLauncher.Core.Tests.Maintenance;

public sealed class MaintenanceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "EraMaintTest-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly AppPaths _paths;
    private readonly InstanceManager _instances;
    private readonly InstanceMaintenanceService _instMaint;
    private readonly StorageMaintenanceService _storageMaint;

    public MaintenanceTests()
    {
        Directory.CreateDirectory(_root);
        _paths = AppPaths.Resolve(_root);
        _paths.EnsureDirectories();
        _instances = new InstanceManager(_paths);
        _instMaint = new InstanceMaintenanceService(_paths, _instances);
        _storageMaint = new StorageMaintenanceService(_paths);
    }

    public void Dispose()
    {
        _instances.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private async Task<EraInstance> CreateSeededInstanceAsync(string name = "波西米亚测试")
    {
        var inst = await _instances.CreateAsync(new CreateInstanceRequest
        {
            Name = name,
            McVersion = "1.21.1",
            LoaderType = ModLoaderType.NeoForge,
            LoaderVersion = "21.1.268"
        });
        await File.WriteAllBytesAsync(Path.Combine(inst.GameDir, "mods", "alpha.jar"), new byte[4096]);
        await File.WriteAllBytesAsync(Path.Combine(inst.GameDir, "mods", "beta.jar.disabled"), new byte[1024]);
        await File.WriteAllBytesAsync(Path.Combine(inst.GameDir, "shaderpacks", "complementary.zip"), new byte[2048]);
        await File.WriteAllBytesAsync(Path.Combine(inst.GameDir, "resourcepacks", "zh_pack.zip"), new byte[3072]);
        var worldDir = Path.Combine(inst.GameDir, "saves", "我的城堡");
        Directory.CreateDirectory(worldDir);
        await File.WriteAllBytesAsync(Path.Combine(worldDir, "level.dat"), new byte[512]);
        await File.WriteAllBytesAsync(Path.Combine(worldDir, "session.lock"), new byte[8]);
        return inst;
    }

    [Fact]
    public async Task InspectStorageReportsAccurateCountsAndSizes()
    {
        var inst = await CreateSeededInstanceAsync();
        var summary = _instMaint.InspectStorage(inst);

        Assert.Equal(inst.Id, summary.InstanceId);
        Assert.False(summary.IsExternalManaged);
        Assert.Equal(2, summary.ModCount);
        Assert.Equal(1, summary.ShaderCount);
        Assert.Equal(1, summary.ResourcePackCount);
        Assert.Equal(1, summary.WorldCount);
        Assert.Equal(4096 + 1024, summary.ModsBytes);
        Assert.Equal(512 + 8, summary.SavesBytes);
        Assert.True(summary.TotalBytes >= 4096 + 1024 + 2048 + 3072 + 520);
    }

    [Fact]
    public async Task UninstallIndexOnlyPreservesDiskFiles()
    {
        var inst = await CreateSeededInstanceAsync("仅移出索引");
        var res = await _instMaint.UninstallAsync(inst.Id, deleteDiskFiles: false, backupSavesPath: null);

        Assert.True(res.Deleted);
        Assert.False(res.RemovedFromDisk);
        Assert.Equal(0, res.FreedBytes);
        Assert.Null(res.SavesBackupPath);
        Assert.Null(await _instances.GetAsync(inst.Id));
        Assert.True(Directory.Exists(inst.GameDir));
    }

    [Fact]
    public async Task UninstallWithDiskDeleteAndSavesBackupExportsWorldsFirst()
    {
        var inst = await CreateSeededInstanceAsync("彻底卸载并备份");
        var backupZip = Path.Combine(_root, "saves-backup.zip");

        var res = await _instMaint.UninstallAsync(inst.Id, deleteDiskFiles: true, backupSavesPath: backupZip);

        Assert.True(res.Deleted);
        Assert.True(res.RemovedFromDisk);
        Assert.True(res.FreedBytes > 10_000);
        Assert.Equal(backupZip, res.SavesBackupPath);
        Assert.False(Directory.Exists(Path.Combine(_paths.InstancesDir, inst.Id)));
        Assert.True(File.Exists(backupZip));

        using var zip = ZipFile.OpenRead(backupZip);
        Assert.Contains(zip.Entries, e => e.FullName == "我的城堡/level.dat");
        Assert.DoesNotContain(zip.Entries, e => e.FullName.EndsWith("session.lock", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ExternalManagedInstanceRefusesDiskDeletionEvenWhenRequested()
    {
        var extDir = Path.Combine(_root, "external-pack");
        Directory.CreateDirectory(Path.Combine(extDir, "mods"));
        await File.WriteAllBytesAsync(Path.Combine(extDir, "mods", "keep.jar"), new byte[256]);
        var ext = await _instances.AdoptExternalDirectoryAsync(extDir, "外部纳管");

        var res = await _instMaint.UninstallAsync(ext.Id, deleteDiskFiles: true, backupSavesPath: null);

        Assert.True(res.Deleted);
        Assert.False(res.RemovedFromDisk);
        Assert.Equal(0, res.FreedBytes);
        Assert.Null(await _instances.GetAsync(ext.Id));
        Assert.True(File.Exists(Path.Combine(extDir, "mods", "keep.jar")));
    }

    [Fact]
    public async Task ContentListToggleAndDeleteWorkAcrossAllCategories()
    {
        var inst = await CreateSeededInstanceAsync("内容管理");

        var mods = InstanceMaintenanceService.ListContent(inst, "mod");
        Assert.Equal(2, mods.Count);
        Assert.Contains(mods, m => m.Name == "alpha.jar" && m.Enabled);
        Assert.Contains(mods, m => m.Name == "beta.jar.disabled" && !m.Enabled);

        var disabled = InstanceMaintenanceService.ToggleContent(inst, "mod", "alpha.jar", enabled: false);
        Assert.Equal("alpha.jar.disabled", disabled.Name);
        Assert.False(disabled.Enabled);
        Assert.True(File.Exists(Path.Combine(inst.GameDir, "mods", "alpha.jar.disabled")));

        var reEnabled = InstanceMaintenanceService.ToggleContent(inst, "mod", "alpha.jar.disabled", enabled: true);
        Assert.Equal("alpha.jar", reEnabled.Name);
        Assert.True(reEnabled.Enabled);

        var freedMod = InstanceMaintenanceService.DeleteContent(inst, "mod", "alpha.jar");
        Assert.Equal(4096, freedMod);
        Assert.False(File.Exists(Path.Combine(inst.GameDir, "mods", "alpha.jar")));

        var freedShader = InstanceMaintenanceService.DeleteContent(inst, "shader", "complementary.zip");
        Assert.Equal(2048, freedShader);

        var freedRp = InstanceMaintenanceService.DeleteContent(inst, "resourcepack", "zh_pack.zip");
        Assert.Equal(3072, freedRp);

        var freedWorld = InstanceMaintenanceService.DeleteContent(inst, "world", "我的城堡");
        Assert.Equal(520, freedWorld);
        Assert.Empty(InstanceMaintenanceService.ListContent(inst, "world"));
    }

    [Theory]
    [InlineData("../escape.jar")]
    [InlineData("sub/evil.jar")]
    [InlineData(@"sub\evil.jar")]
    [InlineData("bad:name.jar")]
    public async Task ContentDeleteRejectsPathTraversalAndInvalidNames(string maliciousName)
    {
        var inst = await CreateSeededInstanceAsync("安全校验");
        Assert.Throws<ArgumentException>(() => InstanceMaintenanceService.DeleteContent(inst, "mod", maliciousName));
        Assert.Throws<ArgumentException>(() => InstanceMaintenanceService.ToggleContent(inst, "mod", maliciousName, false));
    }

    [Fact]
    public async Task StorageInspectAndCleanupFreesSelectedTargetsWithoutTouchingConfig()
    {
        await File.WriteAllTextAsync(_paths.ConfigFile, "{}");
        await File.WriteAllBytesAsync(Path.Combine(_paths.CacheDir, "tmp.bin"), new byte[1500]);
        var casDir = Path.Combine(_paths.StoreDir, "objects", "aa");
        Directory.CreateDirectory(casDir);
        await File.WriteAllBytesAsync(Path.Combine(casDir, "aabb"), new byte[2500]);
        var modelDir = Path.Combine(_paths.DataRoot, "translation-models");
        Directory.CreateDirectory(modelDir);
        await File.WriteAllBytesAsync(Path.Combine(modelDir, "HY-MT1.5-1.8B-Q4_K_M.gguf"), new byte[5000]);

        var inst = await CreateSeededInstanceAsync("清理测试");
        var packBackupDir = Path.Combine(inst.GameDir, ".era-pack", "backups", "v1");
        Directory.CreateDirectory(packBackupDir);
        await File.WriteAllBytesAsync(Path.Combine(packBackupDir, "old.toml"), new byte[700]);

        var all = await _instances.ListAsync();
        var overview = _storageMaint.Inspect(all);
        Assert.Equal(1500, overview.CacheBytes);
        Assert.Equal(2500, overview.StoreBytes);
        Assert.Equal(5000, overview.ModelBytes);
        Assert.True(overview.HasTranslationModel);
        Assert.Equal(1, overview.ManagedInstanceCount);

        var cacheRes = _storageMaint.Cleanup("cache", all);
        Assert.Equal(1500, cacheRes.FreedBytes);

        var backupRes = _storageMaint.Cleanup("packBackups", all);
        Assert.Equal(700, backupRes.FreedBytes);

        var casRes = _storageMaint.Cleanup("cas", all);
        Assert.Equal(2500, casRes.FreedBytes);

        var modelRes = _storageMaint.Cleanup("translationModel", all);
        Assert.Equal(5000, modelRes.FreedBytes);

        Assert.True(File.Exists(_paths.ConfigFile));
        Assert.False(_storageMaint.Inspect(all).HasTranslationModel);
    }

    [Fact]
    public async Task RpcEndpointsWorkEndToEndThroughCompositionRoot()
    {
        using var graph = EraServices.Create(_paths, new NativeDialogHooks());
        var inst = await CreateSeededInstanceAsync("RPC端到端");

        var inspectRaw = await graph.Dispatcher.DispatchAsync(
            JsonSerializer.Serialize(new { id = "1", method = "instances.inspectStorage", @params = new { id = inst.Id } }));
        using var inspectDoc = JsonDocument.Parse(inspectRaw);
        Assert.True(inspectDoc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(2, inspectDoc.RootElement.GetProperty("data").GetProperty("modCount").GetInt32());

        var listRaw = await graph.Dispatcher.DispatchAsync(
            JsonSerializer.Serialize(new { id = "2", method = "instances.contentList", @params = new { instanceId = inst.Id, kind = "mod" } }));
        using var listDoc = JsonDocument.Parse(listRaw);
        Assert.True(listDoc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(2, listDoc.RootElement.GetProperty("data").GetArrayLength());

        var overviewRaw = await graph.Dispatcher.DispatchAsync(
            JsonSerializer.Serialize(new { id = "3", method = "app.storageOverview" }));
        using var overviewDoc = JsonDocument.Parse(overviewRaw);
        Assert.True(overviewDoc.RootElement.GetProperty("ok").GetBoolean());

        var uninstallRaw = await graph.Dispatcher.DispatchAsync(
            JsonSerializer.Serialize(new { id = "4", method = "instances.uninstall", @params = new { id = inst.Id, deleteDiskFiles = true } }));
        using var uninstallDoc = JsonDocument.Parse(uninstallRaw);
        Assert.True(uninstallDoc.RootElement.GetProperty("ok").GetBoolean());
        Assert.True(uninstallDoc.RootElement.GetProperty("data").GetProperty("removedFromDisk").GetBoolean());
    }
}

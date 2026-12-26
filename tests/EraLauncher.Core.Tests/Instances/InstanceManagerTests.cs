using EraLauncher.Core.Config;
using EraLauncher.Core.Instances;

namespace EraLauncher.Core.Tests.Instances;

public sealed class InstanceManagerTests : IDisposable
{
    private readonly string _tempDir;

    public InstanceManagerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "EraInstanceTests_" + Guid.NewGuid().ToString("N"));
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
    public async Task CasAssetStore_FallsBackToCopy_WhenHardLinkFailsCrossDevice()
    {
        var storeRoot = Path.Combine(_tempDir, "store");
        var srcFile = Path.Combine(_tempDir, "sample.jar");
        await File.WriteAllBytesAsync(srcFile, "fake-jar-payload-1403"u8.ToArray());

        var cas = new CasAssetStore(storeRoot, hardLinkInvoker: (_, _) => false);
        var sha1 = await cas.PutFileAsync(srcFile);

        var target = Path.Combine(_tempDir, "target", "mods", "sample.jar");
        var mode = await cas.MaterializeAsync(sha1, target);

        Assert.Equal(MaterializeMode.CopiedFallback, mode);
        Assert.True(File.Exists(target));
        Assert.Equal(await File.ReadAllBytesAsync(srcFile), await File.ReadAllBytesAsync(target));
    }

    [Fact]
    public async Task AdoptExternalDirectory_ReadsVersionJsonAndBohemiaTheme()
    {
        var appBase = Path.Combine(_tempDir, "launcher");
        Directory.CreateDirectory(appBase);
        File.WriteAllText(Path.Combine(appBase, "portable.flag"), "1");
        var paths = AppPaths.Resolve(appBase, _tempDir, false);
        var manager = new InstanceManager(paths);

        var packRoot = Path.Combine(_tempDir, "波西米亚纪年");
        var versionDir = Path.Combine(packRoot, ".minecraft", "versions", "波西米亚纪年");
        Directory.CreateDirectory(Path.Combine(versionDir, "mods"));
        await File.WriteAllTextAsync(Path.Combine(versionDir, "波西米亚纪年.json"), """
        {
          "id": "波西米亚纪年",
          "inheritsFrom": "1.21.1",
          "mainClass": "cpw.mods.bootstraplauncher.BootstrapLauncher",
          "libraries": [
            { "name": "net.neoforged:neoforge:21.1.268" }
          ]
        }
        """);
        await File.WriteAllTextAsync(Path.Combine(versionDir, "era-theme.json"), """
        {
          "accentColor": "#D4A44C",
          "tagline": "1403 波西米亚中世纪写实冒险"
        }
        """);
        await File.WriteAllBytesAsync(Path.Combine(versionDir, "mods", "a.jar"), [1, 2, 3]);
        await File.WriteAllBytesAsync(Path.Combine(versionDir, "mods", "b.jar"), [4, 5, 6]);

        var adopted = await manager.AdoptExternalDirectoryAsync(packRoot, null);

        Assert.Equal("波西米亚纪年", adopted.Name);
        Assert.Equal("1.21.1", adopted.McVersion);
        Assert.Equal(ModLoaderType.NeoForge, adopted.LoaderType);
        Assert.Equal("21.1.268", adopted.LoaderVersion);
        Assert.Equal(2, adopted.ModCount);
        Assert.True(adopted.IsExternalManaged);
        Assert.Equal("#D4A44C", adopted.Theme?.AccentColor);
        Assert.True(File.Exists(Path.Combine(versionDir, "mods", "a.jar")));
    }

    [Fact]
    public async Task Delete_ExternalInstance_NeverDeletesFilesWhenFlagFalse()
    {
        var appBase = Path.Combine(_tempDir, "launcher2");
        Directory.CreateDirectory(appBase);
        File.WriteAllText(Path.Combine(appBase, "portable.flag"), "1");
        var paths = AppPaths.Resolve(appBase, _tempDir, false);
        var manager = new InstanceManager(paths);

        var packRoot = Path.Combine(_tempDir, "extpack");
        var versionDir = Path.Combine(packRoot, ".minecraft", "versions", "TestPack");
        Directory.CreateDirectory(Path.Combine(versionDir, "mods"));
        await File.WriteAllTextAsync(Path.Combine(versionDir, "TestPack.json"), """{ "id": "TestPack", "inheritsFrom": "1.20.1" }""");

        var adopted = await manager.AdoptExternalDirectoryAsync(packRoot, "外置测试");
        await manager.DeleteAsync(adopted.Id, deleteDiskFiles: false);

        var list = await manager.ListAsync();
        Assert.Empty(list);
        Assert.True(Directory.Exists(versionDir));
    }
}

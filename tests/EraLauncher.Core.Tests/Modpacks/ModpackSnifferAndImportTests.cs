using System.IO.Compression;
using System.Text;
using EraLauncher.Core.Config;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Modpacks;

namespace EraLauncher.Core.Tests.Modpacks;

public sealed class ModpackSnifferAndImportTests : IDisposable
{
    private readonly string _tempDir;

    public ModpackSnifferAndImportTests()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        _tempDir = Path.Combine(Path.GetTempPath(), "EraModpackImportTests_" + Guid.NewGuid().ToString("N"));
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

    private static string CreateZip(string path, Dictionary<string, byte[]> entries)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, bytes) in entries)
        {
            var entry = zip.CreateEntry(name);
            using var s = entry.Open();
            s.Write(bytes, 0, bytes.Length);
        }
        return path;
    }

    [Fact]
    public async Task Sniff_DetectsAllFiveFormats_Accurately()
    {
        // 1. Modrinth .mrpack
        var mrPath = CreateZip(Path.Combine(_tempDir, "pack.mrpack"), new()
        {
            ["modrinth.index.json"] = Encoding.UTF8.GetBytes("""
            {
              "formatVersion": 1,
              "game": "minecraft",
              "versionId": "1.0.0",
              "name": "MR Pack",
              "dependencies": { "minecraft": "1.21.1", "neoforge": "21.1.268" },
              "files": []
            }
            """)
        });
        var mrPlan = await ModpackFormatSniffer.InspectAsync(mrPath);
        Assert.Equal(ModpackFormat.ModrinthMrpack, mrPlan.Format);
        Assert.Equal("1.21.1", mrPlan.McVersion);
        Assert.Equal(ModLoaderType.NeoForge, mrPlan.LoaderType);
        Assert.Equal("21.1.268", mrPlan.LoaderVersion);

        // 2. MCBBS / HMCL with OptiFine addon
        var mcbbsPath = CreateZip(Path.Combine(_tempDir, "mcbbs.zip"), new()
        {
            ["mcbbs.packmeta"] = Encoding.UTF8.GetBytes("""
            {
              "manifestType": "minecraftModpack",
              "name": "国内标准包",
              "version": "2.0",
              "author": "Dev",
              "launchInfo": { "minMemory": 6144 },
              "addons": [
                { "id": "game", "version": "1.20.1" },
                { "id": "forge", "version": "47.3.0" },
                { "id": "optifine", "version": "HD_U_I6" }
              ],
              "files": []
            }
            """)
        });
        var mcbbsPlan = await ModpackFormatSniffer.InspectAsync(mcbbsPath);
        Assert.Equal(ModpackFormat.McbbsHmcl, mcbbsPlan.Format);
        Assert.Equal("国内标准包", mcbbsPlan.Name);
        Assert.Equal(ModLoaderType.Forge, mcbbsPlan.LoaderType);
        Assert.Equal(6144, mcbbsPlan.RecommendedMemoryMb);
        Assert.True(mcbbsPlan.HasOptiFineAddon);

        // 3. CurseForge manifest.json
        var cfPath = CreateZip(Path.Combine(_tempDir, "cf.zip"), new()
        {
            ["manifest.json"] = Encoding.UTF8.GetBytes("""
            {
              "manifestType": "minecraftModpack",
              "name": "CF Adventure",
              "version": "1.2",
              "author": "CFAuthor",
              "minecraft": {
                "version": "1.21.1",
                "modLoaders": [{ "id": "fabric-0.16.9", "primary": true }]
              },
              "files": []
            }
            """)
        });
        var cfPlan = await ModpackFormatSniffer.InspectAsync(cfPath);
        Assert.Equal(ModpackFormat.CurseForge, cfPlan.Format);
        Assert.Equal(ModLoaderType.Fabric, cfPlan.LoaderType);
        Assert.Equal("0.16.9", cfPlan.LoaderVersion);

        // 4. MultiMC / Prism mmc-pack.json
        var mmcPath = CreateZip(Path.Combine(_tempDir, "prism.zip"), new()
        {
            ["instance.cfg"] = Encoding.UTF8.GetBytes("name=Prism Pack\n"),
            ["mmc-pack.json"] = Encoding.UTF8.GetBytes("""
            {
              "formatVersion": 1,
              "components": [
                { "uid": "net.minecraft", "version": "1.21.1" },
                { "uid": "net.neoforged", "version": "21.1.200" }
              ]
            }
            """)
        });
        var mmcPlan = await ModpackFormatSniffer.InspectAsync(mmcPath);
        Assert.Equal(ModpackFormat.MultiMcPrism, mmcPlan.Format);
        Assert.Equal("Prism Pack", mmcPlan.Name);
        Assert.Equal(ModLoaderType.NeoForge, mmcPlan.LoaderType);

        // 5. PCL2 lazy package with GBK Setup.ini & Chinese version dir
        var gbkSetup = Encoding.GetEncoding("GB18030").GetBytes("LaunchRamCustom:6144\r\nVersionAdvanceJvm:-XX:+UseG1GC\r\n");
        var pclPath = CreateZip(Path.Combine(_tempDir, "pcl2_bohemia.zip"), new()
        {
            ["PCL/Setup.ini"] = gbkSetup,
            [".minecraft/versions/波西米亚测试/波西米亚测试.json"] = Encoding.UTF8.GetBytes("""
            {
              "id": "波西米亚测试",
              "inheritsFrom": "1.21.1",
              "libraries": [{ "name": "net.neoforged:neoforge:21.1.268" }]
            }
            """),
            [".minecraft/versions/波西米亚测试/mods/demo.jar"] = [0x50, 0x4B, 0x03, 0x04]
        });
        var pclPlan = await ModpackFormatSniffer.InspectAsync(pclPath);
        Assert.Equal(ModpackFormat.Pcl2Package, pclPlan.Format);
        Assert.Equal("波西米亚测试", pclPlan.Name);
        Assert.Equal("1.21.1", pclPlan.McVersion);
        Assert.Equal(ModLoaderType.NeoForge, pclPlan.LoaderType);
        Assert.Equal(6144, pclPlan.RecommendedMemoryMb);
    }

    [Fact]
    public async Task Sniff_RejectsServerPack_WithClearMessage()
    {
        var serverZip = CreateZip(Path.Combine(_tempDir, "server.zip"), new()
        {
            ["server.jar"] = [1, 2, 3],
            ["eula.txt"] = Encoding.UTF8.GetBytes("eula=true")
        });

        var plan = await ModpackFormatSniffer.InspectAsync(serverZip);
        Assert.Equal(ModpackFormat.ServerPackUnsupported, plan.Format);
        Assert.NotEmpty(plan.Warnings);
    }

    [Fact]
    public async Task Import_BlocksZipSlipTraversal_WithoutWritingOutsideTarget()
    {
        var appBase = Path.Combine(_tempDir, "app_slip");
        Directory.CreateDirectory(appBase);
        File.WriteAllText(Path.Combine(appBase, "portable.flag"), "1");
        var paths = AppPaths.Resolve(appBase, _tempDir, false);
        var cas = new CasAssetStore(paths.StoreDir);
        var mgr = new InstanceManager(paths);
        using var http = new HttpClient();
        var importer = new ModpackImporter(paths, cas, mgr, http);

        var evilZip = CreateZip(Path.Combine(_tempDir, "evil.mrpack"), new()
        {
            ["modrinth.index.json"] = Encoding.UTF8.GetBytes("""
            {
              "formatVersion": 1,
              "game": "minecraft",
              "versionId": "1.0",
              "name": "EvilPack",
              "dependencies": { "minecraft": "1.21.1" },
              "files": []
            }
            """),
            ["overrides/../../pwned.txt"] = Encoding.UTF8.GetBytes("oops")
        });

        await Assert.ThrowsAsync<InvalidDataException>(() => importer.ImportAsync(evilZip, new ImportOptions()));
        Assert.False(File.Exists(Path.Combine(paths.InstancesDir, "pwned.txt")));
    }

    [Fact]
    public async Task Import_Pcl2Archive_MaterializesOverridesAndSetupIniParams()
    {
        var appBase = Path.Combine(_tempDir, "app_pcl");
        Directory.CreateDirectory(appBase);
        File.WriteAllText(Path.Combine(appBase, "portable.flag"), "1");
        var paths = AppPaths.Resolve(appBase, _tempDir, false);
        var cas = new CasAssetStore(paths.StoreDir);
        var mgr = new InstanceManager(paths);
        using var http = new HttpClient();
        var importer = new ModpackImporter(paths, cas, mgr, http);

        var gbkSetup = Encoding.GetEncoding("GB18030").GetBytes("LaunchRamCustom:6144\r\nVersionAdvanceJvm:-XX:+UseG1GC\r\n");
        var pclZip = CreateZip(Path.Combine(_tempDir, "bohemia_pcl.zip"), new()
        {
            ["PCL/Setup.ini"] = gbkSetup,
            [".minecraft/versions/波西米亚测试/波西米亚测试.json"] = Encoding.UTF8.GetBytes("""
            { "id": "波西米亚测试", "inheritsFrom": "1.21.1", "libraries": [{ "name": "net.neoforged:neoforge:21.1.268" }] }
            """),
            [".minecraft/versions/波西米亚测试/mods/sample_mod.jar"] = "jarbytes"u8.ToArray(),
            [".minecraft/versions/波西米亚测试/config/sample.toml"] = "key = true"u8.ToArray()
        });

        var result = await importer.ImportAsync(pclZip, new ImportOptions());
        Assert.Equal("波西米亚测试", result.Instance.Name);
        Assert.Equal(6144, result.Instance.MemoryMb);
        Assert.Equal("-XX:+UseG1GC", result.Instance.JvmArgs);
        Assert.True(File.Exists(Path.Combine(result.Instance.GameDir, "mods", "sample_mod.jar")));
        Assert.True(File.Exists(Path.Combine(result.Instance.GameDir, "config", "sample.toml")));
    }
}

using System.IO.Compression;
using System.Text.Json;
using EraLauncher.Core.Bridge;
using EraLauncher.Core.Composition;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Tests.M3;
using EraLauncher.Core.Vault;

namespace EraLauncher.Core.Tests.M7;

public sealed class ResourceVaultTests : Fixture
{
    [Fact]
    public void ClassifierDetectsAllMinecraftArchiveCategoriesAccurately()
    {
        var modPath = Path.Combine(Paths.DataRoot, "sample-mod.jar");
        Archive(modPath, ("META-INF/neoforge.mods.toml", "[[mods]]\nmodId=\"sample\"\n"));

        var shaderPath = Path.Combine(Paths.DataRoot, "complementary.zip");
        Archive(shaderPath, ("shaders/shaders.properties", "screen=MAIN\n"), ("shaders/gbuffers_terrain.fsh", "// shader"));

        var rpPath = Path.Combine(Paths.DataRoot, "faith-pack.zip");
        Archive(rpPath, ("pack.mcmeta", """{"pack":{"pack_format":34,"description":"RP"}}"""), ("assets/minecraft/lang/zh_cn.json", "{}"));

        var dpPath = Path.Combine(Paths.DataRoot, "terralith.zip");
        Archive(dpPath, ("pack.mcmeta", """{"pack":{"pack_format":48,"description":"DP"}}"""), ("data/terralith/worldgen/biome.json", "{}"));

        var mapPath = Path.Combine(Paths.DataRoot, "bohemia-map.zip");
        Archive(mapPath, ("BohemiaCastle/level.dat", "fake-nbt"), ("BohemiaCastle/region/r.0.0.mca", "chunk"));

        var packPath = Path.Combine(Paths.DataRoot, "my-pack.mrpack");
        Archive(packPath, ("modrinth.index.json", """{"formatVersion":1,"game":"minecraft","versionId":"1.0","name":"MyPack","dependencies":{"minecraft":"1.21.1"},"files":[]}"""));

        Assert.Equal("mod", ResourceVaultClassifier.DetectKind(modPath));
        Assert.Equal("shader", ResourceVaultClassifier.DetectKind(shaderPath));
        Assert.Equal("resourcepack", ResourceVaultClassifier.DetectKind(rpPath));
        Assert.Equal("datapack", ResourceVaultClassifier.DetectKind(dpPath));
        Assert.Equal("map", ResourceVaultClassifier.DetectKind(mapPath));
        Assert.Equal("modpack", ResourceVaultClassifier.DetectKind(packPath));
    }

    [Fact]
    public async Task VaultImportsClassifiesDeploysToMultipleInstancesAndPreservesOriginals()
    {
        using var services = EraServices.Create(Paths, new NativeDialogHooks());
        var inst1 = await services.Instances.CreateAsync(new CreateInstanceRequest { Name = "Pack A", McVersion = "1.21.1", LoaderType = ModLoaderType.NeoForge });
        var inst2 = await services.Instances.CreateAsync(new CreateInstanceRequest { Name = "Pack B", McVersion = "1.21.1", LoaderType = ModLoaderType.NeoForge });

        var srcMod = Path.Combine(Paths.CacheDir, "jei-1.21.1.jar");
        Archive(srcMod, ("META-INF/neoforge.mods.toml", "[[mods]]\nmodId=\"jei\"\ndisplayName=\"Just Enough Items\"\nversion=\"19.21.0\"\n"));

        var srcShader = Path.Combine(Paths.CacheDir, "photon.zip");
        Archive(srcShader, ("shaders/shaders.properties", "screen=LIGHT\n"));

        var srcMap = Path.Combine(Paths.CacheDir, "castle-world.zip");
        using (var z = ZipFile.Open(srcMap, ZipArchiveMode.Create))
        {
            var e = z.CreateEntry("CastleWorld/level.dat");
            using var s = e.Open();
            using var gz = new GZipStream(s, CompressionMode.Compress);
            byte[] validNbt = [10, 0, 0, 10, 0, 4, (byte)'D', (byte)'a', (byte)'t', (byte)'a', 0, 0];
            gz.Write(validNbt, 0, validNbt.Length);
        }

        var savedMod = services.SaveDownloadToVault(srcMod, "https://modrinth.com/mod/jei");
        var savedShader = services.SaveDownloadToVault(srcShader, "https://modrinth.com/shader/photon");
        var savedMap = services.SaveDownloadToVault(srcMap, "https://example.com/castle.zip");

        Assert.Equal("mod", savedMod.Kind);
        Assert.Equal("Just Enough Items", savedMod.DisplayName);
        Assert.Equal("NeoForge", savedMod.Loader);
        Assert.Equal("shader", savedShader.Kind);
        Assert.Equal("map", savedMap.Kind);

        // Re-importing identical file is idempotent (no duplicate copy)
        var dupMod = services.SaveDownloadToVault(srcMod);
        Assert.Equal(savedMod.FileName, dupMod.FileName);
        Assert.Equal(3, services.Vault.Summary().TotalCount);

        // Deploy all 3 to Pack A
        var refs = new[]
        {
            new VaultDeployRef("mod", savedMod.FileName),
            new VaultDeployRef("shader", savedShader.FileName),
            new VaultDeployRef("map", savedMap.FileName)
        };
        var reportA = await services.Vault.InstallToInstanceAsync(inst1.Id, refs);
        Assert.Equal(3, reportA.InstalledCount);
        Assert.Empty(reportA.Errors);
        Assert.True(File.Exists(Path.Combine(inst1.GameDir, "mods", savedMod.FileName)));
        Assert.True(File.Exists(Path.Combine(inst1.GameDir, "shaderpacks", savedShader.FileName)));
        Assert.True(Directory.Exists(Path.Combine(inst1.GameDir, "saves", "CastleWorld")));

        // Repeating same mod+shader install skips unchanged files
        var repeat = await services.Vault.InstallToInstanceAsync(inst1.Id, refs.Take(2).ToArray());
        Assert.Equal(0, repeat.InstalledCount);
        Assert.Equal(2, repeat.SkippedCount);

        // Vault originals remain intact and reusable in Pack B
        var reportB = await services.Vault.InstallToInstanceAsync(inst2.Id, refs.Take(2).ToArray());
        Assert.Equal(2, reportB.InstalledCount);
        Assert.True(File.Exists(savedMod.FilePath));
        Assert.True(File.Exists(savedShader.FilePath));

        // RPC end-to-end verification (list, summary, delete)
        var listResp = await services.Dispatcher.DispatchAsync("""{"id":"v1","method":"vault.list","params":{"kind":"all"}}""");
        using var listDoc = JsonDocument.Parse(listResp);
        Assert.True(listDoc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal(3, listDoc.RootElement.GetProperty("data").GetArrayLength());

        var delResp = await services.Dispatcher.DispatchAsync(
            JsonSerializer.Serialize(new { id = "v2", method = "vault.delete", @params = new { kind = "shader", fileName = savedShader.FileName } }));
        Assert.Contains("\"deleted\":true", delResp);
        Assert.Equal(2, services.Vault.Summary().TotalCount);
    }

    [Fact]
    public async Task QuickInstallFromBrowserDownloadDeploysToActiveInstance()
    {
        using var services = EraServices.Create(Paths, new NativeDialogHooks());
        var inst = await services.Instances.CreateAsync(new CreateInstanceRequest { Name = "ActivePack", McVersion = "1.21.1", LoaderType = ModLoaderType.Fabric });
        await services.Config.SaveAsync(services.Config.Current with { ActiveInstanceId = inst.Id });

        var dlMod = Path.Combine(Paths.CacheDir, "sodium-fabric.jar");
        Archive(dlMod, ("fabric.mod.json", """{"id":"sodium","name":"Sodium","version":"0.6.0"}"""));

        var outcome = await services.InstallDownloadToActiveInstanceAsync(dlMod);
        Assert.True(outcome.Ok);
        Assert.Equal("mod", outcome.Kind);
        Assert.True(File.Exists(Path.Combine(inst.GameDir, "mods", "sodium-fabric.jar")));
    }
}

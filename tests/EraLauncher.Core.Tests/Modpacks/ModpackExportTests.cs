using System.IO.Compression;
using EraLauncher.Core.Config;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Modpacks;

namespace EraLauncher.Core.Tests.Modpacks;

public sealed class ModpackExportTests : IDisposable
{
    private readonly string _tempDir;

    public ModpackExportTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "EraModpackExportTests_" + Guid.NewGuid().ToString("N"));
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

    private async Task<(AppPaths Paths, EraInstance Instance)> CreateSampleInstanceAsync()
    {
        var appBase = Path.Combine(_tempDir, "launcher_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(appBase);
        File.WriteAllText(Path.Combine(appBase, "portable.flag"), "1");
        var paths = AppPaths.Resolve(appBase, _tempDir, false);
        var mgr = new InstanceManager(paths);

        var inst = await mgr.CreateAsync(new CreateInstanceRequest
        {
            Name = "波西米亚测试",
            McVersion = "1.21.1",
            LoaderType = ModLoaderType.NeoForge,
            LoaderVersion = "21.1.268",
            MemoryMb = 5120,
            JvmArgs = "-XX:+UseG1GC"
        });

        Directory.CreateDirectory(Path.Combine(inst.GameDir, "config"));
        Directory.CreateDirectory(Path.Combine(inst.GameDir, "logs"));
        Directory.CreateDirectory(Path.Combine(inst.GameDir, "crash-reports"));
        Directory.CreateDirectory(Path.Combine(inst.GameDir, "screenshots"));
        Directory.CreateDirectory(Path.Combine(inst.GameDir, "essential"));
        Directory.CreateDirectory(Path.Combine(inst.GameDir, "saves", "world1"));
        Directory.CreateDirectory(Path.Combine(inst.GameDir, "Distant_Horizons_server_data"));

        await File.WriteAllBytesAsync(Path.Combine(inst.GameDir, "mods", "custom_bohemia.jar"), "bohemia-mod-binary"u8.ToArray());
        await File.WriteAllTextAsync(Path.Combine(inst.GameDir, "config", "a.toml"), "enabled = true");
        await File.WriteAllTextAsync(Path.Combine(inst.GameDir, "logs", "latest.log"), "secret log");
        await File.WriteAllTextAsync(Path.Combine(inst.GameDir, "crash-reports", "c.txt"), "crash");
        await File.WriteAllTextAsync(Path.Combine(inst.GameDir, "launcher_accounts.json"), "token");
        await File.WriteAllTextAsync(Path.Combine(inst.GameDir, "essential", "auth.dat"), "token");
        await File.WriteAllTextAsync(Path.Combine(inst.GameDir, "saves", "world1", "level.dat"), "save");
        await File.WriteAllTextAsync(Path.Combine(inst.GameDir, "Distant_Horizons_server_data", "DistantHorizons.sqlite"), "huge");

        return (paths, inst);
    }

    private sealed class FakeLookup : IModHashLookup
    {
        public Task<IReadOnlyDictionary<string, RemoteModMatch>> ResolveBatchAsync(IEnumerable<string> modJarPaths, CancellationToken ct = default)
        {
            var dict = new Dictionary<string, RemoteModMatch>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in modJarPaths)
            {
                if (Path.GetFileName(p).Equals("public_mod.jar", StringComparison.OrdinalIgnoreCase))
                {
                    dict[p] = new RemoteModMatch
                    {
                        FilePath = p,
                        Sha1 = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                        Sha512 = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                        FileSize = 123,
                        DownloadUrl = "https://cdn.modrinth.com/data/test/public_mod.jar",
                        ProjectId = "testproj"
                    };
                }
            }
            return Task.FromResult<IReadOnlyDictionary<string, RemoteModMatch>>(dict);
        }
    }

    [Fact]
    public async Task Export_AlwaysStripsSensitiveAndCacheFiles_ByDefault()
    {
        var (_, inst) = await CreateSampleInstanceAsync();
        var exporter = new ModpackExporter(new FakeLookup());
        var outZip = Path.Combine(_tempDir, "clean_mcbbs.zip");

        var report = await exporter.ExportAsync(inst, new ExportOptions
        {
            TargetFormat = ExportTargetFormat.McbbsHmclZip,
            OutputZipPath = outZip,
            PackName = "波西米亚纪年"
        });

        Assert.True(report.StrippedPrivateFiles >= 6);
        using var zip = ZipFile.OpenRead(outZip);
        var names = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
        Assert.Contains("overrides/config/a.toml", names);
        Assert.Contains("overrides/mods/custom_bohemia.jar", names);
        Assert.DoesNotContain(names, n => n.Contains("latest.log", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.Contains("launcher_accounts", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.Contains("essential/", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.Contains("saves/", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.Contains("DistantHorizons.sqlite", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Export_Pcl2LiteImport_GeneratesValidMcbbsAndCfManifest_AndRoundTripsSniffer()
    {
        var (_, inst) = await CreateSampleInstanceAsync();
        await File.WriteAllBytesAsync(Path.Combine(inst.GameDir, "mods", "public_mod.jar"), "public-jar"u8.ToArray());

        var exporter = new ModpackExporter(new FakeLookup());
        var outZip = Path.Combine(_tempDir, "pcl2_lite.zip");

        var report = await exporter.ExportAsync(inst, new ExportOptions
        {
            TargetFormat = ExportTargetFormat.Pcl2LiteImport,
            OutputZipPath = outZip,
            PackName = "波西米亚纪年",
            PackVersion = "Phase34"
        });

        Assert.Equal(1, report.MatchedRemoteMods);
        Assert.Equal(1, report.BundledLocalMods);

        var sniffed = await ModpackFormatSniffer.InspectAsync(outZip);
        Assert.Equal(ModpackFormat.McbbsHmcl, sniffed.Format);
        Assert.Equal("波西米亚纪年", sniffed.Name);
        Assert.Equal("1.21.1", sniffed.McVersion);
        Assert.Equal(ModLoaderType.NeoForge, sniffed.LoaderType);
        Assert.Single(sniffed.RemoteFiles);

        using var zip = ZipFile.OpenRead(outZip);
        Assert.NotNull(zip.GetEntry("mcbbs.packmeta"));
        Assert.NotNull(zip.GetEntry("manifest.json"));
        Assert.NotNull(zip.GetEntry("overrides/mods/custom_bohemia.jar"));
        Assert.Null(zip.GetEntry("overrides/mods/public_mod.jar"));
    }

    [Fact]
    public async Task Export_Pcl2OfflineEulaSafe_CreatesVersionIsolationAndSetupIni_WithoutVanillaAssets()
    {
        var (_, inst) = await CreateSampleInstanceAsync();
        var exporter = new ModpackExporter(new FakeLookup());
        var outZip = Path.Combine(_tempDir, "pcl2_offline.zip");

        await exporter.ExportAsync(inst, new ExportOptions
        {
            TargetFormat = ExportTargetFormat.Pcl2OfflineEulaSafe,
            OutputZipPath = outZip,
            PackName = "波西米亚纪年"
        });

        using var zip = ZipFile.OpenRead(outZip);
        var names = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
        Assert.Contains("PCL/Setup.ini", names);
        Assert.Contains("使用说明.txt", names);
        Assert.Contains(".minecraft/versions/波西米亚纪年/mods/custom_bohemia.jar", names);
        Assert.Contains(".minecraft/versions/波西米亚纪年/config/a.toml", names);
        Assert.DoesNotContain(names, n => n.StartsWith(".minecraft/assets/", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.StartsWith(".minecraft/libraries/", StringComparison.OrdinalIgnoreCase));

        var sniffed = await ModpackFormatSniffer.InspectAsync(outZip);
        Assert.Equal(ModpackFormat.Pcl2Package, sniffed.Format);
        Assert.Equal("波西米亚纪年", sniffed.Name);
        Assert.Equal(5120, sniffed.RecommendedMemoryMb);
    }

    [Fact]
    public async Task Export_ModrinthMrpack_And_PrismZip_PassSnifferRoundTrip()
    {
        var (_, inst) = await CreateSampleInstanceAsync();
        await File.WriteAllBytesAsync(Path.Combine(inst.GameDir, "mods", "public_mod.jar"), "public-jar"u8.ToArray());
        var exporter = new ModpackExporter(new FakeLookup());

        var mrZip = Path.Combine(_tempDir, "bohemia.mrpack");
        await exporter.ExportAsync(inst, new ExportOptions
        {
            TargetFormat = ExportTargetFormat.ModrinthMrpack,
            OutputZipPath = mrZip,
            PackName = "Bohemia"
        });
        var mrSniffed = await ModpackFormatSniffer.InspectAsync(mrZip);
        Assert.Equal(ModpackFormat.ModrinthMrpack, mrSniffed.Format);
        Assert.Equal(ModLoaderType.NeoForge, mrSniffed.LoaderType);
        Assert.Single(mrSniffed.RemoteFiles);

        var prismZip = Path.Combine(_tempDir, "bohemia_prism.zip");
        await exporter.ExportAsync(inst, new ExportOptions
        {
            TargetFormat = ExportTargetFormat.PrismMultiMcZip,
            OutputZipPath = prismZip,
            PackName = "BohemiaPrism"
        });
        var prismSniffed = await ModpackFormatSniffer.InspectAsync(prismZip);
        Assert.Equal(ModpackFormat.MultiMcPrism, prismSniffed.Format);
        Assert.Equal("BohemiaPrism", prismSniffed.Name);
        Assert.Equal(ModLoaderType.NeoForge, prismSniffed.LoaderType);
    }
}

using System.IO.Compression;
using EraLauncher.Core.Config;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Modpacks;

namespace EraLauncher.Core.Tests.Modpacks;

public sealed class RealBohemiaIntegrationTests : IDisposable
{
    private readonly string _tempDir;

    public RealBohemiaIntegrationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "EraRealBohemia_" + Guid.NewGuid().ToString("N"));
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

    private sealed class EmptyLookup : IModHashLookup
    {
        public Task<IReadOnlyDictionary<string, RemoteModMatch>> ResolveBatchAsync(IEnumerable<string> modJarPaths, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<string, RemoteModMatch>>(new Dictionary<string, RemoteModMatch>());
    }

    [Fact]
    public async Task RealBohemiaDirectory_AdoptsAndExportsCleanPcl2LitePack()
    {
        const string bohemiaRoot = @"D:\Games\波西米亚纪年";
        if (!Directory.Exists(bohemiaRoot))
            return; // Skip gracefully on CI machines without local modpack

        File.WriteAllText(Path.Combine(_tempDir, "portable.flag"), "1");
        var paths = AppPaths.Resolve(_tempDir, _tempDir, false);
        var mgr = new InstanceManager(paths);

        var inst = await mgr.AdoptExternalDirectoryAsync(bohemiaRoot);
        Assert.Equal("波西米亚纪年", inst.Name);
        Assert.Equal("1.21.1", inst.McVersion);
        Assert.Equal(ModLoaderType.NeoForge, inst.LoaderType);
        Assert.True(inst.ModCount >= 200, $"Expected >=200 mods in Bohemia pack, got {inst.ModCount}");
        Assert.Equal("#D4A44C", inst.Theme?.AccentColor);
        Assert.True(inst.IsExternalManaged);

        // Export a PCL2-compatible lightweight pack to temp folder (read-only against user's live folder)
        var outZip = Path.Combine(_tempDir, "bohemia_pcl2_smoke.zip");
        var exporter = new ModpackExporter(new EmptyLookup());
        var report = await exporter.ExportAsync(inst, new ExportOptions
        {
            TargetFormat = ExportTargetFormat.Pcl2LiteImport,
            OutputZipPath = outZip,
            PackName = "波西米亚纪年",
            PackVersion = "Phase34"
        });

        Assert.True(report.IncludedOverrideFiles > 200);
        Assert.True(File.Exists(outZip));

        using (var zip = ZipFile.OpenRead(outZip))
        {
            var names = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
            Assert.Contains("mcbbs.packmeta", names);
            Assert.Contains("manifest.json", names);
            Assert.DoesNotContain(names, n => n.Contains("launcher_accounts", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(names, n => n.Contains("DistantHorizons.sqlite", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(names, n => n.StartsWith("overrides/saves/", StringComparison.OrdinalIgnoreCase));
        }

        var sniffed = await ModpackFormatSniffer.InspectAsync(outZip);
        Assert.Equal(ModpackFormat.McbbsHmcl, sniffed.Format);
        Assert.Equal("1.21.1", sniffed.McVersion);
        Assert.Equal(ModLoaderType.NeoForge, sniffed.LoaderType);
    }
}

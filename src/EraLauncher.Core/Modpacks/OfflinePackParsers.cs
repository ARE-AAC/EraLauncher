using static EraLauncher.Core.Modpacks.ModpackFormatSniffer;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EraLauncher.Core.Instances;

namespace EraLauncher.Core.Modpacks;

internal static class OfflinePackParsers
{
    internal static UnifiedModpackPlan ParseMultiMc(string path, ZipArchive zip, ZipArchiveEntry? mmcEntry, ZipArchiveEntry? cfgEntry, string prefix)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (cfgEntry is not null)
        {
            foreach (var line in ReadEntryTextSmart(cfgEntry).Split('\n'))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("name=", StringComparison.OrdinalIgnoreCase))
                {
                    name = trimmed[5..].Trim();
                    break;
                }
            }
        }

        string mcVer = "1.21.1";
        var loader = ModLoaderType.Vanilla;
        string? loaderVer = null;

        if (mmcEntry is not null)
        {
            using var doc = JsonDocument.Parse(ReadEntryTextSmart(mmcEntry));
            if (doc.RootElement.TryGetProperty("components", out var comps) && comps.ValueKind == JsonValueKind.Array)
            {
                foreach (var c in comps.EnumerateArray())
                {
                    var uid = c.TryGetProperty("uid", out var uEl) ? uEl.GetString() ?? "" : "";
                    var ver = c.TryGetProperty("version", out var vEl) ? vEl.GetString() : null;
                    if (uid == "net.minecraft" && !string.IsNullOrWhiteSpace(ver)) mcVer = ver;
                    else if (uid == "net.neoforged") { loader = ModLoaderType.NeoForge; loaderVer = ver; }
                    else if (uid == "net.minecraftforge") { loader = ModLoaderType.Forge; loaderVer = ver; }
                    else if (uid == "net.fabricmc.fabric-loader") { loader = ModLoaderType.Fabric; loaderVer = ver; }
                    else if (uid == "org.quiltmc.quilt-loader") { loader = ModLoaderType.Quilt; loaderVer = ver; }
                }
            }
        }

        var mcPrefix = NormalizeZipPath(prefix + ".minecraft/");
        if (!zip.Entries.Any(e => NormalizeZipPath(e.FullName).StartsWith(mcPrefix, StringComparison.OrdinalIgnoreCase)))
            mcPrefix = NormalizeZipPath(prefix + "minecraft/");

        var ovCount = zip.Entries.Count(e => !string.IsNullOrEmpty(e.Name) && NormalizeZipPath(e.FullName).StartsWith(mcPrefix, StringComparison.OrdinalIgnoreCase));

        return new UnifiedModpackPlan
        {
            Format = ModpackFormat.MultiMcPrism,
            SourcePath = path,
            Name = name,
            McVersion = mcVer,
            LoaderType = loader,
            LoaderVersion = loaderVer,
            OverridesRootInZip = mcPrefix,
            OverrideEntryCount = ovCount
        };
    }

    internal static UnifiedModpackPlan ParsePcl2OrOfflineArchive(
        string path,
        ZipArchive zip,
        List<ZipArchiveEntry> entries,
        ZipArchiveEntry? pclSetup,
        string prefix)
    {
        int recMem = 5120;
        string? jvmArgs = null;

        if (pclSetup is not null)
        {
            var ini = ReadEntryTextSmart(pclSetup);
            foreach (var raw in ini.Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("LaunchRamCustom:", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(line[(line.IndexOf(':') + 1)..].Trim(), out var mb) && mb >= 1024)
                    recMem = mb;
                else if (line.StartsWith("VersionAdvanceJvm:", StringComparison.OrdinalIgnoreCase))
                    jvmArgs = line[(line.IndexOf(':') + 1)..].Trim();
            }
        }

        // Look for .minecraft/versions/<verName>/<verName>.json
        var verJsonEntry = entries.FirstOrDefault(e =>
        {
            var rel = StripPrefix(NormalizeZipPath(e.FullName), prefix);
            return Regex.IsMatch(rel, @"^(?:\.minecraft/)?versions/([^/]+)/\1\.json$", RegexOptions.IgnoreCase);
        });

        string name = Path.GetFileNameWithoutExtension(path);
        string mcVer = "1.21.1";
        var loader = ModLoaderType.Vanilla;
        string? loaderVer = null;
        string overridesRoot = NormalizeZipPath(prefix + ".minecraft/");

        if (verJsonEntry is not null)
        {
            var rel = StripPrefix(NormalizeZipPath(verJsonEntry.FullName), prefix);
            var m = Regex.Match(rel, @"^((?:\.minecraft/)?versions/([^/]+)/)\2\.json$", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                overridesRoot = NormalizeZipPath(prefix + m.Groups[1].Value);
                name = m.Groups[2].Value;
            }

            try
            {
                using var doc = JsonDocument.Parse(ReadEntryTextSmart(verJsonEntry));
                var root = doc.RootElement;
                if (root.TryGetProperty("inheritsFrom", out var inh) && inh.ValueKind == JsonValueKind.String)
                    mcVer = inh.GetString() ?? mcVer;
                if (root.TryGetProperty("arguments", out var argsEl) &&
                    argsEl.ValueKind == JsonValueKind.Object &&
                    argsEl.TryGetProperty("game", out var gameArgs) &&
                    gameArgs.ValueKind == JsonValueKind.Array)
                {
                    var argStrings = gameArgs.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? "").ToList();
                    for (var i = 0; i < argStrings.Count - 1; i++)
                    {
                        if (argStrings[i].Equals("--fml.neoForgeVersion", StringComparison.OrdinalIgnoreCase)) { loader = ModLoaderType.NeoForge; loaderVer = argStrings[i + 1]; }
                        else if (argStrings[i].Equals("--fml.forgeVersion", StringComparison.OrdinalIgnoreCase) && loader == ModLoaderType.Vanilla) { loader = ModLoaderType.Forge; loaderVer = argStrings[i + 1]; }
                        else if (argStrings[i].Equals("--fml.mcVersion", StringComparison.OrdinalIgnoreCase)) { mcVer = argStrings[i + 1]; }
                    }
                }
                if (loader == ModLoaderType.Vanilla && root.TryGetProperty("libraries", out var libs) && libs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var lib in libs.EnumerateArray())
                    {
                        var coord = lib.TryGetProperty("name", out var ne) ? ne.GetString() ?? "" : "";
                        if (coord.StartsWith("net.neoforged:neoforge:", StringComparison.OrdinalIgnoreCase) ||
                            coord.StartsWith("net.neoforged.fancymodloader:", StringComparison.OrdinalIgnoreCase))
                        { loader = ModLoaderType.NeoForge; loaderVer = coord.Split(':').ElementAtOrDefault(2); break; }
                        if (coord.StartsWith("net.minecraftforge:forge:", StringComparison.OrdinalIgnoreCase)) { loader = ModLoaderType.Forge; loaderVer = coord.Split(':').ElementAtOrDefault(2); break; }
                        if (coord.StartsWith("net.fabricmc:fabric-loader:", StringComparison.OrdinalIgnoreCase)) { loader = ModLoaderType.Fabric; loaderVer = coord.Split(':').ElementAtOrDefault(2); break; }
                    }
                }
            }
            catch { }
        }
        else if (!entries.Any(e => NormalizeZipPath(e.FullName).StartsWith(overridesRoot, StringComparison.OrdinalIgnoreCase)))
        {
            overridesRoot = prefix;
        }

        var ovCount = entries.Count(e => NormalizeZipPath(e.FullName).StartsWith(overridesRoot, StringComparison.OrdinalIgnoreCase));

        return new UnifiedModpackPlan
        {
            Format = ModpackFormat.Pcl2Package,
            SourcePath = path,
            Name = name,
            McVersion = mcVer,
            LoaderType = loader,
            LoaderVersion = loaderVer,
            RecommendedMemoryMb = recMem,
            JvmArgs = jvmArgs,
            OverridesRootInZip = overridesRoot,
            OverrideEntryCount = ovCount
        };
    }

}

using static EraLauncher.Core.Infrastructure.LegacyText;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using EraLauncher.Core.Config;
using EraLauncher.Core.PackUpdates;

namespace EraLauncher.Core.Instances;

internal static class ExternalInstanceProbe
{
    internal static (string mcRoot, string gameDir, string? versionId, string name, string? versionJsonPath) ProbeExternalLayout(string inputDir)
    {
        // Case 1: User selected a folder containing ".minecraft"
        var dotMc = Path.Combine(inputDir, ".minecraft");
        if (Directory.Exists(dotMc))
        {
            var versionsDir = Path.Combine(dotMc, "versions");
            if (Directory.Exists(versionsDir))
            {
                var bestVersion = PickBestVersionDir(versionsDir);
                if (bestVersion is not null)
                {
                    var verName = Path.GetFileName(bestVersion);
                    var verJson = Path.Combine(bestVersion, verName + ".json");
                    var hasIsolatedMods = Directory.Exists(Path.Combine(bestVersion, "mods")) || Directory.Exists(Path.Combine(bestVersion, "config"));
                    return (dotMc, hasIsolatedMods ? bestVersion : dotMc, verName, verName, File.Exists(verJson) ? verJson : null);
                }
            }
            return (dotMc, dotMc, null, Path.GetFileName(inputDir), null);
        }

        // Case 2: User selected ".minecraft" directly
        if (Path.GetFileName(inputDir).Equals(".minecraft", StringComparison.OrdinalIgnoreCase))
        {
            var versionsDir = Path.Combine(inputDir, "versions");
            var bestVersion = Directory.Exists(versionsDir) ? PickBestVersionDir(versionsDir) : null;
            if (bestVersion is not null)
            {
                var verName = Path.GetFileName(bestVersion);
                var verJson = Path.Combine(bestVersion, verName + ".json");
                var hasIsolatedMods = Directory.Exists(Path.Combine(bestVersion, "mods")) || Directory.Exists(Path.Combine(bestVersion, "config"));
                return (inputDir, hasIsolatedMods ? bestVersion : inputDir, verName, verName, File.Exists(verJson) ? verJson : null);
            }
            return (inputDir, inputDir, null, Path.GetFileName(Path.GetDirectoryName(inputDir) ?? inputDir), null);
        }

        // Case 3: User selected a specific versions/<name> folder directly
        var ownName = Path.GetFileName(inputDir);
        var ownJson = Path.Combine(inputDir, ownName + ".json");
        var parentDir = Path.GetDirectoryName(inputDir);
        if (File.Exists(ownJson) && parentDir is not null && Path.GetFileName(parentDir).Equals("versions", StringComparison.OrdinalIgnoreCase))
        {
            var mcRoot = Path.GetDirectoryName(parentDir) ?? inputDir;
            return (mcRoot, inputDir, ownName, ownName, ownJson);
        }

        // Case 4: Generic game folder containing mods/ or config/
        return (inputDir, inputDir, null, ownName, File.Exists(ownJson) ? ownJson : null);
    }

    private static string? PickBestVersionDir(string versionsDir)
    {
        var dirs = Directory.GetDirectories(versionsDir);
        if (dirs.Length == 0) return null;
        return dirs
            .OrderByDescending(d => Directory.Exists(Path.Combine(d, "mods")) ? Directory.GetFiles(Path.Combine(d, "mods"), "*.jar").Length : 0)
            .ThenByDescending(d => File.Exists(Path.Combine(d, Path.GetFileName(d) + ".json")) ? 1 : 0)
            .First();
    }

    internal static (string? mcVersion, ModLoaderType loaderType, string? loaderVersion) ParseVersionJson(string? jsonPath)
    {
        if (string.IsNullOrWhiteSpace(jsonPath) || !File.Exists(jsonPath))
            return (null, ModLoaderType.Vanilla, null);

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            var root = doc.RootElement;
            string? mcVer = null;
            if (root.TryGetProperty("inheritsFrom", out var inh) && inh.ValueKind == JsonValueKind.String)
                mcVer = inh.GetString();
            else if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                mcVer = ExtractMcVersionFromId(idEl.GetString());

            var loaderType = ModLoaderType.Vanilla;
            string? loaderVer = null;

            // 1. Check arguments.game (--fml.neoForgeVersion / --fml.forgeVersion / --fml.mcVersion)
            if (root.TryGetProperty("arguments", out var argsEl) &&
                argsEl.ValueKind == JsonValueKind.Object &&
                argsEl.TryGetProperty("game", out var gameArgs) &&
                gameArgs.ValueKind == JsonValueKind.Array)
            {
                var argStrings = gameArgs.EnumerateArray()
                    .Where(x => x.ValueKind == JsonValueKind.String)
                    .Select(x => x.GetString() ?? "")
                    .ToList();
                for (var i = 0; i < argStrings.Count - 1; i++)
                {
                    if (argStrings[i].Equals("--fml.neoForgeVersion", StringComparison.OrdinalIgnoreCase))
                    {
                        loaderType = ModLoaderType.NeoForge;
                        loaderVer = argStrings[i + 1];
                    }
                    else if (argStrings[i].Equals("--fml.forgeVersion", StringComparison.OrdinalIgnoreCase) && loaderType == ModLoaderType.Vanilla)
                    {
                        loaderType = ModLoaderType.Forge;
                        loaderVer = argStrings[i + 1];
                    }
                    else if (argStrings[i].Equals("--fml.mcVersion", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(mcVer))
                    {
                        mcVer = argStrings[i + 1];
                    }
                }
            }

            if (root.TryGetProperty("patches", out var patches) && patches.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in patches.EnumerateArray())
                {
                    var pid = p.TryGetProperty("id", out var idp) ? idp.GetString() : null;
                    var pver = p.TryGetProperty("version", out var vp) ? vp.GetString() : null;
                    if (pid == "game" && !string.IsNullOrWhiteSpace(pver)) mcVer = pver;
                    else if (pid == "neoforge") { loaderType = ModLoaderType.NeoForge; loaderVer = pver; }
                    else if (pid == "forge") { loaderType = ModLoaderType.Forge; loaderVer = pver; }
                    else if (pid == "fabric") { loaderType = ModLoaderType.Fabric; loaderVer = pver; }
                    else if (pid == "quilt") { loaderType = ModLoaderType.Quilt; loaderVer = pver; }
                }
            }

            if (loaderType == ModLoaderType.Vanilla && root.TryGetProperty("libraries", out var libs) && libs.ValueKind == JsonValueKind.Array)
            {
                foreach (var lib in libs.EnumerateArray())
                {
                    if (!lib.TryGetProperty("name", out var nameEl) || nameEl.ValueKind != JsonValueKind.String) continue;
                    var coord = nameEl.GetString() ?? "";
                    if (coord.StartsWith("net.neoforged:neoforge:", StringComparison.OrdinalIgnoreCase) ||
                        coord.StartsWith("net.neoforged.fancymodloader:", StringComparison.OrdinalIgnoreCase))
                    {
                        loaderType = ModLoaderType.NeoForge;
                        loaderVer = coord.Split(':').ElementAtOrDefault(2);
                        break;
                    }
                    if (coord.StartsWith("net.minecraftforge:forge:", StringComparison.OrdinalIgnoreCase))
                    {
                        loaderType = ModLoaderType.Forge;
                        loaderVer = coord.Split(':').ElementAtOrDefault(2);
                        break;
                    }
                    if (coord.StartsWith("net.fabricmc:fabric-loader:", StringComparison.OrdinalIgnoreCase))
                    {
                        loaderType = ModLoaderType.Fabric;
                        loaderVer = coord.Split(':').ElementAtOrDefault(2);
                        break;
                    }
                    if (coord.StartsWith("org.quiltmc:quilt-loader:", StringComparison.OrdinalIgnoreCase))
                    {
                        loaderType = ModLoaderType.Quilt;
                        loaderVer = coord.Split(':').ElementAtOrDefault(2);
                        break;
                    }
                }
            }

            return (mcVer, loaderType, loaderVer);
        }
        catch
        {
            return (null, ModLoaderType.Vanilla, null);
        }
    }

    private static string? ExtractMcVersionFromId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var m = Regex.Match(id, @"1\.\d+(\.\d+)?");
        return m.Success ? m.Value : null;
    }

    internal static (int? memoryMb, string? jvmArgs) ReadExternalLauncherHints(string rootDir, string gameDir)
    {
        int? mem = null;
        string? jvm = null;

        // Check hmcl.json
        var hmclPath = Path.Combine(rootDir, "hmcl.json");
        if (File.Exists(hmclPath))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(hmclPath));
                if (doc.RootElement.TryGetProperty("configurations", out var cfgs) && cfgs.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in cfgs.EnumerateObject())
                    {
                        if (prop.Value.TryGetProperty("global", out var g) && g.ValueKind == JsonValueKind.Object)
                        {
                            if (g.TryGetProperty("maxMemory", out var mm) && mm.TryGetInt32(out var mb)) mem = mb;
                            if (g.TryGetProperty("vmArgs", out var va) && va.ValueKind == JsonValueKind.String) jvm = va.GetString();
                        }
                    }
                }
            }
            catch { }
        }

        // Check PCL/Setup.ini
        var pclSetup = Path.Combine(rootDir, "PCL", "Setup.ini");
        if (File.Exists(pclSetup))
        {
            var text = ReadTextSmartEncoding(pclSetup);
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("VersionAdvanceJvm:", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(jvm))
                    jvm = line[(line.IndexOf(':') + 1)..].Trim();
                else if (line.StartsWith("LaunchRamCustom:", StringComparison.OrdinalIgnoreCase) && mem is null)
                {
                    if (int.TryParse(line[(line.IndexOf(':') + 1)..].Trim(), out var parsed) && parsed >= 1024)
                        mem = parsed;
                }
            }
        }

        // Check version-level PCL Setup.ini
        var verPclSetup = Path.Combine(gameDir, "PCL", "Setup.ini");
        if (File.Exists(verPclSetup))
        {
            var text = ReadTextSmartEncoding(verPclSetup);
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("VersionAdvanceJvm:", StringComparison.OrdinalIgnoreCase))
                    jvm = line[(line.IndexOf(':') + 1)..].Trim();
            }
        }

        return (mem, jvm);
    }

}

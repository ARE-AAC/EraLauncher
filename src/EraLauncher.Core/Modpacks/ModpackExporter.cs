using static EraLauncher.Core.Modpacks.PackManifestWriter;
using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;

namespace EraLauncher.Core.Modpacks;

public sealed class ModpackExporter
{
    private static readonly string[] AlwaysExcludedDirs =
    {
        "logs", "crash-reports", "screenshots", "essential", "downloads", ".cache", "cache",
        "Distant_Horizons_server_data", "distant_horizons_server_data", "journeymap", "xaero",
        "replay_recordings", "PCL", ".era-dlc", ".era-pack", ".era-backups"
    };

    private static readonly string[] AlwaysExcludedFilePatterns =
    {
        "launcher_accounts", "launcher_profiles", "usercache.json", "usernamecache.json",
        "realms_persistence.json", "DistantHorizons.sqlite", ".DS_Store", "Thumbs.db", "hmcl.json",
        "servers.dat", "command_history.txt"
    };

    private readonly IModHashLookup _hashLookup;

    public ModpackExporter(IModHashLookup hashLookup)
    {
        _hashLookup = hashLookup;
    }

    public async Task<ExportReport> ExportAsync(
        EraInstance instance,
        ExportOptions options,
        IProgress<TransferProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(instance.GameDir))
            throw new DirectoryNotFoundException($"找不到实例游戏目录：{instance.GameDir}");

        var rawPackName = string.IsNullOrWhiteSpace(options.PackName) ? instance.Name : options.PackName.Trim();
        var packName = SanitizePackName(rawPackName);
        var outDir = Path.GetDirectoryName(options.OutputZipPath);
        if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
        var tempZipPath = options.OutputZipPath + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";

        progress?.Report(new TransferProgress("扫描实例文件与隐私清洗", 10));

        var allFiles = Directory.EnumerateFiles(instance.GameDir, "*", SearchOption.AllDirectories).ToList();
        var includedFiles = new List<(string FullPath, string RelativePath)>();
        var strippedCount = 0;

        foreach (var full in allFiles)
        {
            ct.ThrowIfCancellationRequested();
            var rel = Path.GetRelativePath(instance.GameDir, full).Replace('\\', '/');
            if (ShouldExclude(rel, options.IncludeSaves))
            {
                strippedCount++;
                continue;
            }
            includedFiles.Add((full, rel));
        }

        // Only query Modrinth hash lookup for formats that emit Modrinth/URL remote file lists
        var isOnlineManifestFormat = options.TargetFormat is
            ExportTargetFormat.Pcl2LiteImport or
            ExportTargetFormat.ModrinthMrpack or
            ExportTargetFormat.McbbsHmclZip;

        IReadOnlyDictionary<string, RemoteModMatch> remoteMatches = new Dictionary<string, RemoteModMatch>();
        var fullToRelative = includedFiles.ToDictionary(f => f.FullPath, f => f.RelativePath, StringComparer.OrdinalIgnoreCase);
        if (isOnlineManifestFormat)
        {
            progress?.Report(new TransferProgress("反查公共模组在线哈希", 25));
            var modJars = includedFiles
                .Where(f => f.RelativePath.StartsWith("mods/", StringComparison.OrdinalIgnoreCase) &&
                            f.RelativePath.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
                .Select(f => f.FullPath)
                .ToList();
            remoteMatches = await _hashLookup.ResolveBatchAsync(modJars, ct);
        }

        var matchedMods = 0;
        var bundledMods = 0;
        var overrideCount = 0;

        progress?.Report(new TransferProgress("正在打包整合包", 45));

        try
        {
            using (var zip = ZipFile.Open(tempZipPath, ZipArchiveMode.Create))
            {
                switch (options.TargetFormat)
                {
                    case ExportTargetFormat.UniversalOfflineZip:
                        // Universal cross-launcher format: mcbbs.packmeta + manifest.json + overrides/ (all mods bundled locally)
                        // Recognized natively by PCL2, HMCL, BakaXL, CurseForge, Prism & Era Launcher!
                        WriteMcbbsAndCfManifests(zip, instance, options, packName, new Dictionary<string, RemoteModMatch>(), fullToRelative);
                        (overrideCount, matchedMods, bundledMods) = WriteFilesIntoPrefix(zip, includedFiles, "overrides/", remoteMatches, skipMatchedMods: false, progress, ct);
                        break;

                    case ExportTargetFormat.Pcl2LiteImport:
                    case ExportTargetFormat.McbbsHmclZip:
                        WriteMcbbsAndCfManifests(zip, instance, options, packName, remoteMatches, fullToRelative);
                        (overrideCount, matchedMods, bundledMods) = WriteFilesIntoPrefix(zip, includedFiles, "overrides/", remoteMatches, skipMatchedMods: true, progress, ct);
                        break;

                    case ExportTargetFormat.CurseForgeZip:
                        WriteCfManifest(zip, instance, options, packName);
                        (overrideCount, matchedMods, bundledMods) = WriteFilesIntoPrefix(zip, includedFiles, "overrides/", remoteMatches, skipMatchedMods: false, progress, ct);
                        break;

                    case ExportTargetFormat.ModrinthMrpack:
                        WriteModrinthIndex(zip, instance, options, packName, remoteMatches, fullToRelative);
                        (overrideCount, matchedMods, bundledMods) = WriteFilesIntoPrefix(zip, includedFiles, "overrides/", remoteMatches, skipMatchedMods: true, progress, ct);
                        break;

                    case ExportTargetFormat.PrismMultiMcZip:
                        WritePrismMetadata(zip, instance, packName);
                        (overrideCount, matchedMods, bundledMods) = WriteFilesIntoPrefix(zip, includedFiles, ".minecraft/", remoteMatches, skipMatchedMods: false, progress, ct);
                        break;

                    case ExportTargetFormat.Pcl2OfflineEulaSafe:
                        WritePcl2OfflineMetadata(zip, instance, packName, options);
                        var versionPrefix = $".minecraft/versions/{packName}/";
                        (overrideCount, matchedMods, bundledMods) = WriteFilesIntoPrefix(zip, includedFiles, versionPrefix, remoteMatches, skipMatchedMods: false, progress, ct);
                        EnsureVersionJsonInsidePcl2Offline(zip, instance, packName, versionPrefix, includedFiles);
                        if (options.IncludeVanillaRuntimeForPersonalBackup)
                        {
                            IncludeVanillaRuntimeForPersonalBackup(zip, instance, ct);
                        }
                        break;
                }
            }

            File.Move(tempZipPath, options.OutputZipPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempZipPath))
                try { File.Delete(tempZipPath); } catch { }
            throw;
        }

        progress?.Report(new TransferProgress("整合包导出完成", 100));
        var outSize = new FileInfo(options.OutputZipPath).Length;

        return new ExportReport
        {
            OutputZipPath = options.OutputZipPath,
            TargetFormat = options.TargetFormat,
            IncludedOverrideFiles = overrideCount,
            MatchedRemoteMods = matchedMods,
            BundledLocalMods = bundledMods,
            StrippedPrivateFiles = strippedCount,
            OutputSizeBytes = outSize
        };
    }

    internal static bool ShouldExclude(string relPath, bool includeSaves)
    {
        var parts = relPath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return true;
        // PackIo.Protected and normal override exports both pass through this policy.
        if (parts.Length >= 2 && parts[^2].Equals("resourcepacks", StringComparison.OrdinalIgnoreCase)
            && Localization.TranslationTarget.IsGeneratedPack(parts[^1])) return true;

        if (!includeSaves && parts[0].Equals("saves", StringComparison.OrdinalIgnoreCase))
            return true;

        // Exclude vanilla assets/libraries from gameDir when exporting clean overrides
        if (parts[0].Equals("assets", StringComparison.OrdinalIgnoreCase) ||
            parts[0].Equals("libraries", StringComparison.OrdinalIgnoreCase) ||
            parts[0].Equals("versions", StringComparison.OrdinalIgnoreCase))
            return true;

        foreach (var dir in AlwaysExcludedDirs)
        {
            if (parts.Any(p => p.Equals(dir, StringComparison.OrdinalIgnoreCase)))
                return true;
        }

        if (parts.Any(p => p.StartsWith("Xaero", StringComparison.OrdinalIgnoreCase)))
            return true;

        var fileName = parts[^1];
        foreach (var pat in AlwaysExcludedFilePatterns)
        {
            if (fileName.Contains(pat, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        if (fileName.EndsWith(".log", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".log.gz", StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    private static (int overrideCount, int matchedMods, int bundledMods) WriteFilesIntoPrefix(
        ZipArchive zip,
        List<(string FullPath, string RelativePath)> files,
        string prefix,
        IReadOnlyDictionary<string, RemoteModMatch> remoteMatches,
        bool skipMatchedMods,
        IProgress<TransferProgress>? progress,
        CancellationToken ct)
    {
        var overrideCount = 0;
        var matchedMods = 0;
        var bundledMods = 0;

        for (var i = 0; i < files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (full, rel) = files[i];
            var isMod = rel.StartsWith("mods/", StringComparison.OrdinalIgnoreCase) && rel.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);

            if (isMod && skipMatchedMods && remoteMatches.ContainsKey(full))
            {
                matchedMods++;
                continue;
            }

            if (isMod) bundledMods++;

            var entryPath = prefix + rel;
            zip.CreateEntryFromFile(full, entryPath, CompressionLevel.Fastest);
            overrideCount++;

            if (i % 25 == 0 || i == files.Count - 1)
            {
                var pct = 45.0 + (files.Count > 0 ? (i + 1) * 50.0 / files.Count : 50.0);
                progress?.Report(new TransferProgress("正在写入压缩包", pct, i + 1, files.Count, rel));
            }
        }

        return (overrideCount, matchedMods, bundledMods);
    }

    private static void IncludeVanillaRuntimeForPersonalBackup(ZipArchive zip, EraInstance instance, CancellationToken ct)
    {
        foreach (var sub in new[] { "assets", "libraries" })
        {
            var dir = Path.Combine(instance.MinecraftRootDir, sub);
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                var rel = Path.GetRelativePath(instance.MinecraftRootDir, f).Replace('\\', '/');
                zip.CreateEntryFromFile(f, ".minecraft/" + rel, CompressionLevel.Fastest);
            }
        }
    }

}

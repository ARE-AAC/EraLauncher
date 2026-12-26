using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;

namespace EraLauncher.Core.Modpacks;

public sealed class ModpackExporter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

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
        var parts = relPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return true;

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

    private static void WriteMcbbsAndCfManifests(
        ZipArchive zip,
        EraInstance instance,
        ExportOptions options,
        string packName,
        IReadOnlyDictionary<string, RemoteModMatch> remoteMatches,
        Dictionary<string, string> fullToRelative)
    {
        var addons = new List<object>
        {
            new { id = "game", version = instance.McVersion }
        };
        if (instance.LoaderType != ModLoaderType.Vanilla && !string.IsNullOrWhiteSpace(instance.LoaderVersion))
        {
            addons.Add(new
            {
                id = instance.LoaderType.ToString().ToLowerInvariant(),
                version = instance.LoaderVersion
            });
        }

        var remoteList = remoteMatches.Values.Select(m => new
        {
            type = "addon",
            path = fullToRelative.TryGetValue(m.FilePath, out var rel) ? rel : "mods/" + Path.GetFileName(m.FilePath),
            hash = m.Sha1,
            url = m.DownloadUrl,
            force = true
        }).ToList();

        var mcbbs = new
        {
            manifestType = "minecraftModpack",
            manifestVersion = 2,
            name = packName,
            version = options.PackVersion,
            author = options.Author,
            description = instance.Theme?.Tagline ?? $"{packName} (由 Era Launcher 导出)",
            fileApi = "",
            url = "",
            forceUpdate = false,
            origin = Array.Empty<object>(),
            addons,
            libraries = Array.Empty<object>(),
            files = remoteList,
            settings = new { install_mods = true, install_resourcepack = true },
            launchInfo = new
            {
                minMemory = instance.MemoryMb,
                supportJava = new[] { 21, 17 },
                launchArgument = Array.Empty<string>(),
                javaArgument = string.IsNullOrWhiteSpace(instance.JvmArgs)
                    ? Array.Empty<string>()
                    : instance.JvmArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            }
        };

        WriteTextEntry(zip, "mcbbs.packmeta", JsonSerializer.Serialize(mcbbs, JsonOptions));
        WriteCfManifest(zip, instance, options, packName);
    }

    private static void WriteCfManifest(ZipArchive zip, EraInstance instance, ExportOptions options, string packName)
    {
        var loaders = new List<object>();
        if (instance.LoaderType != ModLoaderType.Vanilla && !string.IsNullOrWhiteSpace(instance.LoaderVersion))
        {
            loaders.Add(new
            {
                id = $"{instance.LoaderType.ToString().ToLowerInvariant()}-{instance.LoaderVersion}",
                primary = true
            });
        }

        var manifest = new
        {
            minecraft = new { version = instance.McVersion, modLoaders = loaders },
            manifestType = "minecraftModpack",
            manifestVersion = 1,
            name = packName,
            version = options.PackVersion,
            author = options.Author,
            files = Array.Empty<object>(),
            overrides = "overrides"
        };

        WriteTextEntry(zip, "manifest.json", JsonSerializer.Serialize(manifest, JsonOptions));
    }

    private static void WriteModrinthIndex(
        ZipArchive zip,
        EraInstance instance,
        ExportOptions options,
        string packName,
        IReadOnlyDictionary<string, RemoteModMatch> remoteMatches,
        Dictionary<string, string> fullToRelative)
    {
        var deps = new Dictionary<string, string> { ["minecraft"] = instance.McVersion };
        if (!string.IsNullOrWhiteSpace(instance.LoaderVersion))
        {
            if (instance.LoaderType == ModLoaderType.NeoForge) deps["neoforge"] = instance.LoaderVersion;
            else if (instance.LoaderType == ModLoaderType.Forge) deps["forge"] = instance.LoaderVersion;
            else if (instance.LoaderType == ModLoaderType.Fabric) deps["fabric-loader"] = instance.LoaderVersion;
            else if (instance.LoaderType == ModLoaderType.Quilt) deps["quilt-loader"] = instance.LoaderVersion;
        }

        var files = remoteMatches.Values.Select(m => new
        {
            path = fullToRelative.TryGetValue(m.FilePath, out var rel) ? rel : "mods/" + Path.GetFileName(m.FilePath),
            hashes = new { sha1 = m.Sha1, sha512 = m.Sha512 },
            env = new { client = "required", server = "optional" },
            downloads = new[] { m.DownloadUrl },
            fileSize = m.FileSize
        }).ToList();

        var index = new
        {
            formatVersion = 1,
            game = "minecraft",
            versionId = options.PackVersion,
            name = packName,
            summary = instance.Theme?.Tagline ?? "",
            files,
            dependencies = deps
        };

        WriteTextEntry(zip, "modrinth.index.json", JsonSerializer.Serialize(index, JsonOptions));
    }

    private static void WritePrismMetadata(ZipArchive zip, EraInstance instance, string packName)
    {
        var cfg = new StringBuilder();
        cfg.AppendLine("InstanceType=OneSix");
        cfg.AppendLine($"name={packName}");
        cfg.AppendLine($"MaxMemAlloc={instance.MemoryMb}");
        cfg.AppendLine("OverrideMemory=true");
        if (!string.IsNullOrWhiteSpace(instance.JvmArgs))
        {
            cfg.AppendLine("OverrideJavaArgs=true");
            cfg.AppendLine($"JvmArgs={instance.JvmArgs}");
        }
        WriteTextEntry(zip, "instance.cfg", cfg.ToString());

        var comps = new List<object>
        {
            new { uid = "net.minecraft", version = instance.McVersion, important = true }
        };
        if (instance.LoaderType == ModLoaderType.NeoForge)
            comps.Add(new { uid = "net.neoforged", version = instance.LoaderVersion ?? "latest" });
        else if (instance.LoaderType == ModLoaderType.Forge)
            comps.Add(new { uid = "net.minecraftforge", version = instance.LoaderVersion ?? "latest" });
        else if (instance.LoaderType == ModLoaderType.Fabric)
            comps.Add(new { uid = "net.fabricmc.fabric-loader", version = instance.LoaderVersion ?? "latest" });
        else if (instance.LoaderType == ModLoaderType.Quilt)
            comps.Add(new { uid = "org.quiltmc.quilt-loader", version = instance.LoaderVersion ?? "latest" });

        var mmc = new { formatVersion = 1, components = comps };
        WriteTextEntry(zip, "mmc-pack.json", JsonSerializer.Serialize(mmc, JsonOptions));
    }

    private static void WritePcl2OfflineMetadata(ZipArchive zip, EraInstance instance, string packName, ExportOptions options)
    {
        var ini = new StringBuilder();
        ini.AppendLine("LaunchArgumentIndie:4");
        ini.AppendLine("LaunchRamType:1");
        ini.AppendLine($"LaunchRamCustom:{instance.MemoryMb}");
        if (!string.IsNullOrWhiteSpace(instance.JvmArgs))
            ini.AppendLine($"VersionAdvanceJvm:{instance.JvmArgs}");
        WriteTextEntry(zip, "PCL/Setup.ini", ini.ToString());

        var readme = $"""
            ==================================================
             {packName} ({options.PackVersion}) — PCL2 兼容包
             由 Era Launcher (纪元启动器) 导出
            ==================================================
            1. 将本压缩包完整解压到不含特殊字符的目录（如 D:\Games\{packName}\）。
            2. 将官方 Plain Craft Launcher 2.exe 放入解压根目录并运行，即可识别版本「{packName}」。
            3. 遵循 Minecraft EULA 合规原则，本包默认不包含 Mojang 原版运行库，首次启动时 PCL2 会自动补齐基础资源。
            4. 推荐内存：{instance.MemoryMb} MB | 游戏版本：{instance.McVersion} ({instance.LoaderType} {instance.LoaderVersion})
            """;
        WriteTextEntry(zip, "使用说明.txt", readme);
    }

    private static void EnsureVersionJsonInsidePcl2Offline(
        ZipArchive zip,
        EraInstance instance,
        string packName,
        string versionPrefix,
        List<(string FullPath, string RelativePath)> includedFiles)
    {
        var expectedRel = packName + ".json";
        if (includedFiles.Any(f => f.RelativePath.Equals(expectedRel, StringComparison.OrdinalIgnoreCase)))
            return;

        var targetEntry = versionPrefix + expectedRel;

        // Try copy existing version json from source MinecraftRootDir
        if (!string.IsNullOrWhiteSpace(instance.VersionId))
        {
            var srcJson = Path.Combine(instance.MinecraftRootDir, "versions", instance.VersionId, instance.VersionId + ".json");
            if (File.Exists(srcJson))
            {
                try
                {
                    var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(srcJson));
                    if (node is System.Text.Json.Nodes.JsonObject obj)
                    {
                        obj["id"] = packName;
                        WriteTextEntry(zip, targetEntry, obj.ToJsonString(JsonOptions));
                        return;
                    }
                }
                catch { }
                zip.CreateEntryFromFile(srcJson, targetEntry, CompressionLevel.Fastest);
                return;
            }
        }

        // Fallback: generate minimal version manifest so PCL2 & Sniffer recognize MC + Loader
        var libs = new List<object>();
        if (instance.LoaderType == ModLoaderType.NeoForge)
            libs.Add(new { name = $"net.neoforged:neoforge:{instance.LoaderVersion ?? "latest"}" });
        else if (instance.LoaderType == ModLoaderType.Forge)
            libs.Add(new { name = $"net.minecraftforge:forge:{instance.LoaderVersion ?? "latest"}" });
        else if (instance.LoaderType == ModLoaderType.Fabric)
            libs.Add(new { name = $"net.fabricmc:fabric-loader:{instance.LoaderVersion ?? "latest"}" });

        var minimal = new
        {
            id = packName,
            inheritsFrom = instance.McVersion,
            type = "release",
            libraries = libs
        };
        WriteTextEntry(zip, targetEntry, JsonSerializer.Serialize(minimal, JsonOptions));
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

    private static string SanitizePackName(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(raw.Where(c => !invalid.Contains(c) && c != '/' && c != '\\').ToArray())
            .Replace("..", "_")
            .Trim(' ', '.');
        return string.IsNullOrWhiteSpace(cleaned) ? "EraModpack" : cleaned;
    }

    private static void WriteTextEntry(ZipArchive zip, string entryName, string content)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }
}

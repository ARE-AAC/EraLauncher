using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;

namespace EraLauncher.Core.Modpacks;

internal static class PackManifestWriter
{
    private static readonly JsonSerializerOptions JsonOptions = EraJson.Exact;
    internal static void WriteMcbbsAndCfManifests(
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

    internal static void WriteCfManifest(ZipArchive zip, EraInstance instance, ExportOptions options, string packName)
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

    internal static void WriteModrinthIndex(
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

    internal static void WritePrismMetadata(ZipArchive zip, EraInstance instance, string packName)
    {
        var cfg = new StringBuilder();
        cfg.AppendLine("InstanceType=OneSix");
        cfg.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"name={packName}");
        cfg.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"MaxMemAlloc={instance.MemoryMb}");
        cfg.AppendLine("OverrideMemory=true");
        if (!string.IsNullOrWhiteSpace(instance.JvmArgs))
        {
            cfg.AppendLine("OverrideJavaArgs=true");
            cfg.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"JvmArgs={instance.JvmArgs}");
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

    internal static void WritePcl2OfflineMetadata(ZipArchive zip, EraInstance instance, string packName, ExportOptions options)
    {
        var ini = new StringBuilder();
        ini.AppendLine("LaunchArgumentIndie:4");
        ini.AppendLine("LaunchRamType:1");
        ini.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"LaunchRamCustom:{instance.MemoryMb}");
        if (!string.IsNullOrWhiteSpace(instance.JvmArgs))
            ini.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"VersionAdvanceJvm:{instance.JvmArgs}");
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

    internal static void EnsureVersionJsonInsidePcl2Offline(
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

    internal static string SanitizePackName(string raw)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(raw.Where(c => !invalid.Contains(c) && c != '/' && c != '\\').ToArray())
            .Replace("..", "_")
            .Trim(' ', '.');
        return string.IsNullOrWhiteSpace(cleaned) ? "EraModpack" : cleaned;
    }

    internal static void WriteTextEntry(ZipArchive zip, string entryName, string content)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }
}

using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EraLauncher.Core.Instances;

namespace EraLauncher.Core.Modpacks;

public static class ModpackFormatSniffer
{
    static ModpackFormatSniffer()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static Task<UnifiedModpackPlan> InspectAsync(string archiveOrDirPath, CancellationToken ct = default)
    {
        return Task.Run(() => InspectCore(archiveOrDirPath, ct), ct);
    }

    private static UnifiedModpackPlan InspectCore(string archiveOrDirPath, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(archiveOrDirPath))
            throw new ArgumentException("路径不能为空。", nameof(archiveOrDirPath));

        if (Directory.Exists(archiveOrDirPath))
            return InspectDirectory(archiveOrDirPath);

        if (!File.Exists(archiveOrDirPath))
            throw new FileNotFoundException("找不到整合包文件。", archiveOrDirPath);

        using var zip = OpenZipSmart(archiveOrDirPath);
        var entries = zip.Entries
            .Where(e => !string.IsNullOrEmpty(e.Name))
            .ToList();

        // Detect optional single top-level wrapper folder
        var commonPrefix = DetectSingleWrapperPrefix(entries);

        ZipArchiveEntry? FindEntry(string relative)
        {
            var target = NormalizeZipPath(commonPrefix + relative);
            return entries.FirstOrDefault(e => NormalizeZipPath(e.FullName).Equals(target, StringComparison.OrdinalIgnoreCase));
        }

        // 1. Modrinth (.mrpack)
        var mrEntry = FindEntry("modrinth.index.json");
        if (mrEntry is not null)
            return ParseModrinth(archiveOrDirPath, zip, mrEntry, commonPrefix);

        // 2. MCBBS / HMCL / PCL2 Standard
        var mcbbsEntry = FindEntry("mcbbs.packmeta");
        if (mcbbsEntry is not null)
            return ParseMcbbs(archiveOrDirPath, zip, mcbbsEntry, commonPrefix);

        // 3. CurseForge (verify manifestType == minecraftModpack and minecraft.version exists)
        var cfEntry = FindEntry("manifest.json");
        if (cfEntry is not null && IsValidCurseForgeManifest(cfEntry))
            return ParseCurseForge(archiveOrDirPath, zip, cfEntry, commonPrefix);

        // 4. MultiMC / Prism
        var mmcEntry = FindEntry("mmc-pack.json");
        var cfgEntry = FindEntry("instance.cfg");
        if (mmcEntry is not null || cfgEntry is not null)
            return ParseMultiMc(archiveOrDirPath, zip, mmcEntry, cfgEntry, commonPrefix);

        // 5. Server pack rejection (legacy server.jar/eula.txt OR modern NeoForge/Forge run.bat/run.sh/user_jvm_args.txt)
        var hasServerMarker = entries.Any(e =>
        {
            var rel = StripPrefix(NormalizeZipPath(e.FullName), commonPrefix);
            return rel.Equals("server.jar", StringComparison.OrdinalIgnoreCase)
                || rel.Equals("eula.txt", StringComparison.OrdinalIgnoreCase)
                || rel.Equals("run.bat", StringComparison.OrdinalIgnoreCase)
                || rel.Equals("run.sh", StringComparison.OrdinalIgnoreCase)
                || rel.Equals("user_jvm_args.txt", StringComparison.OrdinalIgnoreCase)
                || rel.EndsWith("neoforge-server.jar", StringComparison.OrdinalIgnoreCase);
        });
        var hasClientVersions = entries.Any(e =>
            NormalizeZipPath(e.FullName).Contains(".minecraft/versions/", StringComparison.OrdinalIgnoreCase)
            || NormalizeZipPath(e.FullName).Contains("versions/", StringComparison.OrdinalIgnoreCase));

        if (hasServerMarker && !hasClientVersions)
        {
            return new UnifiedModpackPlan
            {
                Format = ModpackFormat.ServerPackUnsupported,
                SourcePath = archiveOrDirPath,
                Name = Path.GetFileNameWithoutExtension(archiveOrDirPath),
                Warnings = new() { "检测到这是独立服务端压缩包（含 server.jar / run.bat / eula.txt），无法直接作为客户端整合包导入。" }
            };
        }

        // 6. PCL2 / Offline lazy package (.minecraft/versions/<name>/ or PCL/Setup.ini or raw mods/)
        var pclSetup = FindEntry("PCL/Setup.ini");
        var hasDotMc = entries.Any(e => StripPrefix(NormalizeZipPath(e.FullName), commonPrefix).StartsWith(".minecraft/", StringComparison.OrdinalIgnoreCase));
        var hasRawMods = entries.Any(e => StripPrefix(NormalizeZipPath(e.FullName), commonPrefix).StartsWith("mods/", StringComparison.OrdinalIgnoreCase));
        if (pclSetup is not null || hasDotMc || hasClientVersions || hasRawMods)
        {
            return ParsePcl2OrOfflineArchive(archiveOrDirPath, zip, entries, pclSetup, commonPrefix);
        }

        return new UnifiedModpackPlan
        {
            Format = ModpackFormat.Unknown,
            SourcePath = archiveOrDirPath,
            Name = Path.GetFileNameWithoutExtension(archiveOrDirPath),
            Warnings = new() { "无法识别该压缩包的整合包结构（未找到 modrinth.index.json、mcbbs.packmeta、manifest.json、mmc-pack.json 或 .minecraft 目录）。" }
        };
    }

    private static UnifiedModpackPlan InspectDirectory(string dirPath)
    {
        var hasPcl = File.Exists(Path.Combine(dirPath, "PCL", "Setup.ini"));
        var hasDotMc = Directory.Exists(Path.Combine(dirPath, ".minecraft"));
        var hasVersions = Directory.Exists(Path.Combine(dirPath, "versions"));
        var hasServerMarker = File.Exists(Path.Combine(dirPath, "server.jar"))
            || File.Exists(Path.Combine(dirPath, "eula.txt"))
            || File.Exists(Path.Combine(dirPath, "run.bat"))
            || File.Exists(Path.Combine(dirPath, "user_jvm_args.txt"));

        if (hasServerMarker && !hasDotMc && !hasVersions && !hasPcl)
        {
            return new UnifiedModpackPlan
            {
                Format = ModpackFormat.ServerPackUnsupported,
                SourcePath = dirPath,
                Name = Path.GetFileName(dirPath),
                Warnings = new() { "检测到所选目录为独立服务端目录，无法作为客户端实例导入。" }
            };
        }

        var hasMods = Directory.Exists(Path.Combine(dirPath, "mods"));
        if (hasPcl || hasDotMc || hasVersions || hasMods)
        {
            return new UnifiedModpackPlan
            {
                Format = ModpackFormat.Pcl2Package,
                SourcePath = dirPath,
                Name = Path.GetFileName(dirPath),
                OverridesRootInZip = ""
            };
        }

        return new UnifiedModpackPlan
        {
            Format = ModpackFormat.Unknown,
            SourcePath = dirPath,
            Name = Path.GetFileName(dirPath),
            Warnings = new() { "所选目录不是有效的 Minecraft 实例或整合包目录。" }
        };
    }

    private static bool IsValidCurseForgeManifest(ZipArchiveEntry entry)
    {
        try
        {
            using var doc = JsonDocument.Parse(ReadEntryTextSmart(entry));
            var r = doc.RootElement;
            var hasType = r.TryGetProperty("manifestType", out var mt) &&
                          string.Equals(mt.GetString(), "minecraftModpack", StringComparison.OrdinalIgnoreCase);
            var hasMc = r.TryGetProperty("minecraft", out var mc) &&
                        mc.ValueKind == JsonValueKind.Object &&
                        mc.TryGetProperty("version", out var v) &&
                        v.ValueKind == JsonValueKind.String;
            return hasType && hasMc;
        }
        catch
        {
            return false;
        }
    }

    private static UnifiedModpackPlan ParseModrinth(string path, ZipArchive zip, ZipArchiveEntry entry, string prefix)
    {
        using var doc = JsonDocument.Parse(ReadEntryTextSmart(entry));
        var root = doc.RootElement;
        var name = root.TryGetProperty("name", out var n) ? n.GetString() ?? Path.GetFileNameWithoutExtension(path) : Path.GetFileNameWithoutExtension(path);
        var ver = root.TryGetProperty("versionId", out var v) ? v.GetString() ?? "1.0.0" : "1.0.0";
        var summary = root.TryGetProperty("summary", out var s) ? s.GetString() ?? "" : "";

        string mcVer = "1.21.1";
        var loader = ModLoaderType.Vanilla;
        string? loaderVer = null;

        if (root.TryGetProperty("dependencies", out var deps) && deps.ValueKind == JsonValueKind.Object)
        {
            if (deps.TryGetProperty("minecraft", out var mv)) mcVer = mv.GetString() ?? mcVer;
            if (deps.TryGetProperty("neoforge", out var nf)) { loader = ModLoaderType.NeoForge; loaderVer = nf.GetString(); }
            else if (deps.TryGetProperty("forge", out var fg)) { loader = ModLoaderType.Forge; loaderVer = fg.GetString(); }
            else if (deps.TryGetProperty("fabric-loader", out var fb)) { loader = ModLoaderType.Fabric; loaderVer = fb.GetString(); }
            else if (deps.TryGetProperty("quilt-loader", out var ql)) { loader = ModLoaderType.Quilt; loaderVer = ql.GetString(); }
        }

        var remoteFiles = new List<ModpackRemoteFile>();
        if (root.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in files.EnumerateArray())
            {
                if (f.TryGetProperty("env", out var env) && env.ValueKind == JsonValueKind.Object &&
                    env.TryGetProperty("client", out var ce) && ce.GetString() == "unsupported")
                    continue;

                var relPath = f.GetProperty("path").GetString() ?? "";
                var urls = new List<string>();
                if (f.TryGetProperty("downloads", out var dls) && dls.ValueKind == JsonValueKind.Array)
                    foreach (var u in dls.EnumerateArray())
                        if (u.GetString() is string us && !string.IsNullOrWhiteSpace(us)) urls.Add(us);

                string? sha1 = null, sha512 = null;
                if (f.TryGetProperty("hashes", out var hashes) && hashes.ValueKind == JsonValueKind.Object)
                {
                    if (hashes.TryGetProperty("sha1", out var s1)) sha1 = s1.GetString();
                    if (hashes.TryGetProperty("sha512", out var s5)) sha512 = s5.GetString();
                }

                long? size = f.TryGetProperty("fileSize", out var fs) && fs.TryGetInt64(out var sz) ? sz : null;
                remoteFiles.Add(new ModpackRemoteFile
                {
                    RelativePath = relPath,
                    DownloadUrls = urls,
                    Sha1 = sha1,
                    Sha512 = sha512,
                    FileSize = size
                });
            }
        }

        var ovPrefix = NormalizeZipPath(prefix + "overrides/");
        var clientOvPrefix = NormalizeZipPath(prefix + "client-overrides/");
        var ovCount = zip.Entries.Count(e => !string.IsNullOrEmpty(e.Name) &&
            (NormalizeZipPath(e.FullName).StartsWith(ovPrefix, StringComparison.OrdinalIgnoreCase) ||
             NormalizeZipPath(e.FullName).StartsWith(clientOvPrefix, StringComparison.OrdinalIgnoreCase)));

        return new UnifiedModpackPlan
        {
            Format = ModpackFormat.ModrinthMrpack,
            SourcePath = path,
            Name = name,
            Version = ver,
            Summary = summary,
            McVersion = mcVer,
            LoaderType = loader,
            LoaderVersion = loaderVer,
            OverridesRootInZip = ovPrefix,
            ClientOverridesRootInZip = clientOvPrefix,
            RemoteFiles = remoteFiles,
            OverrideEntryCount = ovCount
        };
    }

    private static UnifiedModpackPlan ParseMcbbs(string path, ZipArchive zip, ZipArchiveEntry entry, string prefix)
    {
        using var doc = JsonDocument.Parse(ReadEntryTextSmart(entry));
        var root = doc.RootElement;
        var name = root.TryGetProperty("name", out var n) ? n.GetString() ?? Path.GetFileNameWithoutExtension(path) : Path.GetFileNameWithoutExtension(path);
        var ver = root.TryGetProperty("version", out var v) ? v.GetString() ?? "1.0.0" : "1.0.0";
        var author = root.TryGetProperty("author", out var a) ? a.GetString() ?? "" : "";
        var summary = root.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "";

        int recMem = 5120;
        string? jvmArgs = null;
        if (root.TryGetProperty("launchInfo", out var li) && li.ValueKind == JsonValueKind.Object)
        {
            if (li.TryGetProperty("minMemory", out var mm) && mm.TryGetInt32(out var mb) && mb >= 1024)
                recMem = mb;
            if (li.TryGetProperty("javaArgument", out var ja) && ja.ValueKind == JsonValueKind.Array)
                jvmArgs = string.Join(" ", ja.EnumerateArray().Select(x => x.GetString()).Where(x => !string.IsNullOrWhiteSpace(x)));
        }

        string mcVer = "1.21.1";
        var loader = ModLoaderType.Vanilla;
        string? loaderVer = null;
        var hasOptiFine = false;
        var warnings = new List<string>();

        if (root.TryGetProperty("addons", out var addons) && addons.ValueKind == JsonValueKind.Array)
        {
            foreach (var ad in addons.EnumerateArray())
            {
                var id = ad.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
                var av = ad.TryGetProperty("version", out var vEl) ? vEl.GetString() : null;
                if (id.Equals("game", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(av)) mcVer = av;
                else if (id.Equals("neoforge", StringComparison.OrdinalIgnoreCase)) { loader = ModLoaderType.NeoForge; loaderVer = av; }
                else if (id.Equals("forge", StringComparison.OrdinalIgnoreCase)) { loader = ModLoaderType.Forge; loaderVer = av; }
                else if (id.Equals("fabric", StringComparison.OrdinalIgnoreCase)) { loader = ModLoaderType.Fabric; loaderVer = av; }
                else if (id.Equals("quilt", StringComparison.OrdinalIgnoreCase)) { loader = ModLoaderType.Quilt; loaderVer = av; }
                else if (id.Equals("optifine", StringComparison.OrdinalIgnoreCase))
                {
                    hasOptiFine = true;
                    warnings.Add($"该整合包声明了 OptiFine ({av ?? "未知版本"})，请导入后按提示前往 OptiFine 官网下载并拖入 mods 文件夹。");
                }
            }
        }

        var remoteFiles = new List<ModpackRemoteFile>();
        if (root.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in files.EnumerateArray())
            {
                var type = f.TryGetProperty("type", out var te) ? te.GetString() ?? "" : "";
                var relPath = f.TryGetProperty("path", out var pe) ? pe.GetString() ?? "" : "";
                if (type.Equals("curse", StringComparison.OrdinalIgnoreCase))
                {
                    int? pid = f.TryGetProperty("projectID", out var pEl) && pEl.TryGetInt32(out var pi) ? pi : null;
                    int? fid = f.TryGetProperty("fileID", out var fEl) && fEl.TryGetInt32(out var fi) ? fi : null;
                    remoteFiles.Add(new ModpackRemoteFile { RelativePath = relPath, CurseProjectId = pid, CurseFileId = fid });
                }
                else if (f.TryGetProperty("url", out var urlEl) && urlEl.GetString() is string url && !string.IsNullOrWhiteSpace(url))
                {
                    var sha1 = f.TryGetProperty("hash", out var hEl) ? hEl.GetString() : null;
                    remoteFiles.Add(new ModpackRemoteFile { RelativePath = relPath, DownloadUrls = new() { url }, Sha1 = sha1 });
                }
            }
        }

        var ovPrefix = NormalizeZipPath(prefix + "overrides/");
        var ovCount = zip.Entries.Count(e => !string.IsNullOrEmpty(e.Name) && NormalizeZipPath(e.FullName).StartsWith(ovPrefix, StringComparison.OrdinalIgnoreCase));

        return new UnifiedModpackPlan
        {
            Format = ModpackFormat.McbbsHmcl,
            SourcePath = path,
            Name = name,
            Version = ver,
            Author = author,
            Summary = summary,
            McVersion = mcVer,
            LoaderType = loader,
            LoaderVersion = loaderVer,
            RecommendedMemoryMb = recMem,
            JvmArgs = jvmArgs,
            OverridesRootInZip = ovPrefix,
            RemoteFiles = remoteFiles,
            OverrideEntryCount = ovCount,
            HasOptiFineAddon = hasOptiFine,
            Warnings = warnings
        };
    }

    private static UnifiedModpackPlan ParseCurseForge(string path, ZipArchive zip, ZipArchiveEntry entry, string prefix)
    {
        using var doc = JsonDocument.Parse(ReadEntryTextSmart(entry));
        var root = doc.RootElement;
        var name = root.TryGetProperty("name", out var n) ? n.GetString() ?? Path.GetFileNameWithoutExtension(path) : Path.GetFileNameWithoutExtension(path);
        var ver = root.TryGetProperty("version", out var v) ? v.GetString() ?? "1.0.0" : "1.0.0";
        var author = root.TryGetProperty("author", out var a) ? a.GetString() ?? "" : "";
        var overridesName = root.TryGetProperty("overrides", out var ov) ? ov.GetString() ?? "overrides" : "overrides";

        string mcVer = "1.21.1";
        var loader = ModLoaderType.Vanilla;
        string? loaderVer = null;

        if (root.TryGetProperty("minecraft", out var mc) && mc.ValueKind == JsonValueKind.Object)
        {
            if (mc.TryGetProperty("version", out var mv)) mcVer = mv.GetString() ?? mcVer;
            if (mc.TryGetProperty("modLoaders", out var mls) && mls.ValueKind == JsonValueKind.Array)
            {
                foreach (var ml in mls.EnumerateArray())
                {
                    var id = ml.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
                    if (id.StartsWith("neoforge-", StringComparison.OrdinalIgnoreCase)) { loader = ModLoaderType.NeoForge; loaderVer = id["neoforge-".Length..]; break; }
                    if (id.StartsWith("forge-", StringComparison.OrdinalIgnoreCase)) { loader = ModLoaderType.Forge; loaderVer = id["forge-".Length..]; break; }
                    if (id.StartsWith("fabric-", StringComparison.OrdinalIgnoreCase)) { loader = ModLoaderType.Fabric; loaderVer = id["fabric-".Length..]; break; }
                    if (id.StartsWith("quilt-", StringComparison.OrdinalIgnoreCase)) { loader = ModLoaderType.Quilt; loaderVer = id["quilt-".Length..]; break; }
                }
            }
        }

        var remoteFiles = new List<ModpackRemoteFile>();
        if (root.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in files.EnumerateArray())
            {
                int? pid = f.TryGetProperty("projectID", out var pEl) && pEl.TryGetInt32(out var pi) ? pi : null;
                int? fid = f.TryGetProperty("fileID", out var fEl) && fEl.TryGetInt32(out var fi) ? fi : null;
                if (pid.HasValue && fid.HasValue)
                {
                    remoteFiles.Add(new ModpackRemoteFile
                    {
                        RelativePath = $"mods/cf-{pid}-{fid}.jar",
                        CurseProjectId = pid,
                        CurseFileId = fid
                    });
                }
            }
        }

        var ovPrefix = NormalizeZipPath(prefix + overridesName.TrimEnd('/') + "/");
        var ovCount = zip.Entries.Count(e => !string.IsNullOrEmpty(e.Name) && NormalizeZipPath(e.FullName).StartsWith(ovPrefix, StringComparison.OrdinalIgnoreCase));

        return new UnifiedModpackPlan
        {
            Format = ModpackFormat.CurseForge,
            SourcePath = path,
            Name = name,
            Version = ver,
            Author = author,
            McVersion = mcVer,
            LoaderType = loader,
            LoaderVersion = loaderVer,
            OverridesRootInZip = ovPrefix,
            RemoteFiles = remoteFiles,
            OverrideEntryCount = ovCount
        };
    }

    private static UnifiedModpackPlan ParseMultiMc(string path, ZipArchive zip, ZipArchiveEntry? mmcEntry, ZipArchiveEntry? cfgEntry, string prefix)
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

    private static UnifiedModpackPlan ParsePcl2OrOfflineArchive(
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

    public static ZipArchive OpenZipSmart(string archivePath)
    {
        var utf8Zip = ZipFile.OpenRead(archivePath);
        if (utf8Zip.Entries.Any(e => e.FullName.Contains('\uFFFD')))
        {
            utf8Zip.Dispose();
            return ZipFile.Open(archivePath, ZipArchiveMode.Read, Encoding.GetEncoding("GB18030"));
        }
        return utf8Zip;
    }

    public static string ReadEntryTextSmart(ZipArchiveEntry entry)
    {
        using var s = entry.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return InstanceManager.DecodeBytesSmart(ms.ToArray());
    }

    public static string NormalizeZipPath(string p) => p.Replace('\\', '/').TrimStart('/');

    private static string DetectSingleWrapperPrefix(List<ZipArchiveEntry> entries)
    {
        if (entries.Count == 0) return "";
        var firstSegments = entries
            .Select(e => NormalizeZipPath(e.FullName))
            .Select(p => p.Contains('/') ? p[..(p.IndexOf('/') + 1)] : "")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (firstSegments.Count == 1 && !string.IsNullOrEmpty(firstSegments[0]))
        {
            var seg = firstSegments[0].TrimEnd('/');
            var reserved = new[] { ".minecraft", "minecraft", "overrides", "mods", "config", "PCL", "versions" };
            if (!reserved.Contains(seg, StringComparer.OrdinalIgnoreCase))
                return firstSegments[0];
        }
        return "";
    }

    private static string StripPrefix(string path, string prefix)
    {
        if (!string.IsNullOrEmpty(prefix) && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return path[prefix.Length..];
        return path;
    }
}

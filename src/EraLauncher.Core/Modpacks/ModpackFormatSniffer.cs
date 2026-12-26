using static EraLauncher.Core.Modpacks.OnlinePackParsers;
using static EraLauncher.Core.Modpacks.OfflinePackParsers;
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

    internal static bool IsValidCurseForgeManifest(ZipArchiveEntry entry)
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

    public static ZipArchive OpenZipSmart(string archivePath) => ArchiveReader.Open(archivePath);

    public static string ReadEntryTextSmart(ZipArchiveEntry entry)
    {
        using var s = entry.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return LegacyText.DecodeBytesSmart(ms.ToArray());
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

    internal static string StripPrefix(string path, string prefix)
    {
        if (!string.IsNullOrEmpty(prefix) && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return path[prefix.Length..];
        return path;
    }
}

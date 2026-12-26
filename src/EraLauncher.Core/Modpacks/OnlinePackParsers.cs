using static EraLauncher.Core.Modpacks.ModpackFormatSniffer;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EraLauncher.Core.Instances;

namespace EraLauncher.Core.Modpacks;

internal static class OnlinePackParsers
{
    internal static UnifiedModpackPlan ParseModrinth(string path, ZipArchive zip, ZipArchiveEntry entry, string prefix)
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

    internal static UnifiedModpackPlan ParseMcbbs(string path, ZipArchive zip, ZipArchiveEntry entry, string prefix)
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

    internal static UnifiedModpackPlan ParseCurseForge(string path, ZipArchive zip, ZipArchiveEntry entry, string prefix)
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

}

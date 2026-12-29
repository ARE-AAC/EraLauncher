using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using EraLauncher.Core.Config;
using EraLauncher.Core.Discover;
using EraLauncher.Core.Infrastructure;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;
using EraLauncher.Core.Maintenance;
using EraLauncher.Core.Maps;
using EraLauncher.Core.Modpacks;

namespace EraLauncher.Core.Vault;

public sealed record VaultItem
{
    public required string Kind { get; init; } // mod | shader | resourcepack | datapack | map | modpack
    public required string FileName { get; init; }
    public required string FilePath { get; init; }
    public long SizeBytes { get; init; }
    public DateTimeOffset AddedUtc { get; init; }
    public string DisplayName { get; init; } = "";
    public string? Loader { get; init; }
    public string? Version { get; init; }
    public string? McVersion { get; init; }
    public string? SourceUrl { get; init; }
    public bool HasChineseLang { get; init; }
}

public sealed record VaultSummary(int TotalCount, long TotalBytes, Dictionary<string, int> Counts);

public sealed record VaultDeployRef(string Kind, string FileName);

public sealed record VaultDeployReport(
    int InstalledCount,
    int SkippedCount,
    List<string> InstalledNames,
    List<string> Errors);

internal sealed record VaultMetaEntry
{
    public string? DisplayName { get; init; }
    public string? Loader { get; init; }
    public string? Version { get; init; }
    public string? McVersion { get; init; }
    public string? SourceUrl { get; init; }
    public DateTimeOffset AddedUtc { get; init; }
}

internal sealed class ResourceVaultService(
    AppPaths paths,
    InstanceManager instances,
    DiscoverService discover,
    MapArchiveInstaller worlds,
    ModpackImporter importer,
    HttpClient downloadHttp)
{
    private readonly object _metaLock = new();
    private string MetaFile => Path.Combine(paths.VaultDir, "vault-meta.json");

    public IReadOnlyList<VaultItem> List(string? kindFilter = null)
    {
        EnsureVaultFolders();
        var meta = LoadMeta();
        var kinds = string.IsNullOrWhiteSpace(kindFilter) || kindFilter.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? ResourceVaultClassifier.AllKinds
            : [ResourceVaultClassifier.NormalizeKind(kindFilter)];

        var list = new List<VaultItem>();
        foreach (var kind in kinds)
        {
            var dir = KindDir(kind);
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                if (!ResourceVaultClassifier.IsSupportedArchive(file)) continue;
                list.Add(BuildItem(kind, file, meta));
            }
        }
        return list.OrderByDescending(i => i.AddedUtc).ThenBy(i => i.FileName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public VaultSummary Summary()
    {
        var all = List();
        var counts = ResourceVaultClassifier.AllKinds.ToDictionary(k => k, _ => 0, StringComparer.OrdinalIgnoreCase);
        long bytes = 0;
        foreach (var item in all)
        {
            counts[item.Kind] = counts.GetValueOrDefault(item.Kind) + 1;
            bytes += item.SizeBytes;
        }
        return new VaultSummary(all.Count, bytes, counts);
    }

    public VaultItem ImportLocalFile(
        string sourceFilePath,
        string? hintKind = null,
        string? displayName = null,
        string? sourceUrl = null,
        string? mcVersion = null,
        string? loader = null)
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
            throw new FileNotFoundException("找不到要存入资源库的本地文件。", sourceFilePath);
        if (!ResourceVaultClassifier.IsSupportedArchive(sourceFilePath))
            throw new InvalidDataException("资源库仅支持 .jar / .zip / .mrpack 文件。");

        EnsureVaultFolders();
        var kind = ResourceVaultClassifier.DetectKind(sourceFilePath, hintKind);
        var dir = KindDir(kind);
        var safeName = SanitizeFileName(Path.GetFileName(sourceFilePath));
        var destPath = ResolveUniqueDestination(dir, safeName, sourceFilePath);
        if (!Path.GetFullPath(sourceFilePath).Equals(Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase)
            && !File.Exists(destPath))
        {
            File.Copy(sourceFilePath, destPath, overwrite: false);
        }

        var finalName = Path.GetFileName(destPath);
        UpdateMeta(m =>
        {
            m[MetaKey(kind, finalName)] = new VaultMetaEntry
            {
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim(),
                SourceUrl = string.IsNullOrWhiteSpace(sourceUrl) ? null : sourceUrl.Trim(),
                McVersion = string.IsNullOrWhiteSpace(mcVersion) ? null : mcVersion.Trim(),
                Loader = string.IsNullOrWhiteSpace(loader) ? null : loader.Trim(),
                AddedUtc = DateTimeOffset.UtcNow
            };
        });
        return BuildItem(kind, destPath, LoadMeta());
    }

    public async Task<VaultItem> DownloadModrinthToVaultAsync(
        string projectId,
        string channel,
        string? title,
        string? mcVersion,
        string? loader,
        IProgress<TransferProgress>? progress,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(projectId))
            throw new ArgumentException("缺少项目 ID。");

        progress?.Report(new TransferProgress("解析 Modrinth 最新文件...", 10));
        var normKind = ResourceVaultClassifier.NormalizeKind(channel);
        var queryLoader = normKind == "mod" && !string.IsNullOrWhiteSpace(loader) && !loader.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? loader.ToLowerInvariant()
            : null;
        var resolved = await discover.ResolveLatestDownloadAsync(projectId, mcVersion, queryLoader, ct)
            ?? await discover.ResolveLatestDownloadAsync(projectId, null, queryLoader, ct)
            ?? await discover.ResolveLatestDownloadAsync(projectId, null, null, ct)
            ?? throw new InvalidDataException("未找到可下载的发行文件。");

        EnsureVaultFolders();
        var dir = KindDir(normKind);
        var safeName = SanitizeFileName(resolved.FileName);
        var tempFile = Path.Combine(paths.CacheDir, $"vault-{Guid.NewGuid():N}{Path.GetExtension(safeName)}");
        Directory.CreateDirectory(paths.CacheDir);
        try
        {
            var client = new ResilientDownloadClient(downloadHttp, 90);
            await client.DownloadAsync(
                [("Modrinth", resolved.DownloadUrl)],
                null,
                tempFile,
                limit: 512L << 20,
                concurrency: 4,
                (pct, msg) => progress?.Report(new TransferProgress($"正在存入资源库：{safeName}", pct, Detail: msg)),
                ct);

            var destPath = ResolveUniqueDestination(dir, safeName, tempFile);
            if (!File.Exists(destPath)) File.Move(tempFile, destPath);
            else File.Delete(tempFile);

            var finalName = Path.GetFileName(destPath);
            UpdateMeta(m =>
            {
                m[MetaKey(normKind, finalName)] = new VaultMetaEntry
                {
                    DisplayName = string.IsNullOrWhiteSpace(title) ? null : title.Trim(),
                    Version = resolved.VersionNumber,
                    McVersion = string.IsNullOrWhiteSpace(mcVersion) ? null : mcVersion.Trim(),
                    Loader = queryLoader,
                    SourceUrl = $"https://modrinth.com/project/{projectId}",
                    AddedUtc = DateTimeOffset.UtcNow
                };
            });
            progress?.Report(new TransferProgress("已存入个人资源库", 100, Detail: finalName));
            return BuildItem(normKind, destPath, LoadMeta());
        }
        finally
        {
            if (File.Exists(tempFile)) try { File.Delete(tempFile); } catch { }
        }
    }

    public async Task<VaultDeployReport> InstallToInstanceAsync(
        string instanceId,
        IReadOnlyList<VaultDeployRef> items,
        CancellationToken ct = default)
    {
        var inst = await instances.GetAsync(instanceId, ct)
            ?? throw new KeyNotFoundException("找不到目标游戏实例。");
        var installed = new List<string>();
        var errors = new List<string>();
        int skipped = 0;

        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var kind = ResourceVaultClassifier.NormalizeKind(item.Kind);
                var src = ResolveSafeExistingFile(kind, item.FileName);
                if (kind == "modpack")
                {
                    errors.Add($"{item.FileName}：整合包请使用「导入为新实例」功能。");
                    continue;
                }
                if (kind == "map")
                {
                    var w = worlds.Install(inst.GameDir, src, null, ct);
                    installed.Add(w.Name);
                    continue;
                }

                var subDir = kind switch
                {
                    "mod" => "mods",
                    "shader" => "shaderpacks",
                    "datapack" => "datapacks",
                    _ => "resourcepacks"
                };
                var targetDir = Path.Combine(inst.GameDir, subDir);
                Directory.CreateDirectory(targetDir);
                var dest = Path.Combine(targetDir, Path.GetFileName(src));
                if (File.Exists(dest) && FilesMatch(src, dest))
                {
                    skipped++;
                    continue;
                }
                File.Copy(src, dest, overwrite: true);
                installed.Add(Path.GetFileName(src));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or FileNotFoundException)
            {
                errors.Add($"{item.FileName}：{ex.Message}");
            }
        }
        return new VaultDeployReport(installed.Count, skipped, installed, errors);
    }

    public async Task<ImportResult> ImportModpackFromVaultAsync(
        string fileName,
        string? customName,
        IProgress<TransferProgress>? progress,
        CancellationToken ct = default)
    {
        var src = ResolveSafeExistingFile("modpack", fileName);
        var options = new ImportOptions { CustomInstanceName = string.IsNullOrWhiteSpace(customName) ? null : customName.Trim() };
        return await importer.ImportAsync(src, options, progress, ct);
    }

    public long Delete(string kind, string fileName)
    {
        var norm = ResourceVaultClassifier.NormalizeKind(kind);
        var path = ResolveSafeExistingFile(norm, fileName);
        var size = new FileInfo(path).Length;
        File.Delete(path);
        UpdateMeta(m => m.Remove(MetaKey(norm, Path.GetFileName(path))));
        return size;
    }

    public string OpenFolder(string? kind = null)
    {
        EnsureVaultFolders();
        var dir = string.IsNullOrWhiteSpace(kind) || kind.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? paths.VaultDir
            : KindDir(ResourceVaultClassifier.NormalizeKind(kind));
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        return dir;
    }

    private static VaultItem BuildItem(string kind, string filePath, Dictionary<string, VaultMetaEntry> meta)
    {
        var fi = new FileInfo(filePath);
        meta.TryGetValue(MetaKey(kind, fi.Name), out var m);
        string display = m?.DisplayName ?? Path.GetFileNameWithoutExtension(fi.Name);
        string? loader = m?.Loader;
        string? version = m?.Version;
        bool hasZh = false;

        if (kind == "mod")
        {
            var inspected = ModJarInspector.Inspect(filePath, enabled: true);
            if (!string.IsNullOrWhiteSpace(inspected.DisplayName) && string.IsNullOrWhiteSpace(m?.DisplayName))
                display = inspected.DisplayName;
            loader ??= inspected.Loader;
            version ??= inspected.Version;
            hasZh = inspected.HasChineseLang;
        }

        return new VaultItem
        {
            Kind = kind,
            FileName = fi.Name,
            FilePath = fi.FullName,
            SizeBytes = fi.Length,
            AddedUtc = m?.AddedUtc is { Year: > 2000 } dt ? dt : fi.LastWriteTimeUtc,
            DisplayName = display,
            Loader = loader,
            Version = version,
            McVersion = m?.McVersion,
            SourceUrl = m?.SourceUrl,
            HasChineseLang = hasZh
        };
    }

    private void EnsureVaultFolders()
    {
        Directory.CreateDirectory(paths.VaultDir);
        foreach (var k in ResourceVaultClassifier.AllKinds)
            Directory.CreateDirectory(KindDir(k));
    }

    private string KindDir(string kind) => Path.Combine(paths.VaultDir, ResourceVaultClassifier.FolderName(kind));

    private string ResolveSafeExistingFile(string kind, string fileName)
    {
        var safe = SanitizeFileName(fileName);
        var root = Path.GetFullPath(KindDir(kind));
        var full = Path.GetFullPath(Path.Combine(root, safe));
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("非法的文件路径。");
        if (!File.Exists(full))
            throw new FileNotFoundException("资源库中找不到指定文件。", safe);
        return full;
    }

    private static string SanitizeFileName(string raw)
    {
        var name = Path.GetFileName(raw ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name) || name is "." or "..")
            throw new InvalidDataException("文件名无效。");
        foreach (var ch in Path.GetInvalidFileNameChars())
            name = name.Replace(ch, '_');
        return name;
    }

    private static string ResolveUniqueDestination(string dir, string fileName, string candidateFile)
    {
        var dest = Path.Combine(dir, fileName);
        if (!File.Exists(dest) || FilesMatch(dest, candidateFile)) return dest;

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (int i = 2; i < 1000; i++)
        {
            var next = Path.Combine(dir, $"{stem}-{i}{ext}");
            if (!File.Exists(next) || FilesMatch(next, candidateFile)) return next;
        }
        return Path.Combine(dir, $"{stem}-{Guid.NewGuid():N}{ext}");
    }

    private static bool FilesMatch(string a, string b)
    {
        var fa = new FileInfo(a);
        var fb = new FileInfo(b);
        if (fa.Length != fb.Length) return false;
        using var sa = File.OpenRead(a);
        using var sb = File.OpenRead(b);
        return SHA256.HashData(sa).SequenceEqual(SHA256.HashData(sb));
    }

    private static string MetaKey(string kind, string fileName) => $"{kind}/{fileName}";

    private Dictionary<string, VaultMetaEntry> LoadMeta()
    {
        lock (_metaLock)
        {
            if (!File.Exists(MetaFile)) return new(StringComparer.OrdinalIgnoreCase);
            try
            {
                var parsed = EraJson.Read<Dictionary<string, VaultMetaEntry>>(File.ReadAllText(MetaFile));
                return new Dictionary<string, VaultMetaEntry>(parsed, StringComparer.OrdinalIgnoreCase);
            }
            catch
            {
                return new(StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    private void UpdateMeta(Action<Dictionary<string, VaultMetaEntry>> mutate)
    {
        lock (_metaLock)
        {
            var map = LoadMeta();
            mutate(map);
            Directory.CreateDirectory(paths.VaultDir);
            var tmp = MetaFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(map, EraJson.File));
            File.Move(tmp, MetaFile, overwrite: true);
        }
    }
}

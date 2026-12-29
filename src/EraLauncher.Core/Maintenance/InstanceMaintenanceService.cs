using System.IO.Compression;
using System.Text;
using EraLauncher.Core.Config;
using EraLauncher.Core.Instances;

namespace EraLauncher.Core.Maintenance;

public sealed class InstanceMaintenanceService(AppPaths paths, InstanceManager instances)
{
    public InstanceStorageSummary InspectStorage(EraInstance inst)
    {
        var measureRoot = ResolveManagedRoot(inst) ?? inst.GameDir;
        var total = SafeDirectorySize(measureRoot);
        var modsDir = Path.Combine(inst.GameDir, "mods");
        var savesDir = Path.Combine(inst.GameDir, "saves");
        var backupsBytes = SafeDirectorySize(Path.Combine(inst.GameDir, ".era-pack", "backups"));
        var managedRoot = ResolveManagedRoot(inst);
        if (managedRoot is not null)
        {
            backupsBytes += SafeDirectorySize(Path.Combine(managedRoot, "backups"));
        }

        var worlds = ListContent(inst, "world");
        var mods = ListContent(inst, "mod");
        var shaders = ListContent(inst, "shader");
        var rps = ListContent(inst, "resourcepack");

        return new InstanceStorageSummary(
            inst.Id,
            inst.Name,
            inst.IsExternalManaged,
            inst.GameDir,
            total,
            SafeDirectorySize(modsDir),
            SafeDirectorySize(savesDir),
            backupsBytes,
            worlds.Count,
            mods.Count,
            shaders.Count,
            rps.Count);
    }

    public async Task<UninstallInstanceResult> UninstallAsync(
        string instanceId,
        bool deleteDiskFiles,
        string? backupSavesPath,
        CancellationToken ct = default)
    {
        var inst = await instances.GetAsync(instanceId, ct)
            ?? throw new KeyNotFoundException("未找到指定的游戏实例。");

        string? savedBackup = null;
        if (!string.IsNullOrWhiteSpace(backupSavesPath))
        {
            savedBackup = BackupAllSaves(inst, backupSavesPath, ct);
        }

        var canDeleteDisk = deleteDiskFiles && !inst.IsExternalManaged;
        long freedBytes = 0;
        if (canDeleteDisk)
        {
            var managedRoot = ResolveManagedRoot(inst);
            if (managedRoot is not null && Directory.Exists(managedRoot))
            {
                freedBytes = SafeDirectorySize(managedRoot);
            }
        }

        await instances.DeleteAsync(inst.Id, canDeleteDisk, ct);

        return new UninstallInstanceResult(
            Deleted: true,
            RemovedFromDisk: canDeleteDisk,
            FreedBytes: canDeleteDisk ? freedBytes : 0,
            SavesBackupPath: savedBackup);
    }

    public static string? BackupAllSaves(EraInstance inst, string outputZipPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(outputZipPath)) return null;
        var savesDir = Path.Combine(inst.GameDir, "saves");
        if (!Directory.Exists(savesDir)) return null;

        var fullOut = Path.GetFullPath(outputZipPath);
        if (fullOut.StartsWith(@"\\", StringComparison.Ordinal))
            throw new ArgumentException("备份路径必须是本机绝对路径。");

        var entries = CollectSafeFiles(savesDir, savesDir).ToList();
        if (entries.Count == 0) return null;

        LocalFiles.Replace(fullOut, stream =>
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true, new UTF8Encoding(false));
            foreach (var (fullPath, relPath) in entries)
            {
                ct.ThrowIfCancellationRequested();
                zip.CreateEntryFromFile(fullPath, relPath, CompressionLevel.Optimal);
            }
        });

        return fullOut;
    }

    public static IReadOnlyList<InstanceContentItem> ListContent(EraInstance inst, string kind)
    {
        var (dir, normalized) = ResolveContentDirectory(inst, kind);
        if (!Directory.Exists(dir)) return [];

        var list = new List<InstanceContentItem>();
        if (normalized == "mod")
        {
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                if (IsReparsePoint(file)) continue;
                var name = Path.GetFileName(file);
                var isEnabled = name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);
                var isDisabled = name.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase);
                if (!isEnabled && !isDisabled) continue;
                var info = new FileInfo(file);
                list.Add(new InstanceContentItem("mod", name, info.Length, isEnabled, false, info.LastWriteTimeUtc));
            }
        }
        else if (normalized == "world")
        {
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                if (IsReparsePoint(sub)) continue;
                if (!File.Exists(Path.Combine(sub, "level.dat"))) continue;
                var info = new DirectoryInfo(sub);
                list.Add(new InstanceContentItem("world", info.Name, SafeDirectorySize(sub), true, true, info.LastWriteTimeUtc));
            }
        }
        else
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.zip"))
            {
                if (IsReparsePoint(file)) continue;
                var info = new FileInfo(file);
                list.Add(new InstanceContentItem(normalized, info.Name, info.Length, true, false, info.LastWriteTimeUtc));
            }
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                if (IsReparsePoint(sub)) continue;
                var info = new DirectoryInfo(sub);
                list.Add(new InstanceContentItem(normalized, info.Name, SafeDirectorySize(sub), true, true, info.LastWriteTimeUtc));
            }
        }

        return list.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static async Task<InstalledModDetail> InspectModAsync(
        EraInstance inst, string name, HttpClient? http = null, CancellationToken ct = default)
    {
        var (dir, _) = ResolveContentDirectory(inst, "mod");
        var path = LocalFiles.Child(dir, name);
        if (!File.Exists(path))
            throw new FileNotFoundException($"未找到 Mod 文件：{name}");
        var enabled = name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);
        if (!enabled && !name.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("仅支持查看 .jar / .jar.disabled 模组详情。");

        var detail = ModJarInspector.Inspect(path, enabled);
        if (http is null || string.IsNullOrWhiteSpace(detail.Sha1))
            return detail;

        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(2.5));
            using var req = new HttpRequestMessage(HttpMethod.Get,
                $"https://api.modrinth.com/v2/version_file/{detail.Sha1}?algorithm=sha1");
            req.Headers.UserAgent.ParseAdd("StarEraLauncher/0.8.8 (https://github.com/ARE-AAC/EraLauncher)");
            using var resp = await http.SendAsync(req, limit.Token).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                using var doc = System.Text.Json.JsonDocument.Parse(await resp.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false));
                if (doc.RootElement.TryGetProperty("project_id", out var pid) && pid.GetString() is { Length: > 0 } projectId)
                    return detail with { ModrinthUrl = $"https://modrinth.com/mod/{Uri.EscapeDataString(projectId)}" };
            }
        }
        catch { }

        return detail;
    }

    public static InstanceContentItem ToggleContent(EraInstance inst, string kind, string name, bool enabled)
    {
        var (dir, normalized) = ResolveContentDirectory(inst, kind);
        if (normalized != "mod")
            throw new InvalidOperationException("当前仅支持对 Mod 执行一键启用/禁用切换。");

        var currentPath = LocalFiles.Child(dir, name);
        if (!File.Exists(currentPath))
            throw new FileNotFoundException($"未找到 Mod 文件：{name}");

        string targetName;
        if (enabled)
        {
            if (name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
            {
                var same = new FileInfo(currentPath);
                return new InstanceContentItem("mod", same.Name, same.Length, true, false, same.LastWriteTimeUtc);
            }
            if (!name.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("仅支持切换 .jar / .jar.disabled 模组文件。");
            targetName = name[..^".disabled".Length];
        }
        else
        {
            if (name.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase))
            {
                var same = new FileInfo(currentPath);
                return new InstanceContentItem("mod", same.Name, same.Length, false, false, same.LastWriteTimeUtc);
            }
            if (!name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("仅支持切换 .jar / .jar.disabled 模组文件。");
            targetName = name + ".disabled";
        }

        var targetPath = LocalFiles.Child(dir, targetName);
        if (File.Exists(targetPath))
            throw new IOException($"目标文件已存在：{targetName}");

        File.Move(currentPath, targetPath);
        var moved = new FileInfo(targetPath);
        return new InstanceContentItem("mod", moved.Name, moved.Length, enabled, false, moved.LastWriteTimeUtc);
    }

    public static long DeleteContent(EraInstance inst, string kind, string name)
    {
        var (dir, _) = ResolveContentDirectory(inst, kind);
        var target = LocalFiles.Child(dir, name);

        if (File.Exists(target))
        {
            var len = new FileInfo(target).Length;
            File.Delete(target);
            return len;
        }
        if (Directory.Exists(target))
        {
            var len = SafeDirectorySize(target);
            Directory.Delete(target, recursive: true);
            return len;
        }

        throw new FileNotFoundException($"找不到要卸载的项目：{name}");
    }

    private static (string Dir, string Kind) ResolveContentDirectory(EraInstance inst, string kind)
    {
        var normalized = (kind ?? string.Empty).Trim().ToLowerInvariant();
        return normalized switch
        {
            "mod" => (Path.Combine(inst.GameDir, "mods"), "mod"),
            "shader" => (Path.Combine(inst.GameDir, "shaderpacks"), "shader"),
            "resourcepack" => (Path.Combine(inst.GameDir, "resourcepacks"), "resourcepack"),
            "world" => (Path.Combine(inst.GameDir, "saves"), "world"),
            _ => throw new ArgumentException($"不支持的内容分类：{kind}", nameof(kind))
        };
    }

    private string? ResolveManagedRoot(EraInstance inst)
    {
        if (inst.IsExternalManaged) return null;
        var root = LocalFiles.Child(paths.InstancesDir, inst.Id);
        var fullInstances = Path.GetFullPath(paths.InstancesDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullRoot = Path.GetFullPath(root);
        return fullRoot.StartsWith(fullInstances, StringComparison.OrdinalIgnoreCase) ? fullRoot : null;
    }

    internal static long SafeDirectorySize(string dir)
    {
        if (!Directory.Exists(dir) || IsReparsePoint(dir)) return 0;
        long total = 0;
        var stack = new Stack<string>();
        stack.Push(dir);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            try
            {
                foreach (var file in Directory.EnumerateFiles(current))
                {
                    if (IsReparsePoint(file)) continue;
                    try { total += new FileInfo(file).Length; } catch { }
                }
                foreach (var sub in Directory.EnumerateDirectories(current))
                {
                    if (!IsReparsePoint(sub)) stack.Push(sub);
                }
            }
            catch { }
        }
        return total;
    }

    private static IEnumerable<(string FullPath, string RelPath)> CollectSafeFiles(string root, string current)
    {
        if (IsReparsePoint(current)) yield break;
        foreach (var file in Directory.EnumerateFiles(current))
        {
            if (IsReparsePoint(file)) continue;
            if (Path.GetFileName(file).Equals("session.lock", StringComparison.OrdinalIgnoreCase)) continue;
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            yield return (file, rel);
        }
        foreach (var sub in Directory.EnumerateDirectories(current))
        {
            if (IsReparsePoint(sub)) continue;
            foreach (var item in CollectSafeFiles(root, sub))
                yield return item;
        }
    }

    internal static bool IsReparsePoint(string path)
    {
        try { return File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint); }
        catch { return false; }
    }
}

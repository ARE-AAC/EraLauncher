using EraLauncher.Core.Config;
using EraLauncher.Core.Instances;

namespace EraLauncher.Core.Maintenance;

public sealed class StorageMaintenanceService(AppPaths paths)
{
    private string ModelsDir => Path.Combine(paths.DataRoot, "translation-models");
    private string CasObjectsDir => Path.Combine(paths.StoreDir, "objects");

    public StorageOverview Inspect(IReadOnlyList<EraInstance> instances)
    {
        var cacheBytes = InstanceMaintenanceService.SafeDirectorySize(paths.CacheDir);
        var storeBytes = InstanceMaintenanceService.SafeDirectorySize(paths.StoreDir);
        var modelBytes = InstanceMaintenanceService.SafeDirectorySize(ModelsDir);
        var managedCount = instances.Count(i => !i.IsExternalManaged);
        var instancesBytes = InstanceMaintenanceService.SafeDirectorySize(paths.InstancesDir);
        var hasModel = Directory.Exists(ModelsDir) && Directory.EnumerateFiles(ModelsDir, "*", SearchOption.AllDirectories).Any();

        return new StorageOverview(
            cacheBytes,
            storeBytes,
            modelBytes,
            instancesBytes,
            cacheBytes + storeBytes + modelBytes + instancesBytes,
            hasModel,
            managedCount);
    }

    public StorageCleanupResult Cleanup(string target, IReadOnlyList<EraInstance> instances)
    {
        var normalized = (target ?? string.Empty).Trim().ToLowerInvariant();
        return normalized switch
        {
            "cache" => CleanDirectoryContents(paths.CacheDir, "cache"),
            "cas" => CleanDirectoryContents(CasObjectsDir, "cas"),
            "packbackups" => CleanPackBackups(instances),
            "translationmodel" => CleanDirectoryContents(ModelsDir, "translationModel"),
            _ => throw new ArgumentException($"未知的清理目标：{target}", nameof(target))
        };
    }

    private static StorageCleanupResult CleanPackBackups(IReadOnlyList<EraInstance> instances)
    {
        long freed = 0;
        int removed = 0;
        foreach (var inst in instances)
        {
            var packBackups = Path.Combine(inst.GameDir, ".era-pack", "backups");
            var res = CleanDirectoryContents(packBackups, "packBackups");
            freed += res.FreedBytes;
            removed += res.RemovedItems;
        }
        return new StorageCleanupResult("packBackups", freed, removed);
    }

    private static StorageCleanupResult CleanDirectoryContents(string dir, string targetName)
    {
        if (!Directory.Exists(dir) || InstanceMaintenanceService.IsReparsePoint(dir))
            return new StorageCleanupResult(targetName, 0, 0);

        long freed = 0;
        int removed = 0;

        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToList())
        {
            if (InstanceMaintenanceService.IsReparsePoint(file)) continue;
            try
            {
                var len = new FileInfo(file).Length;
                File.Delete(file);
                freed += len;
                removed++;
            }
            catch { }
        }

        foreach (var sub in Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories)
            .OrderByDescending(p => p.Length).ToList())
        {
            if (InstanceMaintenanceService.IsReparsePoint(sub)) continue;
            try
            {
                if (!Directory.EnumerateFileSystemEntries(sub).Any())
                    Directory.Delete(sub, false);
            }
            catch { }
        }

        return new StorageCleanupResult(targetName, freed, removed);
    }
}

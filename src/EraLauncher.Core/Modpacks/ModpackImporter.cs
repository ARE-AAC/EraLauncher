using System.IO.Compression;
using EraLauncher.Core.Config;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;

namespace EraLauncher.Core.Modpacks;

public sealed class ModpackImporter
{
    private readonly AppPaths _paths;
    private readonly CasAssetStore _cas;
    private readonly InstanceManager _instances;
    private readonly HttpClient _http;

    public ModpackImporter(AppPaths paths, CasAssetStore cas, InstanceManager instances, HttpClient http)
    {
        _paths = paths;
        _cas = cas;
        _instances = instances;
        _http = http;
    }

    public async Task<ImportResult> ImportAsync(
        string archiveOrDirPath,
        ImportOptions? options = null,
        IProgress<TransferProgress>? progress = null,
        CancellationToken ct = default)
    {
        options ??= new ImportOptions();
        progress?.Report(new TransferProgress("识别整合包格式", 5));

        var plan = await ModpackFormatSniffer.InspectAsync(archiveOrDirPath, ct);
        if (plan.Format == ModpackFormat.ServerPackUnsupported)
            throw new InvalidOperationException(plan.Warnings.FirstOrDefault() ?? "服务端压缩包无法导入为客户端实例。");
        if (plan.Format == ModpackFormat.Unknown)
            throw new InvalidOperationException(plan.Warnings.FirstOrDefault() ?? "无法识别该整合包格式。");

        // If user selected a local folder directly, adopt it cleanly without duplicating disk space
        if (Directory.Exists(archiveOrDirPath))
        {
            var adopted = await _instances.AdoptExternalDirectoryAsync(archiveOrDirPath, options.CustomInstanceName, ct);
            progress?.Report(new TransferProgress("本地整合包纳管完成", 100));
            return new ImportResult { Instance = adopted, Plan = plan, Warnings = plan.Warnings };
        }

        // Pre-validate all ZIP paths against Zip Slip BEFORE creating any instance files
        using var zip = ZipFile.OpenRead(archiveOrDirPath);
        var overrideRoot = plan.OverridesRootInZip ?? "";
        var toExtract = new List<(ZipArchiveEntry Entry, string RelativeDest)>();

        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            var norm = ModpackFormatSniffer.NormalizeZipPath(entry.FullName);

            string? rel = null;
            if (!string.IsNullOrEmpty(overrideRoot))
            {
                if (norm.StartsWith(overrideRoot, StringComparison.OrdinalIgnoreCase))
                    rel = norm[overrideRoot.Length..];
                else if (plan.Format == ModpackFormat.ModrinthMrpack && norm.StartsWith("client-overrides/", StringComparison.OrdinalIgnoreCase))
                    rel = norm["client-overrides/".Length..];
            }
            else
            {
                if (norm.StartsWith("PCL/", StringComparison.OrdinalIgnoreCase)) continue;
                rel = norm;
            }

            if (string.IsNullOrWhiteSpace(rel)) continue;
            ValidateSafeRelativePath(rel);
            toExtract.Add((entry, rel));
        }

        // Validate remote file paths against Zip Slip too
        foreach (var rf in plan.RemoteFiles)
        {
            if (!string.IsNullOrWhiteSpace(rf.RelativePath))
                ValidateSafeRelativePath(rf.RelativePath);
        }

        var instanceName = string.IsNullOrWhiteSpace(options.CustomInstanceName) ? plan.Name : options.CustomInstanceName.Trim();
        var instance = await _instances.CreateAsync(new CreateInstanceRequest
        {
            Name = instanceName,
            McVersion = plan.McVersion,
            LoaderType = plan.LoaderType,
            LoaderVersion = plan.LoaderVersion,
            MemoryMb = options.OverrideMemoryMb ?? plan.RecommendedMemoryMb,
            JvmArgs = plan.JvmArgs
        }, ct);

        var warnings = new List<string>(plan.Warnings);
        var extractedCount = 0;

        progress?.Report(new TransferProgress("解压整合包覆盖文件", 20, 0, toExtract.Count));
        var baseFull = Path.GetFullPath(instance.GameDir);
        if (!baseFull.EndsWith(Path.DirectorySeparatorChar)) baseFull += Path.DirectorySeparatorChar;

        for (var i = 0; i < toExtract.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (entry, rel) = toExtract[i];
            var destPath = Path.GetFullPath(Path.Combine(instance.GameDir, rel.Replace('/', Path.DirectorySeparatorChar)));
            if (!destPath.StartsWith(baseFull, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"检测到非法压缩包越界路径：{entry.FullName}");

            var parent = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

            await using var src = entry.Open();
            await using var dst = File.Create(destPath);
            await src.CopyToAsync(dst, ct);
            extractedCount++;

            if (i % 20 == 0 || i == toExtract.Count - 1)
            {
                var pct = 20.0 + (toExtract.Count > 0 ? (i + 1) * 40.0 / toExtract.Count : 40.0);
                progress?.Report(new TransferProgress("解压整合包覆盖文件", pct, i + 1, toExtract.Count, rel));
            }
        }

        // Download remote files (Modrinth / direct URLs) via CAS store
        var downloadedCount = 0;
        var downloadable = plan.RemoteFiles.Where(f => f.DownloadUrls.Count > 0).ToList();
        var cfOnlyCount = plan.RemoteFiles.Count(f => f.DownloadUrls.Count == 0 && f.CurseProjectId.HasValue);

        if (downloadable.Count > 0)
        {
            using var sem = new SemaphoreSlim(6);
            var done = 0;
            var tasks = downloadable.Select(async rf =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    var destPath = Path.GetFullPath(Path.Combine(instance.GameDir, rf.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
                    if (!destPath.StartsWith(baseFull, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"检测到非法远程文件路径：{rf.RelativePath}");

                    if (!string.IsNullOrWhiteSpace(rf.Sha1) && File.Exists(_cas.GetObjectPath(rf.Sha1)))
                    {
                        await _cas.MaterializeAsync(rf.Sha1, destPath, ct);
                    }
                    else
                    {
                        byte[]? bytes = null;
                        foreach (var url in rf.DownloadUrls)
                        {
                            try
                            {
                                bytes = await _http.GetByteArrayAsync(url, ct);
                                break;
                            }
                            catch { }
                        }

                        if (bytes is null)
                        {
                            lock (warnings) { warnings.Add($"下载失败：{rf.RelativePath}"); }
                            return;
                        }

                        var sha1 = await _cas.PutBytesAsync(bytes, ct);
                        await _cas.MaterializeAsync(sha1, destPath, ct);
                    }

                    Interlocked.Increment(ref downloadedCount);
                    var now = Interlocked.Increment(ref done);
                    var pct = 60.0 + now * 38.0 / downloadable.Count;
                    progress?.Report(new TransferProgress("下载依赖模组", pct, now, downloadable.Count, Path.GetFileName(rf.RelativePath)));
                }
                finally
                {
                    sem.Release();
                }
            });

            await Task.WhenAll(tasks);
        }

        if (cfOnlyCount > 0)
        {
            warnings.Add($"包含 {cfOnlyCount} 个仅标注 CurseForge ID 的远程模组，需配置 CurseForge API Key 或在资源中心一键补全。");
        }

        var refreshed = await _instances.GetAsync(instance.Id, ct) ?? instance;
        progress?.Report(new TransferProgress("整合包导入完成", 100));

        return new ImportResult
        {
            Instance = refreshed,
            Plan = plan,
            ExtractedFiles = extractedCount,
            DownloadedRemoteFiles = downloadedCount,
            Warnings = warnings
        };
    }

    private static void ValidateSafeRelativePath(string relPath)
    {
        var norm = relPath.Replace('\\', '/');
        if (Path.IsPathRooted(norm) || norm.StartsWith('/') || norm.Contains(':'))
            throw new InvalidDataException($"检测到非法绝对路径：{relPath}");

        var parts = norm.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Any(p => p == ".."))
            throw new InvalidDataException($"检测到 Zip Slip 路径穿越攻击：{relPath}");
    }
}

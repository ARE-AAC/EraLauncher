using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using EraLauncher.Core.Config;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;

namespace EraLauncher.Core.Modpacks;

public sealed class ModpackImporter
{
    private const int MaxEntriesLimit = 50_000;
    private const long MaxTotalUncompressedBytes = 8L * 1024 * 1024 * 1024; // 8 GB zip-bomb guard
    private const long MaxSingleRemoteFileBytes = 512L * 1024 * 1024; // 512 MB per file

    private readonly AppPaths _paths;
    private readonly CasAssetStore _cas;
    private readonly InstanceManager _instances;
    private readonly HttpClient _downloadHttp;

    public ModpackImporter(AppPaths paths, CasAssetStore cas, InstanceManager instances, HttpClient downloadHttp)
    {
        _paths = paths;
        _cas = cas;
        _instances = instances;
        _downloadHttp = downloadHttp;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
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

        if (Directory.Exists(archiveOrDirPath))
        {
            var adopted = await _instances.AdoptExternalDirectoryAsync(archiveOrDirPath, options.CustomInstanceName, ct);
            progress?.Report(new TransferProgress("本地整合包纳管完成", 100));
            return new ImportResult { Instance = adopted, Plan = plan, Warnings = plan.Warnings };
        }

        // Pre-validate all ZIP paths & Zip Bomb limits BEFORE creating any instance
        using var zip = ModpackFormatSniffer.OpenZipSmart(archiveOrDirPath);
        var overrideRoot = plan.OverridesRootInZip ?? "";
        var clientOverrideRoot = plan.ClientOverridesRootInZip ?? "";
        var standardOverrides = new List<(ZipArchiveEntry Entry, string RelativeDest)>();
        var clientOverrides = new List<(ZipArchiveEntry Entry, string RelativeDest)>();
        long declaredTotalBytes = 0;

        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            var norm = ModpackFormatSniffer.NormalizeZipPath(entry.FullName);

            if (!string.IsNullOrEmpty(clientOverrideRoot) && norm.StartsWith(clientOverrideRoot, StringComparison.OrdinalIgnoreCase))
            {
                var rel = norm[clientOverrideRoot.Length..];
                if (!string.IsNullOrWhiteSpace(rel))
                {
                    ValidateSafeRelativePath(rel);
                    clientOverrides.Add((entry, rel));
                    declaredTotalBytes += entry.Length;
                }
                continue;
            }

            string? stdRel = null;
            if (!string.IsNullOrEmpty(overrideRoot))
            {
                if (norm.StartsWith(overrideRoot, StringComparison.OrdinalIgnoreCase))
                    stdRel = norm[overrideRoot.Length..];
            }
            else
            {
                if (norm.StartsWith("PCL/", StringComparison.OrdinalIgnoreCase)) continue;
                stdRel = norm;
            }

            if (string.IsNullOrWhiteSpace(stdRel)) continue;
            ValidateSafeRelativePath(stdRel);
            standardOverrides.Add((entry, stdRel));
            declaredTotalBytes += entry.Length;
        }

        // Apply client-overrides strictly AFTER overrides so client-overrides win on collision
        var toExtract = new List<(ZipArchiveEntry Entry, string RelativeDest)>(standardOverrides.Count + clientOverrides.Count);
        toExtract.AddRange(standardOverrides);
        toExtract.AddRange(clientOverrides);

        if (toExtract.Count > MaxEntriesLimit)
            throw new InvalidDataException($"压缩包文件数量超出安全上限（>{MaxEntriesLimit}）。");
        if (declaredTotalBytes > MaxTotalUncompressedBytes)
            throw new InvalidDataException("压缩包解压体积超出安全上限（>8GB），疑似压缩炸弹已拦截。");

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

        try
        {
            var warnings = new List<string>(plan.Warnings);
            var extractedCount = 0;
            long writtenBytesTotal = 0;

            progress?.Report(new TransferProgress("解压整合包覆盖文件", 20, 0, toExtract.Count));
            var baseFull = Path.GetFullPath(instance.GameDir);
            if (!baseFull.EndsWith(Path.DirectorySeparatorChar)) baseFull += Path.DirectorySeparatorChar;

            var copyBuf = new byte[81920];
            for (var i = 0; i < toExtract.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var (entry, rel) = toExtract[i];
                var destPath = Path.GetFullPath(Path.Combine(instance.GameDir, rel.Replace('/', Path.DirectorySeparatorChar)));
                if (!destPath.StartsWith(baseFull, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"检测到非法压缩包越界路径：{entry.FullName}");

                var parent = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                await using (var src = entry.Open())
                await using (var dst = File.Create(destPath))
                {
                    int read;
                    while ((read = await src.ReadAsync(copyBuf, ct)) > 0)
                    {
                        writtenBytesTotal += read;
                        if (writtenBytesTotal > MaxTotalUncompressedBytes)
                            throw new InvalidDataException("解压实际字节超出安全上限（>8GB），已中止以防压缩炸弹。");
                        await dst.WriteAsync(copyBuf.AsMemory(0, read), ct);
                    }
                }
                extractedCount++;

                if (i % 20 == 0 || i == toExtract.Count - 1)
                {
                    var pct = 20.0 + (toExtract.Count > 0 ? (i + 1) * 40.0 / toExtract.Count : 40.0);
                    progress?.Report(new TransferProgress("解压整合包覆盖文件", pct, i + 1, toExtract.Count, rel));
                }
            }

            // Download remote files (HTTPS-only + streaming + SHA-512/SHA-1 integrity check)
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

                        // Only consult CAS if Sha1 is a strict 40-char hex hash
                        if (IsValidHexHash(rf.Sha1, 40) && File.Exists(_cas.GetObjectPath(rf.Sha1!)))
                        {
                            await _cas.MaterializeAsync(rf.Sha1!, destPath, ct);
                        }
                        else
                        {
                            var tempDl = Path.Combine(_paths.CacheDir, $"dl_{Guid.NewGuid():N}.tmp");
                            var downloaded = false;
                            try
                            {
                                foreach (var url in rf.DownloadUrls)
                                {
                                    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                                        continue;

                                    try
                                    {
                                        using var resp = await _downloadHttp.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
                                        if (!resp.IsSuccessStatusCode) continue;

                                        long fileBytes = 0;
                                        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
                                        await using (var dst = File.Create(tempDl))
                                        {
                                            var buf = new byte[81920];
                                            int r;
                                            while ((r = await src.ReadAsync(buf, ct)) > 0)
                                            {
                                                fileBytes += r;
                                                if (fileBytes > MaxSingleRemoteFileBytes)
                                                    throw new InvalidDataException("单文件超出下载安全上限。");
                                                await dst.WriteAsync(buf.AsMemory(0, r), ct);
                                            }
                                        }

                                        if (!await VerifyFileHashesAsync(tempDl, rf.Sha512, rf.Sha1, ct))
                                        {
                                            File.Delete(tempDl);
                                            continue;
                                        }

                                        downloaded = true;
                                        break;
                                    }
                                    catch
                                    {
                                        if (File.Exists(tempDl)) File.Delete(tempDl);
                                    }
                                }

                                if (!downloaded)
                                {
                                    lock (warnings) { warnings.Add($"下载或哈希校验失败：{rf.RelativePath}"); }
                                    return;
                                }

                                var sha1 = await _cas.PutFileAsync(tempDl, ct);
                                await _cas.MaterializeAsync(sha1, destPath, ct);
                            }
                            finally
                            {
                                if (File.Exists(tempDl))
                                    try { File.Delete(tempDl); } catch { }
                            }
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
        catch
        {
            // Roll back partially created instance so no orphan remains registered
            try { await _instances.DeleteAsync(instance.Id, deleteDiskFiles: true, CancellationToken.None); } catch { }
            throw;
        }
    }

    private static async Task<bool> VerifyFileHashesAsync(string filePath, string? expectedSha512, string? expectedSha1, CancellationToken ct)
    {
        if (IsValidHexHash(expectedSha512, 128))
        {
            await using var s = File.OpenRead(filePath);
            var actual = Convert.ToHexString(await SHA512.HashDataAsync(s, ct));
            if (!actual.Equals(expectedSha512, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        if (IsValidHexHash(expectedSha1, 40))
        {
            await using var s = File.OpenRead(filePath);
#pragma warning disable CA5350 // Existing Mojang/Modrinth checksum or cache identifier; not a trust boundary
            var actual = Convert.ToHexString(await SHA1.HashDataAsync(s, ct));
#pragma warning restore CA5350
            if (!actual.Equals(expectedSha1, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    private static bool IsValidHexHash(string? value, int expectedLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var v = value.Trim();
        return v.Length == expectedLength && v.All(Uri.IsHexDigit);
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

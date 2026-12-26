using System.IO.Compression;
using System.Security.Cryptography;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;

namespace EraLauncher.Core.Discover;

internal sealed class ResourceInstaller(ModrinthSearchClient search)
{
    public async Task<ResourceInstallResult> DownloadResourceToInstanceAsync(
        string projectId,
        string channel,
        EraInstance instance,
        HttpClient downloadHttp,
        IProgress<TransferProgress>? progress = null,
        CancellationToken ct = default)
    {
        var ch = channel.ToLowerInvariant();
        var targetSubDir = ch switch
        {
            "shader" => "shaderpacks",
            "resourcepack" => "resourcepacks",
            "datapack" or "world" => Directory.Exists(Path.Combine(instance.GameDir, "moonlight-global-datapacks"))
                ? "moonlight-global-datapacks"
                : "datapacks",
            _ => "mods"
        };

        var targetDir = Path.Combine(instance.GameDir, targetSubDir);
        Directory.CreateDirectory(targetDir);

        var loaderFilter = ch == "mod" && instance.LoaderType != ModLoaderType.Vanilla
            ? instance.LoaderType.ToString().ToLowerInvariant()
            : null;

        progress?.Report(new TransferProgress("解析兼容版本与前置依赖", 10));
        var primaryDl = await search.ResolveLatestDownloadAsync(projectId, instance.McVersion, loaderFilter, ct)
            ?? await search.ResolveLatestDownloadAsync(projectId, instance.McVersion, null, ct)
            ?? throw new InvalidOperationException($"未找到适配 MC {instance.McVersion} ({instance.LoaderType}) 的兼容版本。");

        // Index existing files in targetDir by SHA-1 and filename so installed dependencies are skipped
        var existingHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var existingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.EnumerateFiles(targetDir))
        {
            existingNames.Add(Path.GetFileName(f));
            try
            {
                await using var fs = File.OpenRead(f);
#pragma warning disable CA5350 // Existing Mojang/Modrinth checksum or cache identifier; not a trust boundary
                var h = Convert.ToHexString(await SHA1.HashDataAsync(fs, ct));
#pragma warning restore CA5350
                existingHashes.Add(h);
            }
            catch { }
        }

        var installedDeps = new List<string>();
        var skippedDeps = new List<string>();

        // BFS recursive resolution for required Mod dependencies
        if (ch == "mod" && primaryDl.RequiredDependencyProjectIds.Count > 0)
        {
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { projectId };
            var queue = new Queue<string>(primaryDl.RequiredDependencyProjectIds);

            while (queue.Count > 0)
            {
                var depPid = queue.Dequeue();
                if (!visited.Add(depPid)) continue;

                var depDl = await search.ResolveLatestDownloadAsync(depPid, instance.McVersion, loaderFilter, ct)
                    ?? await search.ResolveLatestDownloadAsync(depPid, instance.McVersion, null, ct);
                if (depDl is null) continue;

                var depSafeName = Path.GetFileName(depDl.FileName);
                var alreadyInstalled = (!string.IsNullOrWhiteSpace(depDl.Sha1) && existingHashes.Contains(depDl.Sha1))
                    || existingNames.Contains(depSafeName);

                if (alreadyInstalled)
                {
                    skippedDeps.Add(depSafeName);
                }
                else
                {
                    progress?.Report(new TransferProgress("自动补全前置 Mod", 45, Detail: depSafeName));
                    var depDest = LocalFiles.Child(targetDir, depSafeName);
                    await DownloadAndVerifyFileAsync(depDl.DownloadUrl, depDest, depDl.Sha1, downloadHttp, ct);
                    installedDeps.Add(depSafeName);
                    existingNames.Add(depSafeName);
                    if (!string.IsNullOrWhiteSpace(depDl.Sha1)) existingHashes.Add(depDl.Sha1);
                }

                foreach (var nested in depDl.RequiredDependencyProjectIds)
                    if (!visited.Contains(nested)) queue.Enqueue(nested);
            }
        }

        var primarySafeName = Path.GetFileName(primaryDl.FileName);
        var primaryDest = LocalFiles.Child(targetDir, primarySafeName);
        progress?.Report(new TransferProgress("正在下载目标资源", 75, Detail: primarySafeName));
        await DownloadAndVerifyFileAsync(primaryDl.DownloadUrl, primaryDest, primaryDl.Sha1, downloadHttp, ct);

        // Quick inspect whether downloaded Mod/Shader includes Simplified Chinese lang
        var hasChinese = CheckHasSimplifiedChinese(primaryDest, ch);
        progress?.Report(new TransferProgress("下载完成", 100, Detail: primarySafeName));

        var depSummary = installedDeps.Count > 0 || skippedDeps.Count > 0
            ? $"（自动安装 {installedDeps.Count} 个缺失前置，已跳过 {skippedDeps.Count} 个已有前置）"
            : "";

        return new ResourceInstallResult
        {
            IsSuccess = true,
            PrimaryFileName = primarySafeName,
            TargetDirectory = targetDir,
            HasChineseLang = hasChinese,
            InstalledDependencies = installedDeps,
            SkippedExistingDependencies = skippedDeps,
            Message = $"已安装「{primarySafeName}」到 {targetSubDir}/{depSummary}"
        };
    }

    private static Task DownloadAndVerifyFileAsync(string url, string destPath, string? expectedSha1, HttpClient http, CancellationToken ct)
        => new ResilientDownloadClient(http).DownloadAsync([("Modrinth", url)], null, destPath,
            2L << 30, 1, (_, _) => { }, ct, modrinthSha1: expectedSha1 is { Length: 40 } ? expectedSha1 : null);

    internal async Task<string> DownloadPackAsync(string projectId, string? version, string? loader, string cache,
        HttpClient http, IProgress<TransferProgress> progress, CancellationToken ct)
    {
        var file = await search.ResolveLatestDownloadAsync(projectId, version, loader, ct)
            ?? throw new InvalidOperationException("未找到该整合包的兼容下载文件。");
        Directory.CreateDirectory(cache);
        var name = Path.GetFileName(file.FileName);
        if (string.IsNullOrWhiteSpace(name) || name.Contains("..", StringComparison.Ordinal))
            name = "download.mrpack";
        var target = LocalFiles.Child(cache, $"{Guid.NewGuid():N}-{name}");
        progress.Report(new TransferProgress("下载整合包索引", 15, Detail: name));
        await DownloadAndVerifyFileAsync(file.DownloadUrl, target, file.Sha1, http, ct);
        return target;
    }

    private static bool CheckHasSimplifiedChinese(string archivePath, string channel)
    {
        if (channel is not ("mod" or "shader")) return true;
        try
        {
            using var zip = ZipFile.OpenRead(archivePath);
            if (channel == "shader")
            {
                return zip.Entries.Any(e => e.FullName.Replace('\\', '/').EndsWith("shaders/lang/zh_cn.lang", StringComparison.OrdinalIgnoreCase));
            }
            var hasEn = zip.Entries.Any(e => e.FullName.Replace('\\', '/').EndsWith("/lang/en_us.json", StringComparison.OrdinalIgnoreCase));
            if (!hasEn) return true; // Library/API mod with no language strings doesn't need translation
            return zip.Entries.Any(e => e.FullName.Replace('\\', '/').EndsWith("/lang/zh_cn.json", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return true;
        }
    }

}

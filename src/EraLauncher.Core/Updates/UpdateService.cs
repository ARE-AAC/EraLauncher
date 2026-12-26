using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EraLauncher.Core.Config;
using EraLauncher.Core.Launch;

namespace EraLauncher.Core.Updates;

public sealed record UpdateCheckResult
{
    public bool HasUpdate { get; init; }
    public required string CurrentVersion { get; init; }
    public required string LatestVersion { get; init; }
    public required string Repository { get; init; }
    public string PackageKind { get; init; } = "lite"; // lite | portable
    public string? ReleaseNotes { get; init; }
    public string? PublishedAt { get; init; }
    public string? ReleasePageUrl { get; init; }
    public string? DownloadUrl { get; init; }
    public string? ExpectedSha256 { get; init; }
    public long SizeBytes { get; init; }
    public string? SourceUsed { get; init; }
}

public sealed class UpdateService
{
    public const string DefaultRepository = "ARE-AAC/EraLauncher";
    public const string CurrentVersion = "0.5.2";

    private static readonly Regex RepoPattern = new(@"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$", RegexOptions.Compiled);

    private readonly AppPaths _paths;
    private readonly HttpClient _apiHttp;
    private readonly HttpClient _downloadHttp;

    public UpdateService(AppPaths paths, HttpClient apiHttp, HttpClient downloadHttp)
    {
        _paths = paths;
        _apiHttp = apiHttp;
        _downloadHttp = downloadHttp;
    }

    public static string NormalizeRepository(string? raw)
    {
        var trimmed = (raw ?? "").Trim().Trim('/');
        if (trimmed.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed["https://github.com/".Length..].TrimEnd('/');
        if (trimmed.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^4];
        return RepoPattern.IsMatch(trimmed) ? trimmed : DefaultRepository;
    }

    public static IReadOnlyList<string> BuildManifestCandidateUrls(string repository, string mirrorSource)
    {
        var repo = NormalizeRepository(repository);
        var directManifest = $"https://github.com/{repo}/releases/latest/download/latest.json";
        var proxyManifest = $"https://gh-proxy.com/{directManifest}";
        var githubApi = $"https://api.github.com/repos/{repo}/releases/latest";

        var preferOfficial = string.Equals(mirrorSource, "official", StringComparison.OrdinalIgnoreCase);
        return preferOfficial
            ? new[] { directManifest, githubApi, proxyManifest }
            : new[] { proxyManifest, directManifest, githubApi };
    }

    public static IReadOnlyList<string> BuildDownloadCandidateUrls(string directUrl, string mirrorSource)
    {
        var preferOfficial = string.Equals(mirrorSource, "official", StringComparison.OrdinalIgnoreCase);
        var isGithub = directUrl.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase);
        if (!isGithub) return new[] { directUrl };

        var proxied = $"https://gh-proxy.com/{directUrl}";
        return preferOfficial ? new[] { directUrl, proxied } : new[] { proxied, directUrl };
    }

    public static bool IsNewerVersion(string? latestRaw, string? currentRaw)
    {
        var latest = ParseSemVer(latestRaw);
        var current = ParseSemVer(currentRaw);
        return latest > current;
    }

    private static Version ParseSemVer(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new Version(0, 0, 0);
        var cleaned = raw.Trim();
        if (cleaned.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned[1..];
        var dash = cleaned.IndexOf('-');
        if (dash >= 0) cleaned = cleaned[..dash];
        var parts = cleaned.Split('.', StringSplitOptions.RemoveEmptyEntries);
        int major = parts.Length > 0 && int.TryParse(parts[0], out var a) ? a : 0;
        int minor = parts.Length > 1 && int.TryParse(parts[1], out var b) ? b : 0;
        int patch = parts.Length > 2 && int.TryParse(parts[2], out var c) ? c : 0;
        return new Version(major, minor, patch);
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        string currentVersion,
        bool isPortable,
        string mirrorSource,
        string? repository = null,
        CancellationToken ct = default)
    {
        var repo = NormalizeRepository(repository);
        var candidates = BuildManifestCandidateUrls(repo, mirrorSource);
        Exception? lastError = null;

        foreach (var url in candidates)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(10));
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.UserAgent.ParseAdd($"EraLauncher/{CurrentVersion}");
                req.Headers.Accept.ParseAdd("application/json");
                using var resp = await _apiHttp.SendAsync(req, cts.Token);
                if (!resp.IsSuccessStatusCode) continue;

                var body = await resp.Content.ReadAsStringAsync(cts.Token);
                if (url.Contains("api.github.com/repos/", StringComparison.OrdinalIgnoreCase))
                {
                    return ParseGitHubReleaseApi(body, currentVersion, isPortable, repo, url);
                }
                return ParseLatestManifest(body, currentVersion, isPortable, repo, url);
            }
            catch (Exception ex)
            {
                lastError = ex;
            }
        }

        throw new InvalidOperationException($"检查更新失败（仓库 {repo}）：{lastError?.Message ?? "请检查网络连接或稍后重试"}");
    }

    public static UpdateCheckResult ParseLatestManifest(
        string json,
        string currentVersion,
        bool isPortable,
        string repo,
        string sourceUrl)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var latestVer = root.TryGetProperty("version", out var vEl) ? vEl.GetString() ?? currentVersion : currentVersion;
        var notes = root.TryGetProperty("notes", out var nEl) ? nEl.GetString() : null;
        var pub = root.TryGetProperty("publishedAt", out var pEl) ? pEl.GetString() : null;
        var relUrl = root.TryGetProperty("releaseUrl", out var rEl)
            ? rEl.GetString()
            : $"https://github.com/{repo}/releases/latest";

        var kindKey = isPortable ? "portable" : "lite";
        string? dlUrl = null;
        string? sha256 = null;
        long size = 0;

        if (root.TryGetProperty(kindKey, out var pkg) && pkg.ValueKind == JsonValueKind.Object)
        {
            dlUrl = pkg.TryGetProperty("url", out var u) ? u.GetString() : null;
            sha256 = pkg.TryGetProperty("sha256", out var s) ? s.GetString() : null;
            size = pkg.TryGetProperty("sizeBytes", out var sz) && sz.TryGetInt64(out var l) ? l : 0;
        }

        return new UpdateCheckResult
        {
            HasUpdate = IsNewerVersion(latestVer, currentVersion),
            CurrentVersion = currentVersion,
            LatestVersion = latestVer,
            Repository = repo,
            PackageKind = kindKey,
            ReleaseNotes = notes,
            PublishedAt = pub,
            ReleasePageUrl = relUrl,
            DownloadUrl = dlUrl,
            ExpectedSha256 = sha256,
            SizeBytes = size,
            SourceUsed = sourceUrl
        };
    }

    private static UpdateCheckResult ParseGitHubReleaseApi(
        string json,
        string currentVersion,
        bool isPortable,
        string repo,
        string sourceUrl)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var tag = root.TryGetProperty("tag_name", out var tEl) ? tEl.GetString() ?? currentVersion : currentVersion;
        var notes = root.TryGetProperty("body", out var bEl) ? bEl.GetString() : null;
        var pub = root.TryGetProperty("published_at", out var pEl) ? pEl.GetString() : null;
        var htmlUrl = root.TryGetProperty("html_url", out var hEl) ? hEl.GetString() : $"https://github.com/{repo}/releases/latest";

        var kindKey = isPortable ? "portable" : "lite";
        string? dlUrl = null;
        long size = 0;

        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                var matches = isPortable
                    ? name.Contains("Portable", StringComparison.OrdinalIgnoreCase)
                    : name.Contains("Lite", StringComparison.OrdinalIgnoreCase);
                if (!matches) continue;
                dlUrl = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                size = asset.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var l) ? l : 0;
                break;
            }
        }

        return new UpdateCheckResult
        {
            HasUpdate = IsNewerVersion(tag, currentVersion),
            CurrentVersion = currentVersion,
            LatestVersion = tag.TrimStart('v', 'V'),
            Repository = repo,
            PackageKind = kindKey,
            ReleaseNotes = notes,
            PublishedAt = pub,
            ReleasePageUrl = htmlUrl,
            DownloadUrl = dlUrl,
            SizeBytes = size,
            SourceUsed = sourceUrl
        };
    }

    public async Task<string> DownloadAndLaunchUpdaterAsync(
        UpdateCheckResult update,
        string mirrorSource,
        IProgress<TransferProgress>? progress = null,
        Action? requestHostExit = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(update.DownloadUrl) ||
            !Uri.TryCreate(update.DownloadUrl, UriKind.Absolute, out var checkUri) ||
            checkUri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("更新清单缺少有效的 HTTPS 安装包下载地址。");
        }

        _paths.EnsureDirectories();
        var safeVer = string.Concat(update.LatestVersion.Where(c => char.IsLetterOrDigit(c) || c == '.' || c == '-'));
        if (string.IsNullOrWhiteSpace(safeVer)) safeVer = "latest";

        var zipPath = Path.Combine(_paths.CacheDir, $"era-update-{safeVer}.zip");
        var stageDir = Path.Combine(_paths.CacheDir, $"era-update-stage-{safeVer}");
        if (Directory.Exists(stageDir)) Directory.Delete(stageDir, recursive: true);

        var candidates = BuildDownloadCandidateUrls(update.DownloadUrl, mirrorSource);
        var downloaded = false;
        Exception? lastErr = null;

        foreach (var url in candidates)
        {
            try
            {
                progress?.Report(new TransferProgress($"正在下载 v{update.LatestVersion}", 5, Detail: url.Contains("gh-proxy") ? "使用国内加速镜像" : "使用 GitHub 官方节点"));
                using var resp = await _downloadHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!resp.IsSuccessStatusCode) continue;

                var total = resp.Content.Headers.ContentLength ?? Math.Max(1, update.SizeBytes);
                await using (var src = await resp.Content.ReadAsStreamAsync(ct))
                await using (var dst = File.Create(zipPath))
                {
                    var buf = new byte[81920];
                    long done = 0;
                    int read;
                    while ((read = await src.ReadAsync(buf, ct)) > 0)
                    {
                        await dst.WriteAsync(buf.AsMemory(0, read), ct);
                        done += read;
                        var pct = 5.0 + Math.Min(75.0, done * 75.0 / Math.Max(1, total));
                        progress?.Report(new TransferProgress($"正在下载 v{update.LatestVersion}", pct, Detail: $"{done / 1048576.0:F1} / {total / 1048576.0:F1} MB"));
                    }
                }
                downloaded = true;
                break;
            }
            catch (Exception ex)
            {
                lastErr = ex;
            }
        }

        if (!downloaded || !File.Exists(zipPath))
            throw new InvalidOperationException($"下载更新包失败：{lastErr?.Message}");

        // Mandatory SHA-256 verification when provided in latest.json
        if (!string.IsNullOrWhiteSpace(update.ExpectedSha256))
        {
            progress?.Report(new TransferProgress("正在校验更新包 SHA-256", 84));
            await using var fs = File.OpenRead(zipPath);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
            if (!actual.Equals(update.ExpectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(zipPath); } catch { }
                throw new InvalidDataException("更新包 SHA-256 完整性校验未通过，已拦截安装以保障安全。");
            }
        }

        progress?.Report(new TransferProgress("正在解压更新文件", 90));
        Directory.CreateDirectory(stageDir);
        var stageFull = Path.GetFullPath(stageDir);
        if (!stageFull.EndsWith(Path.DirectorySeparatorChar)) stageFull += Path.DirectorySeparatorChar;

        using (var archive = ZipFile.OpenRead(zipPath))
        {
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                var destPath = Path.GetFullPath(Path.Combine(stageFull, entry.FullName));
                if (!destPath.StartsWith(stageFull, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("更新包内包含非法路径，已中止。");
                Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                entry.ExtractToFile(destPath, overwrite: true);
            }
        }

        var installDir = AppContext.BaseDirectory.TrimEnd('\\', '/');
        var exePath = Path.Combine(installDir, "EraLauncher.exe");
        var scriptPath = Path.Combine(Path.GetTempPath(), $"era-update-{Guid.NewGuid():N}.ps1");
        var pid = Environment.ProcessId;

        var script = $$"""
            $ErrorActionPreference = 'SilentlyContinue'
            $targetPid = {{pid}}
            $stageDir = '{{stageDir.Replace("'", "''")}}'
            $installDir = '{{installDir.Replace("'", "''")}}'
            $exePath = '{{exePath.Replace("'", "''")}}'
            for ($i = 0; $i -lt 40; $i++) {
                if (-not (Get-Process -Id $targetPid -ErrorAction SilentlyContinue)) { break }
                Start-Sleep -Milliseconds 350
            }
            Get-ChildItem -Path $stageDir -Force | ForEach-Object {
                if ($_.Name -ieq 'data' -or $_.Name -ieq 'portable.flag') { return }
                $dest = Join-Path $installDir $_.Name
                if ($_.PSIsContainer) {
                    if (Test-Path $dest) { Remove-Item -Recurse -Force $dest }
                    Copy-Item -Recurse -Force $_.FullName $dest
                } else {
                    Copy-Item -Force $_.FullName $dest
                }
            }
            if (Test-Path $exePath) {
                Start-Process -FilePath $exePath -WorkingDirectory $installDir
            }
            Remove-Item -Recurse -Force $stageDir
            Remove-Item -Force $MyInvocation.MyCommand.Path
            """;

        await File.WriteAllTextAsync(scriptPath, script, Encoding.UTF8, ct);
        progress?.Report(new TransferProgress("即将自动重启应用更新", 100));

        Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File \"{scriptPath}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        });

        requestHostExit?.Invoke();
        return scriptPath;
    }
}

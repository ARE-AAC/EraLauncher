using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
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
    public const string CurrentVersion = "0.8.16";

    /// <summary>
    /// Reads the live host executable's assembly version so an updated binary can never misreport an older hardcoded version.
    /// Falls back to <see cref="CurrentVersion"/> in unit tests or headless library hosts.
    /// </summary>
    public static string ResolveRunningVersion()
    {
        var entry = Assembly.GetEntryAssembly();
        if (entry != null && string.Equals(entry.GetName().Name, "EraLauncher", StringComparison.OrdinalIgnoreCase))
        {
            var v = entry.GetName().Version;
            if (v is { Major: >= 0, Minor: >= 0, Build: >= 0 })
                return $"{v.Major}.{v.Minor}.{v.Build}";
        }
        return CurrentVersion;
    }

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
        var urls = MirrorPolicy.Sources(directManifest, mirrorSource, officialFallback: true);
        var githubApi = $"https://api.github.com/repos/{repo}/releases/latest";
        return urls[0] == directManifest ? [urls[0], githubApi, .. urls[1..]] : [.. urls, githubApi];
    }

    public static IReadOnlyList<string> BuildDownloadCandidateUrls(string directUrl, string mirrorSource)
        => MirrorPolicy.Sources(directUrl, mirrorSource, officialFallback: true);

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
        var client = new ResilientDownloadClient(_apiHttp, 10);
        Exception? lastError = null;
        var localRuntime = isPortable ? TryReadLocalDotNetRuntimeVersion(AppContext.BaseDirectory) : null;
        foreach (var url in BuildManifestCandidateUrls(repo, mirrorSource))
        {
            try
            {
                var body = await client.DocumentAsync([url], text => text, ct);
                return url.Contains("api.github.com/repos/", StringComparison.OrdinalIgnoreCase)
                    ? ParseGitHubReleaseApi(body, currentVersion, isPortable, repo, url)
                    : ParseLatestManifest(body, currentVersion, isPortable, repo, url, localRuntime);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) { lastError = ex; }
        }
        throw new InvalidOperationException("检查更新失败：" + lastError?.Message, lastError);
    }

    internal static string? TryReadLocalDotNetRuntimeVersion(string installDir)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(installDir)) return null;
            if (!File.Exists(Path.Combine(installDir, "coreclr.dll"))) return null;
            var depsPath = Path.Combine(installDir, "EraLauncher.deps.json");
            if (!File.Exists(depsPath)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(depsPath));
            if (!doc.RootElement.TryGetProperty("targets", out var targets) || targets.ValueKind != JsonValueKind.Object) return null;
            foreach (var tfm in targets.EnumerateObject())
            {
                if (tfm.Value.ValueKind != JsonValueKind.Object) continue;
                foreach (var pkg in tfm.Value.EnumerateObject())
                {
                    const string prefix = "runtimepack.Microsoft.NETCore.App.Runtime.win-x64/";
                    if (pkg.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        return pkg.Name[prefix.Length..];
                }
            }
        }
        catch { }
        return null;
    }

    public static UpdateCheckResult ParseLatestManifest(
        string json,
        string currentVersion,
        bool isPortable,
        string repo,
        string sourceUrl,
        string? localRuntimeVersion = null)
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

        if (isPortable && !string.IsNullOrWhiteSpace(localRuntimeVersion)
            && root.TryGetProperty("portablePatch", out var patch) && patch.ValueKind == JsonValueKind.Object)
        {
            var patchRuntime = patch.TryGetProperty("runtimeVersion", out var rv) ? rv.GetString() : null;
            var patchUrl = patch.TryGetProperty("url", out var pu) ? pu.GetString() : null;
            var patchSha = patch.TryGetProperty("sha256", out var ps) ? ps.GetString() : null;
            var patchSize = patch.TryGetProperty("sizeBytes", out var psz) && psz.TryGetInt64(out var pl) ? pl : 0;
            if (string.Equals(patchRuntime, localRuntimeVersion, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(patchUrl) && !string.IsNullOrWhiteSpace(patchSha))
            {
                kindKey = "portable-patch";
                dlUrl = patchUrl;
                sha256 = patchSha;
                size = patchSize;
            }
        }

        if (dlUrl is null && root.TryGetProperty(kindKey, out var pkg) && pkg.ValueKind == JsonValueKind.Object)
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
        var sources = candidates.Select(url => (MirrorPolicy.NodeLabel(url, update.DownloadUrl), url)).ToArray();
        await new ResilientDownloadClient(_downloadHttp, 60).DownloadAsync(sources,
            string.IsNullOrWhiteSpace(update.ExpectedSha256) ? null : update.ExpectedSha256.Trim(), zipPath,
            1L << 30, 6, (pct, detail) => progress?.Report(new TransferProgress(
                $"正在下载 v{update.LatestVersion}", 5 + pct * .8, Detail: detail)), ct,
            update.SizeBytes > 0 ? update.SizeBytes : null);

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
            $zipPath = '{{zipPath.Replace("'", "''")}}'
            $installDir = '{{installDir.Replace("'", "''")}}'
            $exePath = '{{exePath.Replace("'", "''")}}'
            for ($i = 0; $i -lt 40; $i++) {
                if (-not (Get-Process -Id $targetPid -ErrorAction SilentlyContinue)) { break }
                Start-Sleep -Milliseconds 350
            }
            if (Get-Process -Id $targetPid -ErrorAction SilentlyContinue) { exit 1 }
            Get-ChildItem -Path $stageDir -Force | ForEach-Object {
                if ($_.Name -ieq 'data' -or $_.Name -ieq 'runtime' -or $_.Name -ieq 'portable.flag') { return }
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
            Remove-Item -Force $zipPath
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

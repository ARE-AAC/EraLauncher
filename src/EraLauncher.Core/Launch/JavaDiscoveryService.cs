using System.Diagnostics;
using System.IO.Compression;
using System.Text.RegularExpressions;
using EraLauncher.Core.Config;

namespace EraLauncher.Core.Launch;

public sealed record JavaRuntimeInfo(string ExecutablePath, int MajorVersion, string RawVersion, string Architecture);

public sealed record TransferProgress(string Stage, double Percent, long BytesDone = 0, long BytesTotal = 0, string? Detail = null);

public sealed class JavaDiscoveryService
{
    private readonly AppPaths _paths;
    private readonly HttpClient _http;

    public JavaDiscoveryService(AppPaths paths, HttpClient? http = null)
    {
        _paths = paths;
        _http = http ?? new HttpClient();
    }

    public async Task<IReadOnlyList<JavaRuntimeInfo>> ScanLocalJavasAsync(CancellationToken ct = default)
    {
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAddBin(string? javaExe)
        {
            if (!string.IsNullOrWhiteSpace(javaExe) && File.Exists(javaExe))
                candidates.Add(Path.GetFullPath(javaExe));
        }

        // 1. EraLauncher managed data/java
        if (Directory.Exists(_paths.JavaDir))
        {
            foreach (var exe in Directory.EnumerateFiles(_paths.JavaDir, "javaw.exe", SearchOption.AllDirectories))
                TryAddBin(exe);
            foreach (var exe in Directory.EnumerateFiles(_paths.JavaDir, "java.exe", SearchOption.AllDirectories))
                TryAddBin(exe);
        }

        // 2. JAVA_HOME & PATH
        var javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrWhiteSpace(javaHome))
            TryAddBin(Path.Combine(javaHome, "bin", "javaw.exe"));

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            TryAddBin(Path.Combine(dir.Trim(), "javaw.exe"));
            TryAddBin(Path.Combine(dir.Trim(), "java.exe"));
        }

        // 3. Common Windows JDK locations
        var commonRoots = new[]
        {
            @"C:\Program Files\Java",
            @"C:\Program Files\Eclipse Adoptium",
            @"C:\Program Files\Microsoft",
            @"C:\Program Files\Zulu",
            @"C:\Program Files\BellSoft",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft", "runtime")
        };

        foreach (var root in commonRoots)
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(root))
                {
                    TryAddBin(Path.Combine(sub, "bin", "javaw.exe"));
                }
            }
            catch { }
        }

        var results = new List<JavaRuntimeInfo>();
        foreach (var exe in candidates)
        {
            ct.ThrowIfCancellationRequested();
            var info = await ProbeJavaAsync(exe, ct);
            if (info is not null)
                results.Add(info);
        }

        return results
            .GroupBy(j => j.ExecutablePath, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderByDescending(j => j.MajorVersion)
            .ThenByDescending(j => j.Architecture.Contains("64"))
            .ToList();
    }

    public static JavaRuntimeInfo? SelectBestJavaForMc(string mcVersion, IReadOnlyList<JavaRuntimeInfo> runtimes)
    {
        if (runtimes.Count == 0) return null;

        var requiredMajor = GetRequiredJavaMajor(mcVersion);
        var arch64 = runtimes.Where(r => r.Architecture.Contains("64", StringComparison.OrdinalIgnoreCase)).ToList();
        var pool = arch64.Count > 0 ? arch64 : runtimes.ToList();

        var exact = pool.FirstOrDefault(r => r.MajorVersion == requiredMajor);
        if (exact is not null) return exact;

        if (requiredMajor >= 17)
            return pool.Where(r => r.MajorVersion >= requiredMajor).OrderBy(r => r.MajorVersion).FirstOrDefault()
                ?? pool.OrderByDescending(r => r.MajorVersion).FirstOrDefault();

        return pool.OrderBy(r => Math.Abs(r.MajorVersion - requiredMajor)).FirstOrDefault();
    }

    public static int GetRequiredJavaMajor(string mcVersion)
    {
        var m = Regex.Match(mcVersion ?? "", @"1\.(\d+)(?:\.(\d+))?");
        if (!m.Success) return 21;
        var minor = int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        var patch = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;

        if (minor >= 21 || (minor == 20 && patch >= 5)) return 21;
        if (minor >= 17) return 17;
        return 8;
    }

    public async Task<JavaRuntimeInfo> DownloadTemurinAsync(
        int majorVersion,
        IProgress<TransferProgress>? progress = null,
        CancellationToken ct = default)
    {
        _paths.EnsureDirectories();
        var url = $"https://api.adoptium.net/v3/binary/latest/{majorVersion}/ga/windows/x64/jre/hotspot/normal/eclipse";
        var zipPath = Path.Combine(_paths.CacheDir, $"temurin-jre-{majorVersion}.zip");

        progress?.Report(new TransferProgress("下载 Java 运行时", 5, Detail: $"正在获取 Temurin JRE {majorVersion}..."));

        using (var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? 0;
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = File.Create(zipPath);
            var buf = new byte[81920];
            long done = 0;
            int read;
            while ((read = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, read), ct);
                done += read;
                var pct = total > 0 ? Math.Min(85.0, done * 85.0 / total) : 40.0;
                progress?.Report(new TransferProgress("下载 Java 运行时", pct, done, total));
            }
        }

        progress?.Report(new TransferProgress("解压 Java 运行时", 90));
        var targetDir = Path.Combine(_paths.JavaDir, $"temurin-{majorVersion}");
        if (Directory.Exists(targetDir)) Directory.Delete(targetDir, true);
        ZipFile.ExtractToDirectory(zipPath, targetDir);
        File.Delete(zipPath);

        var javaw = Directory.EnumerateFiles(targetDir, "javaw.exe", SearchOption.AllDirectories).FirstOrDefault()
            ?? throw new FileNotFoundException("解压后的 JRE 中未找到 javaw.exe");

        progress?.Report(new TransferProgress("Java 准备就绪", 100));
        return await ProbeJavaAsync(javaw, ct) ?? new JavaRuntimeInfo(javaw, majorVersion, majorVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), "64-bit");
    }

    private static async Task<JavaRuntimeInfo?> ProbeJavaAsync(string exePath, CancellationToken ct)
    {
        try
        {
            var probeExe = exePath.EndsWith("javaw.exe", StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(Path.GetDirectoryName(exePath)!, "java.exe")
                : exePath;
            if (!File.Exists(probeExe)) probeExe = exePath;

            var psi = new ProcessStartInfo
            {
                FileName = probeExe,
                Arguments = "-version",
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc is null) return null;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(3));
            var stderr = await proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            var stdout = await proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token);

            var combined = stderr + "\n" + stdout;
            var vm = Regex.Match(combined, @"version\s+""([^""]+)""");
            if (!vm.Success) return null;

            var rawVer = vm.Groups[1].Value;
            var major = ParseMajorVersion(rawVer);
            var arch = combined.Contains("64-Bit", StringComparison.OrdinalIgnoreCase) ? "64-bit" : "32-bit";
            return new JavaRuntimeInfo(exePath, major, rawVer, arch);
        }
        catch
        {
            return null;
        }
    }

    private static int ParseMajorVersion(string raw)
    {
        if (raw.StartsWith("1.", StringComparison.Ordinal))
        {
            var parts = raw.Split('.');
            if (parts.Length > 1 && int.TryParse(parts[1], out var legacy)) return legacy;
        }
        var m = Regex.Match(raw, @"^(\d+)");
        return m.Success ? int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
    }
}

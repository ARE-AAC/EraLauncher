using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text.Json;
using EraLauncher.Core.Config;
using EraLauncher.Core.Launch;

namespace EraLauncher.Core.Multiplayer;

public sealed record TerracottaProfile(string MachineId, string Name, string Vendor, string Kind);

public sealed record TerracottaStatus
{
    public bool BinaryInstalled { get; init; }
    public bool DaemonRunning { get; init; }
    public string? Version { get; init; }
    public string? EasytierVersion { get; init; }
    public int Port { get; init; }
    public string State { get; init; } = "stopped"; // stopped | waiting | host-scanning | host-starting | host-ok | guest-connecting | guest-starting | guest-ok | exception
    public long Index { get; init; }
    public string? RoomCode { get; init; }
    public string? GuestJoinUrl { get; init; }
    public string? Difficulty { get; init; }
    public int? ExceptionType { get; init; }
    public string? ExceptionMessage { get; init; }
    public List<TerracottaProfile> Profiles { get; init; } = new();
}

public sealed class TerracottaService : IDisposable
{
    private const string ReleaseVersion = "v0.4.2";
    private const string AssetFileName = "terracotta-0.4.2-windows-x86_64-pkg.tar.gz";

    private const string DownloadUrl = $"https://github.com/burningtnt/Terracotta/releases/download/{ReleaseVersion}/{AssetFileName}";

    private readonly AppPaths _paths;
    private readonly HttpClient _localHttp;
    private readonly HttpClient _downloadHttp;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);

    private int _port;
    private string? _version;
    private string? _easytierVersion;
    private long _lastIndex = -1;
    private TerracottaStatus? _lastValidStatus;

    public string TerracottaDir => Path.Combine(_paths.DataRoot, "runtime", "terracotta");
    private string LegacyTerracottaDir => Path.Combine(_paths.RuntimeDir, "terracotta");

    public TerracottaService(AppPaths paths, HttpClient downloadHttp)
    {
        _paths = paths;
        _downloadHttp = downloadHttp;
        _localHttp = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(4) };
    }

    private static string? FindExeIn(string dir)
    {
        if (!Directory.Exists(dir)) return null;
        return Directory.EnumerateFiles(dir, "terracotta*.exe", SearchOption.AllDirectories)
            .OrderBy(p => p.Length)
            .FirstOrDefault();
    }

    public string? FindExecutablePath()
    {
        var current = FindExeIn(TerracottaDir);
        if (current is not null) return current;

        var legacy = FindExeIn(LegacyTerracottaDir);
        if (legacy is null) return null;

        try
        {
            Directory.CreateDirectory(TerracottaDir);
            var target = Path.Combine(TerracottaDir, Path.GetFileName(legacy));
            File.Copy(legacy, target, overwrite: true);
            return File.Exists(target) ? target : legacy;
        }
        catch
        {
            return legacy;
        }
    }

    public async Task<TerracottaStatus> EnsureInstalledAsync(
        IProgress<TransferProgress>? progress = null,
        bool preferOfficial = false,
        CancellationToken ct = default)
    {
        var existing = FindExecutablePath();
        if (existing is not null)
            return await GetStatusAsync(ct);

        Directory.CreateDirectory(TerracottaDir);
        var tarGzPath = Path.Combine(_paths.CacheDir, AssetFileName);
        _paths.EnsureDirectories();

        Exception? lastErr = null;
        var downloaded = false;
        var mirrors = MirrorPolicy.Sources(DownloadUrl, preferOfficial ? "official" : "balanced", officialFallback: true);

        foreach (var url in mirrors)
        {
            try
            {
                progress?.Report(new TransferProgress("下载陶瓦联机核心 (v0.4.2)", 10, Detail: "约 7.8 MB，来自官方未修改发行包"));
                using var resp = await _downloadHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                if (!resp.IsSuccessStatusCode) continue;

                var total = resp.Content.Headers.ContentLength ?? 8_100_000;
                await using (var src = await resp.Content.ReadAsStreamAsync(ct))
                await using (var dst = File.Create(tarGzPath))
                {
                    var buf = new byte[81920];
                    long done = 0;
                    int read;
                    while ((read = await src.ReadAsync(buf, ct)) > 0)
                    {
                        await dst.WriteAsync(buf.AsMemory(0, read), ct);
                        done += read;
                        var pct = Math.Min(80.0, 10.0 + done * 70.0 / Math.Max(1, total));
                        progress?.Report(new TransferProgress("下载陶瓦联机核心 (v0.4.2)", pct, done, total));
                    }
                }
                downloaded = true;
                break;
            }
            catch (Exception ex)
            {
                lastErr = ex;
                if (File.Exists(tarGzPath)) try { File.Delete(tarGzPath); } catch { }
            }
        }

        if (!downloaded)
            throw new InvalidOperationException($"下载 Terracotta 失败：{lastErr?.Message}");

        progress?.Report(new TransferProgress("解压陶瓦联机核心", 88));
        await ExtractTarGzSafelyAsync(tarGzPath, TerracottaDir, ct);
        try { File.Delete(tarGzPath); } catch { }

        if (FindExecutablePath() is null)
            throw new FileNotFoundException("解压后的归档中未找到 terracotta 可执行文件。");

        progress?.Report(new TransferProgress("陶瓦联机核心准备就绪", 100));
        return await GetStatusAsync(ct);
    }

    public async Task<TerracottaStatus> EnsureDaemonRunningAsync(CancellationToken ct = default)
    {
        await _lifecycleLock.WaitAsync(ct);
        try
        {
            if (_port > 0 && await ProbeMetaAsync(_port, ct))
                return await PollStateInternalAsync(ct);

            var exe = FindExecutablePath();
            if (exe is null)
                throw new InvalidOperationException("尚未安装陶瓦联机核心，请先点击「一键下载陶瓦核心」。");

            var portFile = Path.Combine(_paths.CacheDir, $"terracotta_port_{Guid.NewGuid():N}.json");
            _paths.EnsureDirectories();
            if (File.Exists(portFile)) File.Delete(portFile);

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = Path.GetDirectoryName(exe)!,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("--hmcl");
            psi.ArgumentList.Add(portFile);

            using var bootstrap = Process.Start(psi)
                ?? throw new InvalidOperationException("无法启动 terracotta 进程。");

            var deadline = DateTimeOffset.UtcNow.AddSeconds(12);
            int discoveredPort = 0;
            while (DateTimeOffset.UtcNow < deadline)
            {
                ct.ThrowIfCancellationRequested();
                if (File.Exists(portFile))
                {
                    try
                    {
                        var text = await File.ReadAllTextAsync(portFile, ct);
                        using var doc = JsonDocument.Parse(text);
                        if (doc.RootElement.TryGetProperty("port", out var pEl) && pEl.TryGetInt32(out var p) && p > 0)
                        {
                            discoveredPort = p;
                            break;
                        }
                    }
                    catch { }
                }
                await Task.Delay(150, ct);
            }

            try { if (File.Exists(portFile)) File.Delete(portFile); } catch { }

            // Fallback: check %TEMP%\terracotta\terracotta.lock (2-byte big-endian port)
            if (discoveredPort == 0)
            {
                discoveredPort = TryReadLockFilePort();
            }

            if (discoveredPort == 0 || !await ProbeMetaAsync(discoveredPort, ct))
                throw new TimeoutException("等待陶瓦联机本地服务就绪超时，请检查杀毒软件是否拦截了 terracotta.exe。");

            _port = discoveredPort;
            _lastIndex = -1;
            return await PollStateInternalAsync(ct);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task<TerracottaStatus> GetStatusAsync(CancellationToken ct = default)
    {
        var installed = FindExecutablePath() is not null;
        if (!installed)
            return new TerracottaStatus { BinaryInstalled = false, DaemonRunning = false, State = "stopped" };

        if (_port <= 0)
        {
            var lockPort = TryReadLockFilePort();
            if (lockPort > 0 && await ProbeMetaAsync(lockPort, ct))
                _port = lockPort;
        }

        if (_port <= 0)
            return new TerracottaStatus { BinaryInstalled = true, DaemonRunning = false, State = "stopped" };

        try
        {
            return await PollStateInternalAsync(ct);
        }
        catch
        {
            _port = 0;
            _lastIndex = -1;
            return new TerracottaStatus { BinaryInstalled = true, DaemonRunning = false, State = "stopped" };
        }
    }

    public async Task<TerracottaStatus> StartHostAsync(string? playerName, string? reuseRoomCode = null, CancellationToken ct = default)
    {
        await EnsureDaemonRunningAsync(ct);
        // Reset first if stuck in exception or previous state
        await _localHttp.GetAsync($"http://127.0.0.1:{_port}/state/ide", ct);

        var qs = new List<string>();
        if (!string.IsNullOrWhiteSpace(playerName))
            qs.Add("player=" + Uri.EscapeDataString(playerName.Trim()));
        if (!string.IsNullOrWhiteSpace(reuseRoomCode))
            qs.Add("room=" + Uri.EscapeDataString(reuseRoomCode.Trim()));

        var url = $"http://127.0.0.1:{_port}/state/scanning" + (qs.Count > 0 ? "?" + string.Join("&", qs) : "");
        await _localHttp.GetAsync(url, ct);
        return await PollStateInternalAsync(ct);
    }

    public async Task<TerracottaStatus> JoinRoomAsync(string roomCode, string? playerName, CancellationToken ct = default)
    {
        var cleanCode = (roomCode ?? "").Trim();
        if (string.IsNullOrWhiteSpace(cleanCode))
            throw new ArgumentException("请输入好友分享的陶瓦房间邀请码。");

        await EnsureDaemonRunningAsync(ct);
        await _localHttp.GetAsync($"http://127.0.0.1:{_port}/state/ide", ct);

        var url = $"http://127.0.0.1:{_port}/state/guesting?room={Uri.EscapeDataString(cleanCode)}";
        if (!string.IsNullOrWhiteSpace(playerName))
            url += "&player=" + Uri.EscapeDataString(playerName.Trim());

        using var resp = await _localHttp.GetAsync(url, ct);
        if ((int)resp.StatusCode == 400)
            throw new ArgumentException("房间邀请码格式不正确（标准格式如 U/XXXX-XXXX-XXXX-XXXX）。");

        return await PollStateInternalAsync(ct);
    }

    public async Task<TerracottaStatus> ResetToIdleAsync(CancellationToken ct = default)
    {
        if (_port <= 0) return await GetStatusAsync(ct);
        await _localHttp.GetAsync($"http://127.0.0.1:{_port}/state/ide", ct);
        return await PollStateInternalAsync(ct);
    }

    public async Task ShutdownAsync(CancellationToken ct = default)
    {
        if (_port <= 0) return;
        try
        {
            using var response = await _localHttp.GetAsync(
                $"http://127.0.0.1:{_port}/panic?peaceful=true", ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            System.Diagnostics.Debug.WriteLine(ex.Message);
        }
        _port = 0;
        _lastIndex = -1;
        _lastValidStatus = null;
    }

    private async Task<bool> ProbeMetaAsync(int port, CancellationToken ct)
    {
        try
        {
            using var resp = await _localHttp.GetAsync($"http://127.0.0.1:{port}/meta", ct);
            if (!resp.IsSuccessStatusCode) return false;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            _version = doc.RootElement.TryGetProperty("version", out var v) ? v.GetString() : ReleaseVersion;
            _easytierVersion = doc.RootElement.TryGetProperty("easytier_version", out var ev) ? ev.GetString() : null;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task<TerracottaStatus> PollStateInternalAsync(CancellationToken ct)
    {
        var json = await _localHttp.GetStringAsync($"http://127.0.0.1:{_port}/state", ct);
        var parsed = ParseStateJson(json, _port, _version, _easytierVersion);
        if (parsed.Index >= _lastIndex || _lastValidStatus is null)
        {
            _lastIndex = parsed.Index;
            _lastValidStatus = parsed;
        }
        return _lastValidStatus;
    }

    public static TerracottaStatus ParseStateJson(string json, int port, string? version, string? easytierVersion)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        var state = r.TryGetProperty("state", out var st) ? st.GetString() ?? "waiting" : "waiting";
        var idx = r.TryGetProperty("index", out var ix) && ix.TryGetInt64(out var iVal) ? iVal : 0;
        var room = r.TryGetProperty("room", out var rm) ? rm.GetString() : null;
        var url = r.TryGetProperty("url", out var u) ? u.GetString() : null;
        var diff = r.TryGetProperty("difficulty", out var df) ? df.GetString() : null;
        int? excType = r.TryGetProperty("type", out var tp) && tp.TryGetInt32(out var tv) ? tv : null;

        var profiles = new List<TerracottaProfile>();
        if (r.TryGetProperty("profiles", out var profs) && profs.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in profs.EnumerateArray())
            {
                profiles.Add(new TerracottaProfile(
                    p.TryGetProperty("machine_id", out var mid) ? mid.GetString() ?? "" : "",
                    p.TryGetProperty("name", out var nm) ? nm.GetString() ?? "玩家" : "玩家",
                    p.TryGetProperty("vendor", out var vd) ? vd.GetString() ?? "" : "",
                    p.TryGetProperty("kind", out var kd) ? kd.GetString() ?? "GUEST" : "GUEST"
                ));
            }
        }

        return new TerracottaStatus
        {
            BinaryInstalled = true,
            DaemonRunning = true,
            Version = version,
            EasytierVersion = easytierVersion,
            Port = port,
            State = state,
            Index = idx,
            RoomCode = room,
            GuestJoinUrl = url,
            Difficulty = diff,
            ExceptionType = excType,
            ExceptionMessage = excType.HasValue ? DescribeExceptionType(excType.Value) : null,
            Profiles = profiles
        };
    }

    public static string DescribeExceptionType(int type) => type switch
    {
        0 => "无法连接到房主：房间可能已关闭，或双方网络 NAT 较严格，建议重试。",
        1 => "与房主的 P2P 网络连接已断开。",
        2 => "加入方 EasyTier 组网进程异常退出，请重新加入房间。",
        3 => "房主端 EasyTier 组网进程异常退出，请重新创建房间。",
        4 => "房主端本地 Minecraft 局域网世界已关闭或失联，房间自动解散。",
        5 => "陶瓦脚手架协议异常，建议更新陶瓦核心或重试。",
        _ => $"陶瓦联机出现异常（错误码 {type}）。"
    };

    private static int TryReadLockFilePort()
    {
        try
        {
            var lockPath = Path.Combine(Path.GetTempPath(), "terracotta", "terracotta.lock");
            if (!File.Exists(lockPath)) return 0;
            var bytes = File.ReadAllBytes(lockPath);
            if (bytes.Length >= 2)
                return (bytes[0] << 8) | bytes[1];
        }
        catch { }
        return 0;
    }

    private static async Task ExtractTarGzSafelyAsync(string tarGzPath, string destDir, CancellationToken ct)
    {
        var destFull = Path.GetFullPath(destDir);
        if (!destFull.EndsWith(Path.DirectorySeparatorChar)) destFull += Path.DirectorySeparatorChar;

        await using var fs = File.OpenRead(tarGzPath);
        await using var gz = new GZipStream(fs, CompressionMode.Decompress);
        await using var reader = new TarReader(gz);
        while (await reader.GetNextEntryAsync(copyData: false, ct) is { } entry)
        {
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                continue;
            var cleanRel = entry.Name.Replace('\\', '/').TrimStart('/');
            if (cleanRel.Split('/').Any(seg => seg == ".."))
                throw new InvalidDataException($"检测到非法 tar 路径：{entry.Name}");

            var target = Path.GetFullPath(Path.Combine(destFull, cleanRel));
            if (!target.StartsWith(destFull, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"检测到非法 tar 越界路径：{entry.Name}");

            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            await entry.ExtractToFileAsync(target, overwrite: true, ct);
        }
    }

    public void Dispose()
    {
        _localHttp.Dispose();
        _lifecycleLock.Dispose();
    }
}

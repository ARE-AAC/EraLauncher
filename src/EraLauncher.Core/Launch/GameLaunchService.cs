using System.Diagnostics;
using System.Text;
using CmlLib.Core;
using CmlLib.Core.Auth;
using CmlLib.Core.ProcessBuilder;
using EraLauncher.Core.Auth;
using EraLauncher.Core.Config;
using EraLauncher.Core.Instances;

namespace EraLauncher.Core.Launch;

public sealed class GameLaunchService
{
    private readonly AppPaths _paths;
    private readonly JavaDiscoveryService _javaService;
    private readonly ConfigStore? _configStore;
    private readonly HttpClient _downloadHttp;
    private readonly Dictionary<string, Process> _runningProcesses = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _procLock = new();

    public GameLaunchService(
        AppPaths paths,
        JavaDiscoveryService javaService,
        ConfigStore? configStore = null,
        HttpClient? downloadHttp = null)
    {
        _paths = paths;
        _javaService = javaService;
        _configStore = configStore;
        _downloadHttp = downloadHttp ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
    }

    public Task<string> InstallLoaderIfNeededAsync(
        EraInstance instance,
        IProgress<LaunchProgress>? progress = null,
        CancellationToken ct = default)
        => LoaderInstallation.InstallAsync(_downloadHttp, instance, progress, ct);

    // A deployment owns the same ID and canonical directory as LaunchAsync, never the lock during IO.
    internal IDisposable ReserveInstall(EraInstance instance)
    {
        var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(instance.GameDir));
        lock (_procLock)
        {
            if (_starting.Contains(instance.Id) || _runningProcesses.ContainsKey(instance.Id) || !_occupied.Add(directory))
                throw new InvalidOperationException("实例正在运行、启动或写入，请稍后重试。");
            _starting.Add(instance.Id);
        }
        return new Reservation(() =>
        {
            lock (_procLock)
            {
                _starting.Remove(instance.Id);
                _occupied.Remove(directory);
            }
        });
    }

    private sealed class Reservation(Action release) : IDisposable
    {
        private Action? _release = release;
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }

    internal void WhileStopped(Action write)
    {
        lock (_procLock)
        {
            if (_starting.Count > 0 || _runningProcesses.Values.Any(p => !p.HasExited))
                throw new InvalidOperationException("游戏正在运行，请先退出游戏再修改光影。");
            write();
        }
    }

    public bool IsRunning(string instanceId)
    {
        lock (_procLock) return _starting.Contains(instanceId) || _runningProcesses.TryGetValue(instanceId, out var p) && !p.HasExited;
    }

    public async Task<LaunchedGameHandle> LaunchAsync(
        EraInstance instance,
        AccountRecord account,
        LaunchOptions? options = null,
        IProgress<LaunchProgress>? progress = null,
        Action<string>? onLogLine = null,
        Action<int>? onExited = null,
        CancellationToken ct = default)
    {
        var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(instance.GameDir));
        lock (_procLock)
        {
            if (_starting.Contains(instance.Id) || _runningProcesses.ContainsKey(instance.Id) || !_occupied.Add(directory))
                throw new InvalidOperationException($"实例「{instance.Name}」或其游戏目录正在启动或运行中。");
            _starting.Add(instance.Id);
        }
        try
        {
            return await LaunchReservedAsync(instance, account, options, progress, onLogLine, onExited, directory, ct);
        }
        finally
        {
            lock (_procLock)
            {
                _starting.Remove(instance.Id);
                if (!_runningProcesses.ContainsKey(instance.Id)) _occupied.Remove(directory);
            }
        }
    }

    private readonly HashSet<string> _occupied = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _starting = new(StringComparer.OrdinalIgnoreCase);

    private async Task<LaunchedGameHandle> LaunchReservedAsync(EraInstance instance, AccountRecord account,
        LaunchOptions? options, IProgress<LaunchProgress>? progress, Action<string>? onLogLine, Action<int>? onExited,
        string directory, CancellationToken ct)
    {
        options ??= new LaunchOptions();
        progress?.Report(new LaunchProgress("检查 Java 环境", 5));

        var cfg = _configStore is not null ? await _configStore.LoadAsync(ct) : new LauncherConfig();
        var javaPath = options.OverrideJavaPath
            ?? instance.JavaPath
            ?? (cfg.AutoSelectJava ? null : cfg.DefaultJavaPath);

        if (string.IsNullOrWhiteSpace(javaPath) || !File.Exists(javaPath))
        {
            var localJavas = await _javaService.ScanLocalJavasAsync(ct);
            var best = JavaDiscoveryService.SelectBestJavaForMc(instance.McVersion, localJavas);
            if (best is null)
            {
                var needed = JavaDiscoveryService.GetRequiredJavaMajor(instance.McVersion);
                var dlProgress = new Progress<TransferProgress>(tp =>
                    progress?.Report(new LaunchProgress(tp.Stage, Math.Min(25, tp.Percent * 0.25), tp.Detail)));
                best = await _javaService.DownloadTemurinAsync(needed, dlProgress, ct);
            }
            javaPath = best.ExecutablePath;
        }

        var versionId = await InstallLoaderIfNeededAsync(instance, progress, ct);
        progress?.Report(new LaunchProgress("构建启动参数", 80, versionId));

        var mcPath = new MinecraftPath(instance.MinecraftRootDir);
        var launcher = new MinecraftLauncher(mcPath);

        var session = new MSession(
            account.Username,
            string.IsNullOrWhiteSpace(account.AccessToken) ? "0" : account.AccessToken,
            account.Uuid.Replace("-", ""));

        var extraJvm = new List<MArgument>();

        // When the companion peer skin sync mod is installed and the offline skin fits sync bounds,
        // pass per-player JVM properties and remove the legacy default-skin pack to avoid cloning teammates.
        // If an offline skin exceeds peer sync bounds (e.g. 512x512 HD), preserve the local fallback pack.
        var hasPeerSkinSync = PeerSkinSyncSupport.IsInstalled(instance);
        try
        {
            string? skipReason = null;
            if (hasPeerSkinSync && PeerSkinSyncSupport.TryBuildJvmArguments(account, out var syncArgs, out skipReason))
            {
                OfflineSkinPackWriter.RemoveIfGenerated(instance);
                foreach (var arg in syncArgs)
                    extraJvm.Add(new MArgument(arg));
                onLogLine?.Invoke("[EraLauncher] 已启用联机皮肤互通参数（EraSkinSync）");
            }
            else if (hasPeerSkinSync && skipReason is null)
            {
                OfflineSkinPackWriter.RemoveIfGenerated(instance);
            }
            else
            {
                if (hasPeerSkinSync && skipReason is not null)
                    onLogLine?.Invoke($"[EraLauncher] 联机皮肤互通跳过（{skipReason}），已回退仅本机离线皮肤包");
                var skinPack = OfflineSkinPackWriter.Sync(instance, account);
                if (skinPack is not null)
                    onLogLine?.Invoke($"[EraLauncher] 已同步永久离线皮肤资源包：{Path.GetFileName(skinPack)}");
            }
        }
        catch (Exception ex)
        {
            onLogLine?.Invoke($"[EraLauncher] 离线皮肤同步跳过：{ex.Message}");
        }

        // Wire Authlib-Injector for external Yggdrasil accounts or local offline custom skins
        LocalSkinServer? localSkinServer = null;
        try
        {
            return await StartAsync();
        }
        catch
        {
            if (!HasProcess(instance.Id)) localSkinServer?.Dispose();
            throw;
        }

        async Task<LaunchedGameHandle> StartAsync()
        {
            var preferOfficial = string.Equals(cfg.MirrorSource, "official", StringComparison.OrdinalIgnoreCase);
            if (account.Type == AccountType.AuthlibInjector && !string.IsNullOrWhiteSpace(account.AuthlibServerUrl))
            {
                progress?.Report(new LaunchProgress("准备 Authlib-Injector 外置认证", 84));
                var agentJar = await AuthlibInjectorSupport.EnsureJarAsync(_paths, _downloadHttp, preferOfficial, ct);
                extraJvm.Add(new MArgument($"-javaagent:{agentJar}={account.AuthlibServerUrl}"));
                extraJvm.Add(new MArgument("-Dauthlibinjector.side=client"));
            }
            else if (account.Type == AccountType.Offline && !string.IsNullOrWhiteSpace(account.SkinPath) && File.Exists(account.SkinPath))
            {
                try
                {
                    progress?.Report(new LaunchProgress("准备离线自定义皮肤注入", 84));
                    var agentJar = await AuthlibInjectorSupport.EnsureJarAsync(_paths, _downloadHttp, preferOfficial, ct);
                    localSkinServer = LocalSkinServer.TryStart(account);
                    if (localSkinServer is not null)
                    {
                        extraJvm.Add(new MArgument($"-javaagent:{agentJar}={localSkinServer.BaseUrl}"));
                        extraJvm.Add(new MArgument("-Dauthlibinjector.side=client"));
                        extraJvm.Add(new MArgument($"-Dauthlibinjector.yggdrasil.prefetched={localSkinServer.PrefetchedMetadataBase64}"));
                    }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    localSkinServer?.Dispose();
                    localSkinServer = null;
                    onLogLine?.Invoke($"[EraLauncher] 临时皮肤服务未启用（永久包单独同步）：{ex.Message}");
                }
            }

            ct.ThrowIfCancellationRequested();
            var launchOption = GameArguments.Create(cfg, instance, options, session, javaPath, extraJvm);
            var process = await launcher.BuildProcessAsync(versionId, launchOption, ct);
            if (!string.Equals(instance.GameDir, instance.MinecraftRootDir, StringComparison.OrdinalIgnoreCase))
            {
                process.StartInfo.WorkingDirectory = instance.GameDir;
                process.StartInfo.Arguments = GameArguments.ReplaceGameDirArg(process.StartInfo.Arguments, instance.GameDir);
            }

            process.StartInfo.RedirectStandardOutput = true;
            process.StartInfo.RedirectStandardError = true;
            process.StartInfo.StandardOutputEncoding = Encoding.UTF8;
            process.StartInfo.StandardErrorEncoding = Encoding.UTF8;
            process.StartInfo.UseShellExecute = false;
            process.EnableRaisingEvents = true;

            process.OutputDataReceived += (_, e) => { if (e.Data is not null) onLogLine?.Invoke(e.Data); };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) onLogLine?.Invoke("[ERR] " + e.Data); };
            process.Exited += (_, _) =>
            {
                var code = 0;
                try { code = process.ExitCode; } catch { }
                lock (_procLock)
                {
                    if (_runningProcesses.TryGetValue(instance.Id, out var current) && ReferenceEquals(current, process))
                    {
                        _runningProcesses.Remove(instance.Id);
                        if (!_starting.Contains(instance.Id)) _occupied.Remove(directory);
                    }
                }
                try
                {
                    onLogLine?.Invoke($"[EraLauncher] 游戏进程已退出 (ExitCode={code})");
                    onExited?.Invoke(code);
                }
                finally
                {
                    localSkinServer?.Dispose();
                    process.Dispose();
                }
            };

            progress?.Report(new LaunchProgress("正在启动 Minecraft", 95, versionId));
            lock (_procLock)
            {
                try
                {
                    ct.ThrowIfCancellationRequested();
                    if (!process.Start()) throw new InvalidOperationException("无法启动 Minecraft 进程。");
                }
                catch
                {
                    process.Dispose();
                    throw;
                }
                _runningProcesses[instance.Id] = process;
            }

            try
            {
                process.PriorityClass = cfg.GameProcessPriority switch
                {
                    "High" => ProcessPriorityClass.High,
                    "AboveNormal" => ProcessPriorityClass.AboveNormal,
                    "BelowNormal" => ProcessPriorityClass.BelowNormal,
                    _ => ProcessPriorityClass.Normal
                };
            }
            catch { }

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            GameWindowGuard.Watch(process);

            progress?.Report(new LaunchProgress("游戏运行中", 100, $"PID {process.Id}"));
            return new LaunchedGameHandle(process.Id, instance.Id, versionId, DateTimeOffset.UtcNow);
        }
    }

    private bool HasProcess(string id)
    {
        lock (_procLock) return _runningProcesses.ContainsKey(id);
    }

    public bool StopInstance(string instanceId)
    {
        lock (_procLock)
        {
            if (!_runningProcesses.TryGetValue(instanceId, out var proc)) return false;
            try
            {
                if (!proc.HasExited) proc.Kill(entireProcessTree: true);
                // Exited owns removal, the directory lease and skin server disposal.
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    public static IReadOnlyList<string> TokenizeJvmArgs(string raw) => GameArguments.TokenizeJvmArgs(raw);
    public static bool SupportsQuickPlay(string mcVersion) => GameArguments.SupportsQuickPlay(mcVersion);
}

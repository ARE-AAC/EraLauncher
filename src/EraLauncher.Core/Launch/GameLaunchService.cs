using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CmlLib.Core;
using CmlLib.Core.Auth;
using CmlLib.Core.Installer.Forge;
using CmlLib.Core.Installer.NeoForge;
using CmlLib.Core.ModLoaders.FabricMC;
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

    public async Task<string> InstallLoaderIfNeededAsync(
        EraInstance instance,
        IProgress<LaunchProgress>? progress = null,
        CancellationToken ct = default)
    {
        var mcPath = new MinecraftPath(instance.MinecraftRootDir);
        var launcher = new MinecraftLauncher(mcPath);

        if (!string.IsNullOrWhiteSpace(instance.VersionId))
        {
            var existingJson = Path.Combine(instance.MinecraftRootDir, "versions", instance.VersionId, instance.VersionId + ".json");
            if (File.Exists(existingJson))
            {
                progress?.Report(new LaunchProgress("校验已有版本清单", 30, instance.VersionId));
                await launcher.InstallAsync(instance.VersionId, ct);
                return instance.VersionId;
            }
        }

        progress?.Report(new LaunchProgress("准备加载器", 15, $"{instance.McVersion} / {instance.LoaderType}"));
        string resolvedVersionId;

        switch (instance.LoaderType)
        {
            case ModLoaderType.Vanilla:
                await launcher.InstallAsync(instance.McVersion, ct);
                resolvedVersionId = instance.McVersion;
                break;

            case ModLoaderType.NeoForge:
            {
                var installer = new NeoForgeInstaller(launcher);
                resolvedVersionId = !string.IsNullOrWhiteSpace(instance.LoaderVersion)
                    ? await installer.Install(instance.McVersion, instance.LoaderVersion)
                    : await installer.Install(instance.McVersion);
                break;
            }

            case ModLoaderType.Forge:
            {
                var installer = new ForgeInstaller(launcher);
                resolvedVersionId = !string.IsNullOrWhiteSpace(instance.LoaderVersion)
                    ? await installer.Install(instance.McVersion, instance.LoaderVersion)
                    : await installer.Install(instance.McVersion);
                break;
            }

            case ModLoaderType.Fabric:
            {
                var fabricLoader = new FabricInstaller(_downloadHttp);
                resolvedVersionId = !string.IsNullOrWhiteSpace(instance.LoaderVersion)
                    ? await fabricLoader.Install(instance.McVersion, instance.LoaderVersion, mcPath)
                    : await fabricLoader.Install(instance.McVersion, mcPath);
                await launcher.InstallAsync(resolvedVersionId, ct);
                break;
            }

            case ModLoaderType.Quilt:
                throw new NotSupportedException("Milestone 1 暂未启用 Quilt 自动安装，请先导入已安装 Quilt 的实例或改用 Fabric / NeoForge。");

            default:
                await launcher.InstallAsync(instance.McVersion, ct);
                resolvedVersionId = instance.McVersion;
                break;
        }

        progress?.Report(new LaunchProgress("游戏资产校验完成", 65, resolvedVersionId));
        return resolvedVersionId;
    }

    internal void WhileStopped(Action write)
    {
        lock (_procLock)
        {
            if (_runningProcesses.Values.Any(p => !p.HasExited))
                throw new InvalidOperationException("游戏正在运行，请先退出游戏再修改光影。");
            write();
        }
    }

    public bool IsRunning(string instanceId)
    {
        lock (_procLock) return _runningProcesses.TryGetValue(instanceId, out var p) && !p.HasExited;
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
        lock (_procLock)
        {
            if (_runningProcesses.TryGetValue(instance.Id, out var active) && !active.HasExited)
                throw new InvalidOperationException($"实例「{instance.Name}」已在运行中（PID {active.Id}）。");
        }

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

        // Sync permanent offline skin resource pack (persists even if launcher closes before entering a world)
        try
        {
            var skinPack = OfflineSkinPackWriter.Sync(instance, account);
            if (skinPack is not null)
                onLogLine?.Invoke($"[EraLauncher] 已同步永久离线皮肤资源包：{Path.GetFileName(skinPack)}");
        }
        catch (Exception ex)
        {
            onLogLine?.Invoke($"[EraLauncher] 永久皮肤资源包同步跳过：{ex.Message}");
        }

        // Wire Authlib-Injector for external Yggdrasil accounts or local offline custom skins
        LocalSkinServer? localSkinServer = null;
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
            catch (Exception ex)
            {
                localSkinServer?.Dispose();
                localSkinServer = null;
                onLogLine?.Invoke($"[EraLauncher] 离线皮肤注入已跳过（将使用默认皮肤）：{ex.Message}");
            }
        }

        var defaultGcArgs = cfg.GcPreset?.ToLowerInvariant() switch
        {
            "zgc" => "-XX:+UseZGC -XX:+ZGenerational",
            "shenandoah" => "-XX:+UseShenandoahGC",
            "none" => "",
            _ => "-XX:+UseG1GC -XX:+UseStringDeduplication -XX:MaxGCPauseMillis=60"
        };
        var jvmText = !string.IsNullOrWhiteSpace(instance.JvmArgs)
            ? instance.JvmArgs
            : string.Join(" ", new[] { defaultGcArgs, cfg.GlobalJvmArgs }.Where(s => !string.IsNullOrWhiteSpace(s)));
        foreach (var tok in TokenizeJvmArgs(jvmText))
        {
            extraJvm.Add(new MArgument(tok));
        }

        var extraGame = new List<MArgument>();
        if (SupportsQuickPlay(instance.McVersion))
        {
            if (!string.IsNullOrWhiteSpace(options.QuickPlaySingleplayerWorld))
            {
                extraGame.Add(new MArgument("--quickPlaySingleplayer"));
                extraGame.Add(new MArgument(options.QuickPlaySingleplayerWorld));
            }
            else if (!string.IsNullOrWhiteSpace(options.QuickPlayMultiplayerAddress))
            {
                extraGame.Add(new MArgument("--quickPlayMultiplayer"));
                extraGame.Add(new MArgument(options.QuickPlayMultiplayerAddress));
            }
        }

        var maxRamMb = options.OverrideMemoryMb
            ?? (string.Equals(cfg.MemoryAllocationMode, "auto", StringComparison.OrdinalIgnoreCase)
                ? ComputeSmartMemoryMb(instance.MemoryMb)
                : (instance.MemoryMb > 0 ? instance.MemoryMb : cfg.DefaultMemoryMb));
        var minRamMb = Math.Clamp(cfg.MinMemoryMb, 256, maxRamMb);

        var launchOption = new MLaunchOption
        {
            Session = session,
            JavaPath = javaPath,
            MaximumRamMb = maxRamMb,
            MinimumRamMb = minRamMb,
            ScreenWidth = Math.Clamp(cfg.GameWindowWidth, 640, 7680),
            ScreenHeight = Math.Clamp(cfg.GameWindowHeight, 360, 4320),
            FullScreen = cfg.StartFullscreen,
            GameLauncherName = "EraLauncher",
            GameLauncherVersion = "0.3.5",
            ExtraJvmArguments = extraJvm,
            ExtraGameArguments = extraGame
        };

        var process = await launcher.BuildProcessAsync(versionId, launchOption, ct);
        if (!string.Equals(instance.GameDir, instance.MinecraftRootDir, StringComparison.OrdinalIgnoreCase))
        {
            process.StartInfo.WorkingDirectory = instance.GameDir;
            process.StartInfo.Arguments = ReplaceGameDirArg(process.StartInfo.Arguments, instance.GameDir);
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
                    _runningProcesses.Remove(instance.Id);
            }
            onLogLine?.Invoke($"[EraLauncher] 游戏进程已退出 (ExitCode={code})");
            onExited?.Invoke(code);
            try { localSkinServer?.Dispose(); } catch { }
            try { process.Dispose(); } catch { }
        };

        progress?.Report(new LaunchProgress("正在启动 Minecraft", 95, versionId));
        lock (_procLock)
        {
            if (!process.Start())
            {
                localSkinServer?.Dispose();
                process.Dispose();
                throw new InvalidOperationException("无法启动 Minecraft 进程。");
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

    public bool StopInstance(string instanceId)
    {
        lock (_procLock)
        {
            if (!_runningProcesses.TryGetValue(instanceId, out var proc)) return false;
            try
            {
                if (!proc.HasExited) proc.Kill(entireProcessTree: true);
                _runningProcesses.Remove(instanceId);
                proc.Dispose();
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    private static int ComputeSmartMemoryMb(int instanceRecommendedMb)
    {
        try
        {
            var totalBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            var totalMb = (int)(totalBytes / (1024 * 1024));
            if (totalMb >= 4096)
            {
                var target = Math.Clamp((int)(totalMb * 0.42), 2048, 8192);
                target = (target / 512) * 512;
                return Math.Max(target, Math.Min(instanceRecommendedMb, totalMb - 2048));
            }
        }
        catch { }
        return instanceRecommendedMb > 0 ? instanceRecommendedMb : 4096;
    }

    public static IReadOnlyList<string> TokenizeJvmArgs(string raw)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(raw)) return list;

        var sb = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (sb.Length > 0)
                {
                    list.Add(sb.ToString());
                    sb.Clear();
                }
            }
            else
            {
                sb.Append(c);
            }
        }
        if (sb.Length > 0) list.Add(sb.ToString());
        return list;
    }

    public static bool SupportsQuickPlay(string mcVersion)
    {
        var m = Regex.Match(mcVersion ?? "", @"1\.(\d+)");
        return m.Success && int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) >= 20;
    }

    private static string ReplaceGameDirArg(string args, string targetGameDir)
    {
        var marker = "--gameDir ";
        var idx = args.IndexOf(marker, StringComparison.Ordinal);
        if (idx < 0) return args;

        var valStart = idx + marker.Length;
        int valEnd;
        if (valStart < args.Length && args[valStart] == '"')
        {
            valEnd = args.IndexOf('"', valStart + 1);
            if (valEnd < 0) valEnd = args.Length;
            else valEnd += 1;
        }
        else
        {
            valEnd = args.IndexOf(' ', valStart);
            if (valEnd < 0) valEnd = args.Length;
        }

        var quoted = targetGameDir.Contains(' ') ? $"\"{targetGameDir}\"" : targetGameDir;
        return args[..valStart] + quoted + args[valEnd..];
    }
}

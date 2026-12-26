using System.Diagnostics;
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

public sealed record LaunchProgress(string Stage, double Percent, string? Detail = null);

public sealed record LaunchOptions
{
    public string? QuickPlaySingleplayerWorld { get; init; }
    public string? QuickPlayMultiplayerAddress { get; init; }
    public string? OverrideJavaPath { get; init; }
    public int? OverrideMemoryMb { get; init; }
}

public sealed record LaunchedGameHandle(int ProcessId, string InstanceId, string VersionId, DateTimeOffset StartedUtc);

public sealed class GameLaunchService
{
    private readonly AppPaths _paths;
    private readonly JavaDiscoveryService _javaService;
    private readonly Dictionary<string, Process> _runningProcesses = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _procLock = new();

    public GameLaunchService(AppPaths paths, JavaDiscoveryService javaService)
    {
        _paths = paths;
        _javaService = javaService;
    }

    public async Task<string> InstallLoaderIfNeededAsync(
        EraInstance instance,
        IProgress<LaunchProgress>? progress = null,
        CancellationToken ct = default)
    {
        var mcPath = new MinecraftPath(instance.MinecraftRootDir);
        var launcher = new MinecraftLauncher(mcPath);

        // If external version already has its version JSON on disk, reuse it directly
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
        string resolvedVersionId = instance.McVersion;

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
                var fabricLoader = new FabricInstaller(new HttpClient());
                resolvedVersionId = !string.IsNullOrWhiteSpace(instance.LoaderVersion)
                    ? await fabricLoader.Install(instance.McVersion, instance.LoaderVersion, mcPath)
                    : await fabricLoader.Install(instance.McVersion, mcPath);
                await launcher.InstallAsync(resolvedVersionId, ct);
                break;
            }

            default:
                await launcher.InstallAsync(instance.McVersion, ct);
                break;
        }

        progress?.Report(new LaunchProgress("游戏资产校验完成", 65, resolvedVersionId));
        return resolvedVersionId;
    }

    public async Task<LaunchedGameHandle> LaunchAsync(
        EraInstance instance,
        AccountRecord account,
        LaunchOptions? options = null,
        IProgress<LaunchProgress>? progress = null,
        Action<string>? onLogLine = null,
        CancellationToken ct = default)
    {
        options ??= new LaunchOptions();
        progress?.Report(new LaunchProgress("检查 Java 环境", 5));

        var javaPath = options.OverrideJavaPath ?? instance.JavaPath;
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
        var jvmText = string.IsNullOrWhiteSpace(instance.JvmArgs)
            ? "-XX:+UseG1GC -XX:+UseStringDeduplication -XX:MaxGCPauseMillis=60"
            : instance.JvmArgs;
        foreach (var tok in jvmText.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            extraJvm.Add(new MArgument(tok));
        }

        var extraGame = new List<MArgument>();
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

        var launchOption = new MLaunchOption
        {
            Session = session,
            JavaPath = javaPath,
            MaximumRamMb = options.OverrideMemoryMb ?? instance.MemoryMb,
            GameLauncherName = "EraLauncher",
            GameLauncherVersion = "0.1.0",
            ExtraJvmArguments = extraJvm,
            ExtraGameArguments = extraGame
        };

        // Ensure isolated gameDir is honored when instance uses version-isolated folder
        var process = await launcher.BuildProcessAsync(versionId, launchOption);
        if (!string.Equals(instance.GameDir, instance.MinecraftRootDir, StringComparison.OrdinalIgnoreCase))
        {
            process.StartInfo.WorkingDirectory = instance.GameDir;
            process.StartInfo.Arguments = ReplaceGameDirArg(process.StartInfo.Arguments, instance.GameDir);
        }

        process.StartInfo.RedirectStandardOutput = true;
        process.StartInfo.RedirectStandardError = true;
        process.StartInfo.UseShellExecute = false;
        process.EnableRaisingEvents = true;

        process.OutputDataReceived += (_, e) => { if (e.Data is not null) onLogLine?.Invoke(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) onLogLine?.Invoke("[ERR] " + e.Data); };
        process.Exited += (_, _) =>
        {
            lock (_procLock) { _runningProcesses.Remove(instance.Id); }
            onLogLine?.Invoke($"[EraLauncher] 游戏进程已退出 (ExitCode={process.ExitCode})");
        };

        progress?.Report(new LaunchProgress("正在启动 Minecraft", 95, versionId));
        if (!process.Start())
            throw new InvalidOperationException("无法启动 Minecraft 进程。");

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        lock (_procLock)
        {
            _runningProcesses[instance.Id] = process;
        }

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
                return true;
            }
            catch
            {
                return false;
            }
        }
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

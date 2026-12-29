using System.Text;
using System.Text.RegularExpressions;
using CmlLib.Core.Auth;
using CmlLib.Core.ProcessBuilder;
using EraLauncher.Core.Config;
using EraLauncher.Core.Instances;

namespace EraLauncher.Core.Launch;

internal static class GameArguments
{
    internal static MLaunchOption Create(LauncherConfig cfg, EraInstance instance, LaunchOptions options,
        MSession session, string javaPath, List<MArgument> extraJvm)
    {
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
        if (maxRamMb < 256) throw new ArgumentException("最大内存至少需要 256 MB。", nameof(options));
        var minRamMb = Math.Clamp(cfg.MinMemoryMb, 256, maxRamMb);

        return new MLaunchOption
        {
            Session = session,
            JavaPath = javaPath,
            MaximumRamMb = maxRamMb,
            MinimumRamMb = minRamMb,
            ScreenWidth = Math.Clamp(cfg.GameWindowWidth, 640, 7680),
            ScreenHeight = Math.Clamp(cfg.GameWindowHeight, 360, 4320),
            FullScreen = cfg.StartFullscreen,
            GameLauncherName = "EraLauncher",
            GameLauncherVersion = Updates.UpdateService.CurrentVersion,
            ExtraJvmArguments = extraJvm,
            ExtraGameArguments = extraGame
        };
    }

    internal static int ComputeSmartMemoryMb(int instanceRecommendedMb)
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

    internal static IReadOnlyList<string> TokenizeJvmArgs(string raw)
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

    internal static bool SupportsQuickPlay(string mcVersion)
    {
        var m = Regex.Match(mcVersion ?? "", @"1\.(\d+)");
        return m.Success && int.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var minor) && minor >= 20;
    }

    internal static string ReplaceGameDirArg(string args, string targetGameDir)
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

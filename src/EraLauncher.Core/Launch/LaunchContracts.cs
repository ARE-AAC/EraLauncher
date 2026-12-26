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

public sealed record LaunchProgress(string Stage, double Percent, string? Detail = null);

public sealed record LaunchOptions
{
    public string? QuickPlaySingleplayerWorld { get; init; }
    public string? QuickPlayMultiplayerAddress { get; init; }
    public string? OverrideJavaPath { get; init; }
    public int? OverrideMemoryMb { get; init; }
}

public sealed record LaunchedGameHandle(int ProcessId, string InstanceId, string VersionId, DateTimeOffset StartedUtc);

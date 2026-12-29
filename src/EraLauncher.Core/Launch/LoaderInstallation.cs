using CmlLib.Core;
using CmlLib.Core.Installer.Forge;
using CmlLib.Core.Installer.NeoForge;
using CmlLib.Core.ModLoaders.FabricMC;
using EraLauncher.Core.Instances;

namespace EraLauncher.Core.Launch;

internal static class LoaderInstallation
{
    internal static async Task<string> InstallAsync(HttpClient downloadHttp,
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
                var fabricLoader = new FabricInstaller(downloadHttp);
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
}

using System.Reflection;
using EraLauncher.Core.Auth;
using EraLauncher.Core.Instances;

namespace EraLauncher.Core.Launch;

public sealed record PeerSkinSyncStatus(
    bool Supported,
    bool Installed,
    string? InstalledFileName,
    string BundledFileName);

/// <summary>
/// Manages the bundled MIT companion mod (era-skin-sync) and JVM properties so offline
/// custom skins sync directly over Minecraft LAN / Terracotta / NeoForge connections.
/// </summary>
public static class PeerSkinSyncSupport
{
    public const string BundledFileName = "era-skin-sync-1.21.1-neoforge-1.0.0.jar";
    private const string EmbeddedResourceName = "EraLauncher.Core.Launch.Assets." + BundledFileName;
    private const string FilePrefix = "era-skin-sync";
    internal const int MaxSyncableSkinBytes = 131_072; // 128 KiB; matches EraSkinSync SkinValidation.MAX_BYTES

    public static bool SupportsInstance(EraInstance? instance)
    {
        if (instance is null) return false;
        return string.Equals(instance.McVersion?.Trim(), "1.21.1", StringComparison.OrdinalIgnoreCase)
            && instance.LoaderType == ModLoaderType.NeoForge;
    }

    public static string? FindInstalledFileName(EraInstance? instance)
    {
        if (instance is null || string.IsNullOrWhiteSpace(instance.GameDir)) return null;
        var modsDir = LocalFiles.Child(instance.GameDir, "mods");
        if (!Directory.Exists(modsDir)) return null;

        foreach (var path in Directory.EnumerateFiles(modsDir, "*.jar", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(path);
            if (name.StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase))
                return name;
        }

        return null;
    }

    public static bool IsInstalled(EraInstance? instance) => FindInstalledFileName(instance) is not null;

    public static PeerSkinSyncStatus GetStatus(EraInstance? instance)
    {
        var installed = FindInstalledFileName(instance);
        return new PeerSkinSyncStatus(
            Supported: SupportsInstance(instance),
            Installed: installed is not null,
            InstalledFileName: installed,
            BundledFileName: BundledFileName);
    }

    public static PeerSkinSyncStatus EnsureInstalled(EraInstance instance)
    {
        if (!SupportsInstance(instance))
            throw new InvalidOperationException("当前实例不是 Minecraft 1.21.1 NeoForge，暂不支持内置联机皮肤互通模块。");
        if (string.IsNullOrWhiteSpace(instance.GameDir) || !Directory.Exists(instance.GameDir))
            throw new DirectoryNotFoundException("实例游戏目录不存在，请先检查实例配置。");

        var modsDir = LocalFiles.Child(instance.GameDir, "mods");
        Directory.CreateDirectory(modsDir);
        var target = LocalFiles.Child(modsDir, BundledFileName);
        var temp = target + ".tmp";

        var jarBytes = ReadBundledJarBytes();
        try
        {
            File.WriteAllBytes(temp, jarBytes);
            File.Move(temp, target, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            throw;
        }

        // Clean stale disabled copies or older versions of the same companion mod.
        foreach (var path in Directory.EnumerateFiles(modsDir, $"{FilePrefix}*", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(path);
            if (string.Equals(name, BundledFileName, StringComparison.OrdinalIgnoreCase)) continue;
            if (name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(path); } catch { }
            }
        }

        return GetStatus(instance);
    }

    public static bool TryBuildJvmArguments(
        AccountRecord account,
        out IReadOnlyList<string> args,
        out string? skipReason)
    {
        args = Array.Empty<string>();
        skipReason = null;

        if (account.Type != AccountType.Offline || string.IsNullOrWhiteSpace(account.SkinPath))
            return false;
        if (!File.Exists(account.SkinPath))
            return false;

        var bytes = Skins.SkinService.ReadValidatedSkin(account.SkinPath);
        if (bytes is null)
        {
            skipReason = "皮肤 PNG 无效";
            return false;
        }
        if (bytes.Length > MaxSyncableSkinBytes)
        {
            skipReason = $"皮肤体积 {bytes.Length / 1024} KiB 超出联机同步上限（128 KiB）";
            return false;
        }
        if (!Skins.SkinService.TryValidateMinecraftSkinPng(bytes, out var width, out var height, out _))
        {
            skipReason = "皮肤 PNG 校验未通过";
            return false;
        }
        var supportedDimensions = (width == 64 && height == 32)
            || (width == height && width is 64 or 128 or 256);
        if (!supportedDimensions)
        {
            skipReason = $"皮肤分辨率 {width}x{height} 超出联机同步支持范围（64x32 / 64x64 / 128x128 / 256x256）";
            return false;
        }

        var fullPath = Path.GetFullPath(account.SkinPath);
        var model = string.Equals(account.SkinModel, "slim", StringComparison.OrdinalIgnoreCase)
            ? "slim"
            : "classic";
        args =
        [
            $"-Dera.skin.path={fullPath}",
            $"-Dera.skin.model={model}"
        ];
        return true;
    }

    public static IReadOnlyList<string> BuildJvmArguments(AccountRecord account)
        => TryBuildJvmArguments(account, out var args, out _) ? args : Array.Empty<string>();

    internal static byte[] ReadBundledJarBytes()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedResourceName)
            ?? throw new InvalidOperationException($"内嵌联机皮肤模块缺失：{EmbeddedResourceName}");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }
}

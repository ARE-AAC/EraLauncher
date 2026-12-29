using System.IO.Compression;
using System.Text.Json;
using EraLauncher.Core.Auth;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Localization;

namespace EraLauncher.Core.Launch;

/// <summary>
/// Persists the player's offline custom skin into a non-destructive resource pack
/// (<c>resourcepacks/EraOfflineSkin.zip</c>) and mounts it in <c>options.txt</c>.
/// This ensures custom offline skins stay visible in-game even if the launcher is closed
/// before entering a world (when the ephemeral <see cref="LocalSkinServer"/> stops).
/// </summary>
public static class OfflineSkinPackWriter
{
    public const string PackName = "EraOfflineSkin.zip";
    private const string MarkerEntry = "era-skin.json";
    private const string OptionEntry = "file/" + PackName;
    private const int MaxSkinBytes = 2 * 1024 * 1024;
    private static readonly object Gate = new();

    private static readonly string[] ModernDefaultSkinNames =
    [
        "alex", "ari", "efe", "kai", "makena", "noor", "steve", "sunny", "zuri"
    ];

    /// <summary>
    /// Synchronizes <c>EraOfflineSkin.zip</c> for the target instance and account.
    /// Writes and mounts the pack for offline accounts with a valid local PNG skin;
    /// cleanly removes and unmounts any launcher-generated skin pack otherwise.
    /// </summary>
    public static string? Sync(EraInstance instance, AccountRecord account)
    {
        if (string.IsNullOrWhiteSpace(instance.GameDir) || !Directory.Exists(instance.GameDir))
            return null;

        lock (Gate)
        {
            var folder = LocalFiles.Child(instance.GameDir, "resourcepacks");
            var output = LocalFiles.Child(folder, PackName);
            var options = LocalFiles.Child(instance.GameDir, "options.txt");

            var shouldApply = account.Type == AccountType.Offline
                && !string.IsNullOrWhiteSpace(account.SkinPath)
                && File.Exists(account.SkinPath);

            if (!shouldApply)
            {
                RemoveGeneratedPack(output, options);
                return null;
            }

            var skinBytes = File.ReadAllBytes(account.SkinPath!);
            if (skinBytes.Length is < 8 or > MaxSkinBytes)
                throw new InvalidDataException("离线皮肤文件无效或超过 2 MB 限制。");

            if (File.Exists(output) && !IsGeneratedPackFile(output))
                throw new InvalidDataException("检测到非浮星启动器生成的同名资源包 EraOfflineSkin.zip，已跳过覆盖。");

            var format = ResolvePackFormat(instance.McVersion);
            const string description = "浮星 · 离线自定义皮肤永久包";
            object meta = format >= 65
                ? new { min_format = format, max_format = format, description }
                : new { pack_format = format, description };

            LocalFiles.Replace(output, stream =>
            {
                using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);

                void PutJson(string entryPath, object value)
                {
                    var entry = zip.CreateEntry(entryPath);
                    entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    using var w = entry.Open();
                    JsonSerializer.Serialize(w, value);
                }

                void PutPng(string entryPath)
                {
                    var entry = zip.CreateEntry(entryPath, CompressionLevel.Fastest);
                    entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    using var w = entry.Open();
                    w.Write(skinBytes, 0, skinBytes.Length);
                }

                PutJson("pack.mcmeta", new { pack = meta });
                PutJson(MarkerEntry, new
                {
                    generator = "StarEraLauncher",
                    account = account.Username,
                    model = account.SkinModel
                });

                // MC 1.20.2+ (9 wide + 9 slim default skins in DefaultPlayerSkin.DEFAULT_SKINS)
                foreach (var name in ModernDefaultSkinNames)
                {
                    PutPng($"assets/minecraft/textures/entity/player/wide/{name}.png");
                    PutPng($"assets/minecraft/textures/entity/player/slim/{name}.png");
                }

                // Legacy MC <= 1.20.1 default skins
                PutPng("assets/minecraft/textures/entity/steve.png");
                PutPng("assets/minecraft/textures/entity/alex.png");
            });

            UpdateOptions(options, mount: true);
            return output;
        }
    }

    private static void RemoveGeneratedPack(string output, string options)
    {
        if (File.Exists(output) && IsGeneratedPackFile(output))
        {
            try { File.Delete(output); } catch { }
            UpdateOptions(options, mount: false);
        }
        else if (!File.Exists(output) && File.Exists(options))
        {
            UpdateOptions(options, mount: false);
        }
    }

    private static bool IsGeneratedPackFile(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            return zip.GetEntry(MarkerEntry) is not null;
        }
        catch
        {
            return false;
        }
    }

    private static int ResolvePackFormat(string mcVersion)
    {
        try { return NonDestructiveResourcePackWriter.Format(mcVersion); }
        catch { return 34; }
    }

    private static void UpdateOptions(string optionsPath, bool mount)
    {
        var before = File.Exists(optionsPath) ? LocalFiles.Read(optionsPath) : "";
        var updated = mount
            ? MountOption(before, OptionEntry)
            : UnmountOption(before, OptionEntry);
        if (updated != before)
            LocalFiles.Write(optionsPath, updated);
    }

    internal static string MountOption(string raw, string item)
    {
        const string prefix = "resourcePacks:";
        var nl = raw.Contains("\r\n") ? "\r\n" : "\n";
        var lines = raw.Replace("\r\n", "\n").Split('\n').ToList();
        var count = lines.Count(l => l.StartsWith(prefix, StringComparison.Ordinal));
        if (count > 1) return raw;

        var row = lines.FindIndex(l => l.StartsWith(prefix, StringComparison.Ordinal));
        List<string> packs;
        if (row < 0)
        {
            packs = ["vanilla", item];
        }
        else
        {
            packs = JsonSerializer.Deserialize<List<string>>(lines[row][prefix.Length..]) ?? ["vanilla"];
            packs.RemoveAll(p => p == item);
            packs.Add(item);
        }

        var setting = prefix + JsonSerializer.Serialize(packs);
        if (row >= 0) lines[row] = setting;
        else if (lines.Count == 1 && lines[0] == "") lines[0] = setting;
        else lines.Insert(lines[^1] == "" ? lines.Count - 1 : lines.Count, setting);
        return string.Join(nl, lines);
    }

    internal static string UnmountOption(string raw, string item)
    {
        if (string.IsNullOrEmpty(raw)) return raw;
        const string prefix = "resourcePacks:";
        var nl = raw.Contains("\r\n") ? "\r\n" : "\n";
        var lines = raw.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count(l => l.StartsWith(prefix, StringComparison.Ordinal)) != 1) return raw;

        var row = lines.FindIndex(l => l.StartsWith(prefix, StringComparison.Ordinal));
        var packs = JsonSerializer.Deserialize<List<string>>(lines[row][prefix.Length..]);
        if (packs is null || packs.RemoveAll(p => p == item) == 0) return raw;

        lines[row] = prefix + JsonSerializer.Serialize(packs);
        return string.Join(nl, lines);
    }
}

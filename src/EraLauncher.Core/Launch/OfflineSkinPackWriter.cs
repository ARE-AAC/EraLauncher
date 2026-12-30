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

        lock (ResourcePackOptions.Gate)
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

            if (File.Exists(output) && !IsGeneratedPackFile(output))
                throw new InvalidDataException("同名资源包损坏或不属于启动器，未覆盖。");
            var skinBytes = Skins.SkinService.ReadValidatedSkin(account.SkinPath!);
            if (skinBytes == null)
            {
                RemoveGeneratedPack(output, options);
                throw new InvalidDataException("皮肤文件无效，已停用旧的离线皮肤。");
            }
            var mount = new ResourcePackOptions(options, OptionEntry, true);
            var format = NonDestructiveResourcePackWriter.Format(instance.McVersion);
            const string description = "浮星 · 离线自定义皮肤永久包";
            object meta = format >= 65
                ? new { min_format = format, max_format = format, description }
                : new { pack_format = format, description };

            mount.Publish(output, stream =>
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

            return output;
        }
    }

    /// <summary>
    /// Unmounts and removes any launcher-generated <c>EraOfflineSkin.zip</c> so peer skin sync
    /// renders per-player textures without replacing unrelated offline teammates with the local skin.
    /// </summary>
    public static void RemoveIfGenerated(EraInstance instance)
    {
        if (string.IsNullOrWhiteSpace(instance.GameDir) || !Directory.Exists(instance.GameDir))
            return;

        lock (ResourcePackOptions.Gate)
        {
            var folder = LocalFiles.Child(instance.GameDir, "resourcepacks");
            var output = LocalFiles.Child(folder, PackName);
            var options = LocalFiles.Child(instance.GameDir, "options.txt");
            RemoveGeneratedPack(output, options);
        }
    }

    private static void RemoveGeneratedPack(string output, string options)
    {
        var exists = File.Exists(output);
        if (exists && !IsGeneratedPackFile(output)) return;
        new ResourcePackOptions(options, OptionEntry, false).Apply();
        if (exists) File.Delete(output);
    }

    private static bool IsGeneratedPackFile(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            if (zip.GetEntry(MarkerEntry) is not { } marker ||
                zip.Entries.Count(e => e.FullName == MarkerEntry) != 1) return false;
            using var doc = JsonDocument.Parse(LocalFiles.Read(marker, 65536));
            return doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("generator", out var generator) &&
                generator.ValueKind == JsonValueKind.String && generator.GetString() == "StarEraLauncher";
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException)
        {
            return false;
        }
    }
}

using System.IO.Compression;

namespace EraLauncher.Core.Vault;

/// <summary>
/// Single authoritative classifier for local Minecraft resource files (.jar / .zip / .mrpack),
/// shared by both the Personal Resource Vault and the built-in browser download quick-install.
/// </summary>
public static class ResourceVaultClassifier
{
    public static readonly string[] AllKinds = ["mod", "shader", "resourcepack", "datapack", "map", "modpack"];

    public static bool IsValidKind(string? kind)
        => !string.IsNullOrWhiteSpace(kind) && AllKinds.Contains(kind.Trim().ToLowerInvariant());

    public static string NormalizeKind(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "mod";
        var v = raw.Trim().ToLowerInvariant();
        return v switch
        {
            "mod" or "mods" => "mod",
            "shader" or "shaders" or "shaderpack" or "shaderpacks" => "shader",
            "resourcepack" or "resourcepacks" or "resource" => "resourcepack",
            "datapack" or "datapacks" => "datapack",
            "map" or "maps" or "world" or "worlds" or "save" or "saves" => "map",
            "modpack" or "modpacks" or "pack" => "modpack",
            _ => "resourcepack"
        };
    }

    public static string FolderName(string kind) => NormalizeKind(kind) switch
    {
        "mod" => "mods",
        "shader" => "shaders",
        "resourcepack" => "resourcepacks",
        "datapack" => "datapacks",
        "map" => "maps",
        "modpack" => "modpacks",
        _ => "resourcepacks"
    };

    public static bool IsSupportedArchive(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.Equals(".jar", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".mrpack", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Inspects file extension and archive structure to determine the exact Minecraft resource category.
    /// </summary>
    public static string DetectKind(string filePath, string? hintKind = null)
    {
        var ext = Path.GetExtension(filePath);
        if (ext.Equals(".jar", StringComparison.OrdinalIgnoreCase)) return "mod";
        if (ext.Equals(".mrpack", StringComparison.OrdinalIgnoreCase)) return "modpack";

        if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(filePath))
        {
            var inspected = InspectZipKind(filePath);
            if (inspected != null) return inspected;
        }

        return IsValidKind(hintKind) ? NormalizeKind(hintKind) : "resourcepack";
    }

    private static string? InspectZipKind(string zipPath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            bool hasPackMeta = false;
            bool hasAssets = false;
            bool hasData = false;
            bool hasShader = false;
            bool hasLevelDat = false;

            int scanned = 0;
            foreach (var entry in zip.Entries)
            {
                if (++scanned > 4000) break;
                var name = entry.FullName.Replace('\\', '/').TrimStart('/');
                if (name.Length == 0) continue;

                if (name.Equals("modrinth.index.json", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("mcbbs.packmeta", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("manifest.json", StringComparison.OrdinalIgnoreCase))
                {
                    if (name.Equals("manifest.json", StringComparison.OrdinalIgnoreCase))
                    {
                        using var sr = new StreamReader(entry.Open());
                        var head = sr.ReadToEnd();
                        if (head.Contains("\"minecraft\"", StringComparison.OrdinalIgnoreCase)
                            && head.Contains("\"manifestType\"", StringComparison.OrdinalIgnoreCase))
                            return "modpack";
                    }
                    else
                    {
                        return "modpack";
                    }
                }

                if (name.Equals("level.dat", StringComparison.OrdinalIgnoreCase)
                    || (name.EndsWith("/level.dat", StringComparison.OrdinalIgnoreCase) && name.Count(c => c == '/') == 1))
                {
                    hasLevelDat = true;
                }

                if (name.Equals("shaders/shaders.properties", StringComparison.OrdinalIgnoreCase)
                    || (name.StartsWith("shaders/", StringComparison.OrdinalIgnoreCase)
                        && (name.EndsWith(".fsh", StringComparison.OrdinalIgnoreCase)
                            || name.EndsWith(".vsh", StringComparison.OrdinalIgnoreCase)
                            || name.EndsWith(".properties", StringComparison.OrdinalIgnoreCase))))
                {
                    hasShader = true;
                }

                if (name.Equals("pack.mcmeta", StringComparison.OrdinalIgnoreCase)) hasPackMeta = true;
                if (name.StartsWith("assets/", StringComparison.OrdinalIgnoreCase)) hasAssets = true;
                if (name.StartsWith("data/", StringComparison.OrdinalIgnoreCase)) hasData = true;
            }

            if (hasLevelDat) return "map";
            if (hasShader) return "shader";
            if (hasPackMeta && hasData && !hasAssets) return "datapack";
            if (hasPackMeta) return "resourcepack";
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            // Non-standard or locked archive: fall back gracefully to hint.
        }
        return null;
    }
}

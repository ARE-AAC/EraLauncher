using System.IO.Compression;
using System.Text.Json;
using EraLauncher.Core.Infrastructure;
using EraLauncher.Core.PackUpdates;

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
        if (!IsSupportedArchive(filePath)) throw new InvalidDataException("不支持的文件类型。");
        PackIo.Segment(Path.GetFileName(filePath));
        if (new FileInfo(filePath).LinkTarget != null) throw new InvalidDataException("请使用原文件。");
        using var archive = ArchiveReader.Open(filePath);
        var entries = Inspect(archive);
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext == ".jar")
        {
            string[] markers = ["fabric.mod.json", "quilt.mod.json", "META-INF/mods.toml",
                "META-INF/neoforge.mods.toml", "META-INF/jarjar/metadata.json", "mcmod.info"];
            if (markers.Any(entries.ContainsKey)) return "mod";
            throw new InvalidDataException("未识别到模组描述文件。");
        }

        var kinds = new List<string>();
        if (entries.TryGetValue("modrinth.index.json", out var index)
            && Manifest(index, "game", "minecraft", "files", JsonValueKind.Array))
            kinds.Add("modpack");
        if (ext == ".mrpack" && kinds.Count == 0) throw new InvalidDataException("整合包索引缺失。");
        if (entries.TryGetValue("manifest.json", out var manifest)
            && Manifest(manifest, "manifestType", "minecraftModpack", "minecraft", JsonValueKind.Object))
            kinds.Add("modpack");
        if (entries.Keys.Any(n => n == "level.dat" ||
            n.EndsWith("/level.dat", StringComparison.Ordinal) && n.Count(c => c == '/') == 1))
            kinds.Add("map");
        if (entries.Keys.Any(n => n.StartsWith("shaders/", StringComparison.Ordinal)
            && Path.GetExtension(n) is ".fsh" or ".vsh" or ".properties")) kinds.Add("shader");
        if (entries.ContainsKey("pack.mcmeta"))
        {
            var data = entries.Keys.Any(n => n.StartsWith("data/", StringComparison.Ordinal));
            var assets = entries.Keys.Any(n => n.StartsWith("assets/", StringComparison.Ordinal));
            if (data && assets && hintKind is not ("resourcepack" or "datapack"))
                throw new InvalidDataException("双用途包请先指定资源包或数据包分类。");
            if (data || assets) kinds.Add(data && assets ? hintKind! : data ? "datapack" : "resourcepack");
        }
        return kinds.Count == 1 ? kinds[0] : throw new InvalidDataException("未识别或存在冲突的资源结构。");
    }

    private static bool Manifest(ZipArchiveEntry entry, string key, string expected, string field, JsonValueKind kind)
    {
        try
        {
            using var doc = JsonDocument.Parse(LocalFiles.Read(entry, 4 << 20));
            var root = doc.RootElement;
            return root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out var value)
                && value.ValueKind == JsonValueKind.String && value.GetString() == expected
                && root.TryGetProperty(field, out var data) && data.ValueKind == kind;
        }
        catch (JsonException ex) { throw new InvalidDataException("清单格式错误。", ex); }
    }

    private static Dictionary<string, ZipArchiveEntry> Inspect(ZipArchive zip)
    {
        if (zip.Entries.Count > 65536) throw new InvalidDataException("压缩条目过多。");
        var result = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        long left = 4L << 30;
        foreach (var entry in zip.Entries)
        {
            var name = PackIo.Relative(entry.FullName.TrimEnd('/'));
            if (name.Count(c => c == '/') > 32 || ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000
                || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0
                || entry.Length > left || entry.Length > 512L << 20 || entry.Length / 500 > Math.Max(8192, entry.CompressedLength))
                throw new InvalidDataException("不支持的归档结构或大小。");
            left -= entry.Length;
            if (entry.Name.Length > 0 && !result.TryAdd(name, entry)) throw new InvalidDataException("重复压缩条目。");
        }
        return result;
    }
}

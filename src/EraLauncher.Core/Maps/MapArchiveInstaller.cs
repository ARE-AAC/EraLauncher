using System.IO.Compression;
using System.Text.RegularExpressions;

namespace EraLauncher.Core.Maps;

internal sealed record WorldEntry(string Name, long SizeBytes, DateTime LastModifiedUtc);
internal sealed record WorldBackup(string Path, long SizeBytes);

internal sealed class MapArchiveInstaller
{
    internal const long MaxSize = 2L << 30;
    private static readonly Regex Device = new(@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[1-9¹²³]) *(?:\.|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private readonly object _publish = new();

    private static string Saves(string game)
    {
        var root = new DirectoryInfo(game);
        if (root.LinkTarget != null) throw new IOException("游戏目录是链接。");
        var saves = LocalFiles.Child(root.FullName, "saves");
        if (new DirectoryInfo(saves).LinkTarget != null) throw new IOException("存档目录是链接。");
        return saves;
    }

    private static string Segment(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255 || name.EndsWith('.') || name.EndsWith(' ') ||
            name.IndexOfAny(['/', '\\', ':', '?', '*', '"', '<', '>', '|', '\uFFFD']) >= 0 ||
            name.Any(char.IsControl) || Device.IsMatch(name))
            throw new InvalidDataException("非法存档路径：" + name);
        return name;
    }

    private static string Inspect(ZipArchive zip, CancellationToken ct)
    {
        if (zip.Entries.Count > 100_000) throw new InvalidDataException("地图条目过多。");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long remaining = MaxSize;
        string? prefix = null;
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            string path = entry.FullName.Replace('\\', '/');
            bool directory = path.EndsWith('/');
            var key = directory ? path[..^1] : path;
            var parts = key.Split('/');
            if (parts.Length > 80 || !seen.Add(key) || (remaining -= entry.Length) < 0 ||
                ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000 ||
                (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("地图含重复路径、链接或大小超过 2 GiB。");
            foreach (string part in parts) Segment(part);
            if (directory || parts.Length > 3 || !parts[^1].Equals("level.dat", StringComparison.OrdinalIgnoreCase)) continue;
            if (prefix != null) throw new InvalidDataException("压缩包中有多个世界，请分别导入。");
            prefix = path[..^9];
        }
        return prefix ?? throw new InvalidDataException("未找到世界根目录下的 level.dat。");
    }

    private static void Extract(ZipArchive zip, string prefix, string stage, CancellationToken ct)
    {
        byte[] buffer = new byte[131072];
        long left = MaxSize;
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var path = entry.FullName.Replace('\\', '/');
            if (!path.StartsWith(prefix, StringComparison.Ordinal) || path.EndsWith('/')) continue;
            var parts = path[prefix.Length..].Split('/');
            if (parts[^1].Equals("session.lock", StringComparison.OrdinalIgnoreCase)) continue;
            var file = parts.Aggregate(stage, LocalFiles.Child);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var output = new FileStream(file, FileMode.CreateNew);
            using var input = entry.Open();
            long size = 0;
            while (input.Read(buffer) is int n && n > 0)
            {
                ct.ThrowIfCancellationRequested();
                if ((left -= n) < 0 || (size += n) > entry.Length) throw new InvalidDataException("地图解压大小超限。");
                output.Write(buffer, 0, n);
            }
            if (size != entry.Length) throw new InvalidDataException("地图文件已截断。");
        }
    }

    internal WorldEntry Install(string game, string archive, string? name, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || new FileInfo(archive).Length > MaxSize)
            throw new InvalidDataException("请选择不超过 2 GiB 的地图 ZIP。");
        using var zip = ArchiveReader.Open(archive);
        var prefix = Inspect(zip, ct);
        var title = Segment(!string.IsNullOrWhiteSpace(name) ? name.Trim() :
            prefix.Length == 0 ? Path.GetFileNameWithoutExtension(archive) : prefix.Split('/')[^2]);
        var saves = Saves(game);
        var stage = LocalFiles.Child(game, ".era-map-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            Extract(zip, prefix, stage, ct);
            WorldMetadata.Validate(LocalFiles.Child(stage, "level.dat"));
            var info = Describe(stage, ct);
            lock (_publish)
            {
                ct.ThrowIfCancellationRequested();
                Directory.CreateDirectory(saves);
                var world = title;
                for (int n = 2; Path.Exists(LocalFiles.Child(saves, world)); n++) world = $"{title} ({n})";
                Directory.Move(stage, LocalFiles.Child(saves, world));
                return info with { Name = world };
            }
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }

    private static IEnumerable<FileInfo> Files(string world)
        => new DirectoryInfo(world).EnumerateFiles("*", new EnumerationOptions
        {
            RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false
        });

    private static WorldEntry Describe(string path, CancellationToken ct)
    {
        long size = 0;
        var modified = Directory.GetLastWriteTimeUtc(path);
        foreach (var file in Files(path))
        {
            ct.ThrowIfCancellationRequested();
            size += file.Length;
            if (file.LastWriteTimeUtc > modified) modified = file.LastWriteTimeUtc;
        }
        return new(Path.GetFileName(path), size, modified);
    }

    internal static WorldEntry[] List(string game, CancellationToken ct)
    {
        var saves = Saves(game);
        if (!Directory.Exists(saves)) return [];
        return Directory.EnumerateDirectories(saves, "*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint })
            .Where(dir => new FileInfo(Path.Combine(dir, "level.dat")) is { Exists: true, LinkTarget: null })
            .Select(dir => Describe(dir, ct)).OrderByDescending(w => w.LastModifiedUtc).ToArray();
    }

    internal static WorldBackup Backup(string game, string world, string outputPath, CancellationToken ct)
    {
        var root = LocalFiles.Child(Saves(game), Segment(world));
        if (!File.Exists(LocalFiles.Child(root, "level.dat"))) throw new InvalidDataException("找不到世界。");
        var output = Path.GetFullPath(outputPath);
        if (!Path.IsPathFullyQualified(outputPath) || !output.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
            output.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || Path.Exists(output))
            throw new IOException("请在世界目录外选择新的 ZIP 文件名。");
        LocalFiles.Replace(output, stream =>
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create, true);
            foreach (var file in Files(root))
            {
                ct.ThrowIfCancellationRequested();
                if (file.Name.Equals("session.lock", StringComparison.OrdinalIgnoreCase)) continue;
                var relative = Path.GetRelativePath(root, file.FullName).Replace('\\', '/');
                zip.CreateEntryFromFile(file.FullName, relative, CompressionLevel.Fastest);
            }
        }, overwrite: false);
        return new(output, new FileInfo(output).Length);
    }
}

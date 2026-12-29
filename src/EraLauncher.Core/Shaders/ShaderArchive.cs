using System.IO.Compression;
using System.Text;
using System.Security.Cryptography;
using EraLauncher.Core.Infrastructure;
using EraLauncher.Core.PackUpdates;

namespace EraLauncher.Core.Shaders;

// Enumerate an archive or directory without extracting. Open delegates live only during the iteration.
internal static class ShaderArchive
{
    internal sealed record Part(string Name, long Size, Func<Stream> Open)
    {
        internal bool Folder => Name.EndsWith('/');

        internal string Read()
        {
            using var input = Open();
            var bytes = new byte[checked((int)Size)];
            input.ReadExactly(bytes);
            CheckEnd(input);
            return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        }

        internal void CopyTo(Stream output, byte[] buffer)
        {
            using var input = Open();
            for (long left = Size; left > 0;)
            {
                var count = (int)Math.Min(buffer.Length, left);
                input.ReadExactly(buffer.AsSpan(0, count));
                output.Write(buffer, 0, count);
                left -= count;
            }
            CheckEnd(input);
        }

        private static void CheckEnd(Stream input)
        {
            if (input.ReadByte() != -1) throw new InvalidDataException("光影文件实际长度异常。");
        }
    }

    private static IEnumerable<Part> Walk(string root, string folder, int depth)
    {
        if (depth > 24) throw new InvalidDataException("光影目录层级过深。");
        foreach (var path in Directory.EnumerateFileSystemEntries(folder))
        {
            var name = Path.GetRelativePath(root, path).Replace('\\', '/');
            var safe = PackIo.At(root, name);
            if (Directory.Exists(safe))
            {
                yield return new(name + "/", 0, () => Stream.Null);
                foreach (var item in Walk(root, safe, depth + 1)) yield return item;
            }
            else yield return new(name, new FileInfo(safe).Length, () => File.OpenRead(PackIo.At(root, name)));
        }
    }

    private static IEnumerable<Part> Items(string path)
    {
        if (Directory.Exists(path))
        {
            foreach (var item in Walk(path, path, 0)) yield return item;
            yield break;
        }
        using var zip = ArchiveReader.Open(path);
        foreach (var entry in zip.Entries)
        {
            int type = (entry.ExternalAttributes >> 16) & 0xf000;
            if (type is not (0 or 0x8000 or 0x4000) || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("光影 ZIP 包含链接或特殊文件。");
            if (entry.Length > (1 << 20) && entry.Length / Math.Max(entry.CompressedLength, 1) > 250)
                throw new InvalidDataException("光影压缩比异常。");
            yield return new(entry.FullName, entry.Length, entry.Open);
        }
    }

    internal static IEnumerable<Part> Read(string path)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long remaining = 512L << 20;
        foreach (var part in Items(path))
        {
            var name = part.Folder ? part.Name[..^1] : part.Name;
            if (name.Contains('\\') || PackIo.Relative(name) != name || !names.Add(name))
                throw new InvalidDataException("光影条目重复或路径不安全。");
            if (names.Count > 50000 || part.Size < 0 || part.Size > (128L << 20) ||
                (remaining -= part.Size) < 0 || (part.Folder && part.Size != 0))
                throw new InvalidDataException("光影文件数量或解压体积超限。");
            yield return part;
        }
    }

    internal static string DirectoryHash(string path)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var part in Read(path).OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(part.Name + "\0"));
            if (part.Folder) continue;
            using var input = part.Open();
            if (input.Length != part.Size) throw new IOException("光影目录已变更。");
            hash.AppendData(SHA256.HashData(input));
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    internal static void Write(string source, Stream output, Dictionary<string, string> labels, string targetLocale = "zh_cn")
    {
        var langRelPath = $"lang/{targetLocale}.lang";
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, true, Encoding.UTF8);
        var buffer = new byte[81920];
        string? root = null;
        bool directory = false;
        foreach (var part in Read(source))
        {
            var segments = part.Name.Split('/');
            var index = Array.IndexOf(segments, "shaders");
            if (index >= 0 && index < segments.Length - 1)
            {
                var prefix = string.Join('/', segments.Take(index + 1)) + "/";
                root ??= prefix;
                if (root != prefix) throw new InvalidDataException("发现多个 shaders 根目录，未生成副本。");
                var relative = part.Name[root.Length..];
                if (relative.Equals(langRelPath, StringComparison.OrdinalIgnoreCase)) continue;
                if (relative.Equals("lang", StringComparison.OrdinalIgnoreCase) ||
                    (relative.StartsWith("lang/", StringComparison.OrdinalIgnoreCase) &&
                     !relative.StartsWith("lang/", StringComparison.Ordinal)))
                    throw new InvalidDataException("光影 lang 路径冲突。");
                if (relative == "lang/") directory = true;
            }
            var entry = zip.CreateEntry(part.Name);
            if (!part.Folder)
            {
                using var stream = entry.Open();
                part.CopyTo(stream, buffer);
            }
        }
        if (root == null) throw new InvalidDataException("未找到 shaders 根目录。");
        if (!directory) zip.CreateEntry(root + "lang/");
        var bytes = ShaderPropertiesText.Language(labels);
        if (bytes.Length > (4 << 20)) throw new InvalidDataException("光影语言表过大。");
        using var lang = zip.CreateEntry(root + langRelPath).Open();
        lang.Write(bytes);
    }
}

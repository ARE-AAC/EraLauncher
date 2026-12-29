using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace EraLauncher.Core;

// Files controlled by the launcher always live beside, never inside, user archives.
internal static class LocalFiles
{
    public static string Child(string parent, string leaf)
    {
        if (string.IsNullOrWhiteSpace(leaf) || leaf.Length > 255 ||
            leaf.EndsWith('.') || leaf.EndsWith(' ') || leaf.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            leaf.IndexOfAny(['/', '\\', ':']) >= 0 || leaf.Any(char.IsControl))
            throw new ArgumentException("资源名必须是实例内的单个文件名。");
        var path = Path.Combine(parent, leaf);
        if ((File.Exists(path) || Directory.Exists(path)) &&
            File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("请使用实例内的真实目录或文件，而非链接。");
        return path;
    }

    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    public static string Read(string path, int limit = 4 << 20)
    {
        if (!File.Exists(path)) return "";
        if (new FileInfo(path).Length > limit) throw new InvalidDataException("文件过大：" + Path.GetFileName(path));
        return File.ReadAllText(path, new UTF8Encoding(false, true));
    }

    public static string Read(ZipArchiveEntry entry, int limit)
        => Encoding.UTF8.GetString(ReadBytes(entry, limit)).TrimStart('\uFEFF');

    public static byte[] ReadBytes(ZipArchiveEntry entry, int limit)
    {
        if (entry.Length > limit) throw new InvalidDataException("压缩条目过大：" + entry.Name);
        using var input = entry.Open();
        var bytes = new byte[(int)entry.Length];
        input.ReadExactly(bytes);
        if (input.ReadByte() != -1) throw new InvalidDataException("压缩条目长度异常。");
        return bytes;
    }

    public static void Replace(string path, Action<Stream> write, bool overwrite = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write))
            {
                write(output);
                output.Flush(true);
            }
            File.Move(tmp, path, overwrite);
        }
        finally { File.Delete(tmp); }
    }

    public static void Write(string path, string text) => Replace(path, stream => stream.Write(Encoding.UTF8.GetBytes(text)));
}

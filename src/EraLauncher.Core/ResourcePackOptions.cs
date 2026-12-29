using System.Text;
using System.Text.Json;

namespace EraLauncher.Core;

/// <summary>All launcher-owned packs share one writer and one options read/modify/write boundary.</summary>
internal sealed class ResourcePackOptions
{
    internal static readonly object Gate = new();
    private const string Prefix = "resourcePacks:";
    private readonly string _path;
    private readonly string _before;
    private readonly string _after;

    internal ResourcePackOptions(string path, string entry, bool mount)
    {
        _path = path;
        _before = Read();
        _after = Edit(_before, entry, mount);
        if (_after != _before && File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
            throw new IOException("options.txt 为只读，未修改资源包。");
    }

    private string Read()
    {
        if (!File.Exists(_path)) return "";
        using var stream = File.OpenRead(_path);
        if (stream.Length > 4 << 20) throw new InvalidDataException("options.txt 过大。");
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        // A strict decoder keeps the original BOM as a character; LocalFiles.Write emits it exactly once.
        return new UTF8Encoding(false, true).GetString(bytes);
    }

    internal static string Edit(string raw, string entry, bool mount)
    {
        int start = raw.StartsWith('\uFEFF') ? 1 : 0;
        int row = -1, end = -1;
        for (int i = start; i < raw.Length;)
        {
            int next = raw.IndexOfAny(['\n', '\r'], i);
            if (next < 0) next = raw.Length;
            if (raw.AsSpan(i, next - i).StartsWith(Prefix, StringComparison.Ordinal))
            {
                if (row >= 0) throw new InvalidDataException("options.txt 有多个资源包列表，未修改。");
                row = i + Prefix.Length;
                end = next;
            }
            i = next + 1;
        }
        var packs = row < 0 ? new List<string>() : JsonSerializer.Deserialize<List<string>>(raw[row..end])
            ?? throw new InvalidDataException("资源包列表为空值。");
        if (packs.Any(string.IsNullOrWhiteSpace)) throw new InvalidDataException("资源包名称无效。");
        if (packs.RemoveAll(p => p == entry) == 0 && !mount) return raw;
        if (packs.Count == 0) packs.Add("vanilla");
        if (mount) packs.Add(entry);
        var json = JsonSerializer.Serialize(packs);
        if (row >= 0) return raw[..row] + json + raw[end..];
        var newline = raw.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        if (raw.Length == start) return raw + Prefix + json;
        return raw.EndsWith('\n') || raw.EndsWith('\r')
            ? raw + Prefix + json + newline : raw + newline + Prefix + json;
    }

    internal void Apply()
    {
        if (Read() != _before) throw new IOException("游戏设置已变动，请重新挂载。");
        if (_before != _after) LocalFiles.Write(_path, _after);
    }

    internal void Publish(string output, Action<Stream> write)
    {
        bool wasPresent = File.Exists(_path);
        bool changed = false;
        try
        {
            LocalFiles.Replace(output, stream =>
            {
                write(stream);
                Apply();
                changed = _after != _before;
            }, overwrite: File.Exists(output));
        }
        catch
        {
            // Do not undo another program's edit following a failed zip rename.
            if (changed && Read() == _after)
            {
                if (_before.Length == 0 && !wasPresent) File.Delete(_path);
                else LocalFiles.Write(_path, _before);
            }
            throw;
        }
    }
}

using System.Buffers.Binary;
using System.IO.Compression;

namespace EraLauncher.Core.Maps;

// Read only the NBT structure, not arbitrary strings/arrays into managed objects.
// A Java Edition level.dat must contain a named Data compound in its root compound.
internal static class WorldMetadata
{
    internal static void Validate(string path)
    {
        using var file = File.OpenRead(path);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var data = new MemoryStream();
        var buffer = new byte[65536];
        while (gzip.Read(buffer) is int n && n > 0)
        {
            if (data.Length + n > 32 << 20) throw new InvalidDataException("level.dat 解压超限。");
            data.Write(buffer, 0, n);
        }
        var reader = new NbtReader(data.GetBuffer().AsSpan(0, (int)data.Length));
        reader.ReadRoot();
    }

    private ref struct NbtReader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> _remaining = bytes;
        private int _budget = 1_000_000;

        private ReadOnlySpan<byte> Take(long count)
        {
            if (count < 0 || count > _remaining.Length) throw new InvalidDataException("level.dat 长度无效。");
            var value = _remaining[..(int)count];
            _remaining = _remaining[(int)count..];
            return value;
        }

        private int Count() => BinaryPrimitives.ReadInt32BigEndian(Take(4));
        private ReadOnlySpan<byte> Text() => Take(BinaryPrimitives.ReadUInt16BigEndian(Take(2)));

        internal void ReadRoot()
        {
            if (Take(1)[0] != 10) throw new InvalidDataException("level.dat 缺少根节点。");
            Text();
            if (!Compound(0) || !_remaining.IsEmpty) throw new InvalidDataException("level.dat 缺少有效世界数据。");
        }

        private bool Compound(int depth)
        {
            bool found = false;
            while (true)
            {
                byte tag = Take(1)[0];
                if (tag == 0) return found;
                var name = Text();
                if (tag == 10 && name.SequenceEqual("Data"u8)) found = true;
                Skip(tag, depth + 1);
            }
        }

        private void Skip(byte tag, int depth)
        {
            if (depth > 64 || --_budget < 0) throw new InvalidDataException("NBT 结构过于复杂。");
            switch (tag)
            {
                case 1: Take(1); break;
                case 2: Take(2); break;
                case 3 or 5: Take(4); break;
                case 4 or 6: Take(8); break;
                case 7: Take(Count()); break;
                case 8: Text(); break;
                case 9:
                    byte kind = Take(1)[0];
                    int count = Count();
                    if (count < 0 || count > _budget) throw new InvalidDataException("无效的 NBT 列表。");
                    for (int i = 0; i < count; i++) Skip(kind, depth + 1);
                    break;
                case 10: Compound(depth); break;
                case 11: Take(4L * Count()); break;
                case 12: Take(8L * Count()); break;
                default: throw new InvalidDataException("未知的 NBT 类型。");
            }
        }
    }
}

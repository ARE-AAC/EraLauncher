using System.Globalization;
using System.Text;

namespace EraLauncher.Core.Shaders;

// Java Properties.load(Reader), not the JSON syntax used by ordinary resource packs.
internal static class ShaderPropertiesText
{
    private static bool Space(char c) => c is ' ' or '\t' or '\f';

    internal static Dictionary<string, string> Parse(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            line = line.TrimStart(' ', '\t', '\f');
            if (line.Length == 0 || line[0] is '#' or '!') continue;
            var logical = new StringBuilder();
            while ((line.Length - line.TrimEnd('\\').Length) % 2 != 0)
            {
                logical.Append(line.AsSpan(0, line.Length - 1));
                line = reader.ReadLine()?.TrimStart(' ', '\t', '\f') ?? "";
            }
            line = logical.Append(line).ToString();
            int i = 0;
            while (i < line.Length && !Space(line[i]) && line[i] is not ('=' or ':'))
            {
                if (line[i] == '\\' && i + 1 < line.Length) i++;
                i++;
            }
            var key = Decode(line[..i]);
            while (i < line.Length && Space(line[i])) i++;
            if (i < line.Length && line[i] is '=' or ':') i++;
            while (i < line.Length && Space(line[i])) i++;
            result[key] = Decode(line[i..]);
        }
        return result;
    }

    private static string Decode(string s)
    {
        if (!s.Contains('\\')) return s;
        var output = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] != '\\') { output.Append(s[i]); continue; }
            if (++i == s.Length) break;
            if (s[i] == 'u')
            {
                if (i + 4 >= s.Length || !ushort.TryParse(s.AsSpan(i + 1, 4),
                    NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
                    throw new InvalidDataException("光影属性中的 Unicode 转义无效。");
                output.Append((char)code);
                i += 4;
            }
            else output.Append(s[i] switch { 't' => '\t', 'n' => '\n', 'r' => '\r', 'f' => '\f', _ => s[i] });
        }
        return output.ToString();
    }

    internal static string Escape(string s, bool key = false, bool ascii = false)
    {
        var output = new StringBuilder();
        foreach (var ch in s)
        {
            if (ascii && ch > 127) output.Append(CultureInfo.InvariantCulture, $"\\u{(int)ch:X4}");
            else if (ch == ' ' && (key || output.Length == 0)) output.Append("\\ ");
            else if (ch == '\\' || (key && ch is '=' or ':' or '!' or '#')) output.Append('\\').Append(ch);
            else if (ch == '\n') output.Append("\\n");
            else if (ch == '\r') output.Append("\\r");
            else if (ch == '\t') output.Append("\\t");
            else if (ch == '\f') output.Append("\\f");
            else output.Append(ch);
        }
        return output.ToString();
    }

    internal static byte[] Language(Dictionary<string, string> labels)
    {
        var body = new StringBuilder("# Era Launcher - zh_cn\n");
        foreach (var (key, value) in labels)
            body.Append(Escape(key, key: true)).Append('=').Append(Escape(value)).Append('\n');
        return new UTF8Encoding(false, true).GetBytes(body.ToString());
    }
}

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace EraLauncher.Core.Shaders;

public record ShaderOption(string Key, string DefaultValue, string Kind, string[] Values, string Impact);
public record ShaderScreen(string Name, int Columns, string[] Items);
public record ShaderPack(string Name, string Hash, ShaderOption[] Options, ShaderScreen[] Screens,
    Dictionary<string, Dictionary<string, string>> Profiles, Dictionary<string, string> English,
    Dictionary<string, string> Chinese, string? Warning);

public sealed class ShaderPackParser
{
    private const int MaxSource = 4 << 20;
    private static readonly Regex Source = new(@"(?:^|/)shaders/(.+\.(?:glsl|[fvcg]sh)|shaders\.properties|lang/(?:zh_cn|en_us)\.lang)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex Define = new(
        @"^\s*(?:(?<off>//)\s*)?#\s*define\s+(?<key>[A-Za-z_]\w*)(?:\s+(?<val>[-+.\w]+))?\s*(?://(?<note>.*))?$",
        RegexOptions.NonBacktracking);
    private static readonly Regex Constant = new(
        @"^\s*const\s+(?<type>bool|int|float)\s+(?<key>[A-Za-z_]\w*)\s*=\s*(?<val>[-+.\w]+)\s*;\s*(?://(?<note>.*))?$",
        RegexOptions.NonBacktracking);

    public static string[] List(string gameDir)
    {
        var folder = LocalFiles.Child(gameDir, "shaderpacks");
        if (!Directory.Exists(folder)) return [];
        return Directory.EnumerateFileSystemEntries(folder)
            .Where(p => Directory.Exists(p) || p.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            .Where(p => !File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint))
            .Select(p => Path.GetFileName(p)!).Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static string Resolve(string gameDir, string name)
    {
        var path = LocalFiles.Child(LocalFiles.Child(gameDir, "shaderpacks"), name);
        if (!Directory.Exists(path) && !(File.Exists(path) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
            throw new FileNotFoundException("未找到所选光影包。");
        return path;
    }

    private static IEnumerable<(string Key, string Text)> Sources(string path)
    {
        long remaining = 64 << 20;
        int count = 0;
        string? Select(string file, long length)
        {
            if (++count > 50000) throw new InvalidDataException("光影文件过多。");
            var match = Source.Match(file.Replace('\\', '/'));
            if (!match.Success) return null;
            if (length > MaxSource || (remaining -= length) < 0) throw new InvalidDataException("光影源码过大。");
            return match.Groups[1].Value.ToLowerInvariant();
        }
        if (Directory.Exists(path))
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 24,
                AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
            foreach (var file in Directory.EnumerateFiles(path, "*", options).Order(StringComparer.Ordinal))
                if (Select(Path.GetRelativePath(path, file), new FileInfo(file).Length) is { } key)
                    yield return (key, LocalFiles.Read(file));
        }
        else
        {
            using var zip = ZipFile.OpenRead(path);
            foreach (var e in zip.Entries)
                if (Select(e.FullName, e.Length) is { } key)
                    yield return (key, LocalFiles.Read(e, MaxSource));
        }
    }

    internal static string Clean(string value) => Regex.Replace(value, @"§[0-9a-fk-orx]", "", RegexOptions.IgnoreCase).Trim();
    internal static string[] Words(string value) => value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    internal static Dictionary<string, string> Properties(string text)
    {
        var result = new Dictionary<string, string>();
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            line = line.TrimStart();
            if (line.Length == 0 || line[0] is '#' or '!') continue;
            var logical = new StringBuilder();
            while ((line.Length - line.TrimEnd('\\').Length) % 2 == 1 && reader.ReadLine() is { } next)
            {
                logical.Append(line.AsSpan(0, line.Length - 1));
                line = next.TrimStart();
            }
            line = logical.Append(line).ToString();
            var split = line.IndexOfAny(['=', ':', ' ', '\t']);
            if (split <= 0) continue;
            var value = line[split..].Trim();
            if (value.StartsWith('=') || value.StartsWith(':')) value = value[1..].TrimStart();
            result[line[..split]] = Regex.Replace(value, @"\\u([a-fA-F0-9]{4})",
                m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
        }
        return result;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1822", Justification = "Preserve the existing public API for callers.")]
    public ShaderPack Parse(string gameDir, string name)
    {
        var path = Resolve(gameDir, name);
        var en = new Dictionary<string, string>();
        var zh = new Dictionary<string, string>();
        var props = new Dictionary<string, string>();
        var options = new Dictionary<string, ShaderOption>();
        var screens = new List<ShaderScreen>();
        var profiles = new Dictionary<string, Dictionary<string, string>>();
        string hash = "";
        var warnings = new HashSet<string>();
        try
        {
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            if (File.Exists(path))
            {
                using var input = File.OpenRead(path);
                hash = Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
            }
            foreach (var (file, text) in Sources(path))
            {
                if (hash.Length == 0)
                    digest.AppendData(Encoding.UTF8.GetBytes(file + "\0" + LocalFiles.Hash(text)));
                if (file == "shaders.properties") props = Properties(text);
                else if (file.StartsWith("lang/", StringComparison.Ordinal))
                {
                    var lang = file.EndsWith("zh_cn.lang", StringComparison.Ordinal) ? zh : en;
                    foreach (var (k, v) in Properties(text))
                        if (Clean(v) is { Length: > 0 } label) lang[k] = label;
                }
                else
                {
                    using var reader = new StringReader(text);
                    while (reader.ReadLine() is { Length: var len } line)
                    {
                        if (len > 16384 || len < 7) continue;
                        var m = Define.Match(line);
                        if (!m.Success) m = Constant.Match(line);
                        if (!m.Success) continue;
                        string key = m.Groups["key"].Value, val = m.Groups["val"].Value;
                        var isBool = val.Length == 0 || m.Groups["type"].Value == "bool" || val is "true" or "false";
                        if (m.Groups["off"].Success && val.Length > 0) continue;
                        if (val.Length == 0) val = m.Groups["off"].Success ? "false" : "true";
                        var note = Regex.Match(m.Groups["note"].Value, @"\[([^\[\]]+)\]", RegexOptions.NonBacktracking);
                        var choices = isBool ? ["false", "true"] : Words(note.Groups[1].Value)
                            .Where(v => Regex.IsMatch(v, @"^[-+.\w]+$")).Distinct().ToArray();
                        if (!isBool && choices.Length == 0) continue; // internal constants are not settings
                        if (!choices.Contains(val)) choices = [val, .. choices];
                        options.TryAdd(key, new(key, val, isBool ? "toggle" : "enum", choices, Impact(key)));
                        if (options.Count > 12000) throw new InvalidDataException("光影参数过多。");
                    }
                }
            }
            if (hash.Length == 0) hash = Convert.ToHexString(digest.GetHashAndReset()).ToLowerInvariant();
            var sliders = Words(props.GetValueOrDefault("sliders", "")).ToHashSet();
            foreach (var key in sliders)
                if (options.TryGetValue(key, out var opt) && opt.Kind != "toggle")
                    options[key] = opt with { Kind = "slider" };

            props.TryAdd("screen", "*");
            var menu = props.Keys.Where(k => k == "screen" || k.StartsWith("screen.", StringComparison.Ordinal) && !k.EndsWith(".columns", StringComparison.Ordinal))
                .OrderBy(k => k != "screen").ToArray();
            foreach (var k in menu)
            {
                int columns = int.TryParse(props.GetValueOrDefault(k + ".columns"), out var n) ? Math.Clamp(n, 1, 8) : 2;
                screens.Add(new(k == "screen" ? "" : k[7..], columns, Words(props[k])));
            }
            var visiting = new HashSet<string>();
            Dictionary<string, string> Expand(string id)
            {
                if (profiles.TryGetValue(id, out var resolved)) return resolved;
                if (visiting.Count >= 64 || !visiting.Add(id) || !props.TryGetValue("profile." + id, out var raw))
                    throw new InvalidDataException("预设继承缺失或循环：" + id);
                var values = new Dictionary<string, string>();
                foreach (string token in Words(raw))
                {
                    if (token.StartsWith("profile.", StringComparison.Ordinal))
                    {
                        foreach (var kv in Expand(token[8..])) values[kv.Key] = kv.Value;
                        continue;
                    }
                    var parts = token.TrimStart('!').Split([':', '='], 2);
                    var value = parts.Length == 2 ? parts[1] : token.StartsWith('!') ? "false" : "true";
                    if (options.TryGetValue(parts[0], out var o) && o.Values.Contains(value)) values[o.Key] = value;
                }
                visiting.Remove(id);
                return profiles[id] = values;
            }
            foreach (var k in props.Keys.Where(k => k.StartsWith("profile.", StringComparison.Ordinal)))
            {
                try { Expand(k[8..]); }
                catch (InvalidDataException ex) { visiting.Clear(); warnings.Add(ex.Message); }
            }
            if (options.Count == 0) warnings.Add("未发现标准光影选项，可查看已有键值。");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException or ArgumentException)
        {
            warnings.Add("光影包可能已加密、损坏或不符合规范，仅显示已有键值：" + ex.Message);
            options.Clear();
            profiles.Clear();
        }
        return new(name, hash, options.Values.ToArray(), screens.ToArray(), profiles, en, zh,
            warnings.Count > 0 ? string.Join("；", warnings.Take(4)) : null);
    }

    private static string Impact(string key)
    {
        var id = key.Replace("_", "").ToLowerInvariant();
        if (Regex.IsMatch(id, "shadowmapresolution|shadowdistance|pathtrac|raytrac|volumetriccloud|cloudquality|globalillumination"))
            return "高";
        return Regex.IsMatch(id, "pbr|bloom|fog|reflection|occlusion|ssao|shadow|cloud") ? "中" : "低";
    }
}

using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using EraLauncher.Core.Instances;

namespace EraLauncher.Core.Localization;

public record ModLanguage(string FileName, string Domain, int Total, int Missing, string? Warning = null);
internal record LanguageSource(ModLanguage Status, Dictionary<string, string> Missing, string[] Native);

public static class NonDestructiveResourcePackWriter
{
    public const string Name = "EraAutoChinese.zip";
    private const string Item = "file/" + Name;
    private static readonly object Gate = new();
    private static readonly Regex Lang = new(@"^assets/([a-z0-9_.-]+)/lang/(en_us|zh_cn)\.json$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static Dictionary<string, string> Strings(string json)
    {
        using var doc = JsonDocument.Parse(json, new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var values = new Dictionary<string, string>();
        if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("语言表不是 JSON 对象。");
        foreach (var kv in doc.RootElement.EnumerateObject())
            if (kv.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(kv.Value.GetString()))
                values[kv.Name] = kv.Value.GetString()!;
        return values;
    }

    private static Dictionary<string, Dictionary<string, string>> ReadLanguages(string path, string locale)
    {
        using var zip = ZipFile.OpenRead(path);
        var result = new Dictionary<string, Dictionary<string, string>>();
        long remaining = 32 << 20;
        foreach (var entry in zip.Entries)
        {
            var match = Lang.Match(entry.FullName.Replace('\\', '/'));
            if (!match.Success || !match.Groups[2].Value.Equals(locale, StringComparison.OrdinalIgnoreCase)) continue;
            var domain = match.Groups[1].Value.ToLowerInvariant();
            if (domain is "." or "..") continue;
            if ((remaining -= entry.Length) < 0) throw new InvalidDataException("语言表过大。");
            result[domain] = Strings(LocalFiles.Read(entry, 8 << 20));
        }
        return result;
    }

    internal static IEnumerable<LanguageSource> Sources(string game, string? name, CancellationToken ct)
    {
        var folder = LocalFiles.Child(game, "mods");
        if (name != null && !name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("请选择已安装的 Mod JAR。");
        if (!Directory.Exists(folder) && name == null) yield break;
        IEnumerable<string> files = name == null
            ? Directory.EnumerateFiles(folder, "*.jar").Select(p => Path.GetFileName(p)!).Order(StringComparer.Ordinal)
            : [name];
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            var sources = new List<LanguageSource>();
            try
            {
                var path = LocalFiles.Child(folder, file);
                var en = ReadLanguages(path, "en_us");
                var zh = ReadLanguages(path, "zh_cn");
                foreach (var (domain, values) in en)
                {
                    var native = zh.GetValueOrDefault(domain) ?? [];
                    var missing = values.Where(x => !native.ContainsKey(x.Key)).ToDictionary();
                    sources.Add(new(new(file, domain, values.Count, missing.Count), missing, native.Keys.ToArray()));
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or NotSupportedException)
            {
                sources.Add(new(new(file, "", 0, 0, ex.Message), [], []));
            }
            foreach (var source in sources) yield return source;
        }
    }

    public static ModLanguage[] Scan(string game, CancellationToken ct = default)
        => Sources(game, null, ct).Select(x => x.Status).ToArray();

    public static int Format(string version)
    {
        if (!Version.TryParse(version, out var v)) throw new InvalidDataException("未知 MC 版本：" + version);
        return (v.Major, v.Minor, Math.Max(0, v.Build)) switch
        {
            (1, 13 or 14, _) => 4, (1, 15, _) or (1, 16, <= 1) => 5,
            (1, 16, _) => 6, (1, 17, _) => 7, (1, 18, _) => 8,
            (1, 19, <= 2) => 9, (1, 19, 3) => 12, (1, 19, _) => 13,
            (1, 20, <= 1) => 15, (1, 20, 2) => 18, (1, 20, <= 4) => 22, (1, 20, _) => 32,
            (1, 21, <= 1) => 34, (1, 21, <= 3) => 42, (1, 21, 4) => 46, (1, 21, 5) => 55,
            (1, 21, 6) => 63, (1, 21, <= 8) => 64, (1, 21, <= 10) => 69, (1, 21, 11) => 75,
            (26, 1, _) => 84, (26, 2, _) => 88, (26, 3, _) => 97,
            _ => throw new InvalidDataException("尚无此版本的 JSON 资源包格式：" + version)
        };
    }

    private static string Mount(string raw)
    {
        const string prefix = "resourcePacks:";
        var nl = raw.Contains("\r\n") ? "\r\n" : "\n";
        var lines = raw.Replace("\r\n", "\n").Split('\n').ToList();
        int row = lines.FindIndex(l => l.StartsWith(prefix, StringComparison.Ordinal));
        if (lines.Count(l => l.StartsWith(prefix, StringComparison.Ordinal)) > 1)
            throw new InvalidDataException("options.txt 含多个资源包列表，未修改。");
        var packs = row < 0 ? [] : JsonSerializer.Deserialize<List<string>>(lines[row][prefix.Length..])
            ?? throw new InvalidDataException("现有资源包列表无效。");
        packs.RemoveAll(p => p == Item);
        packs.Add(Item);
        var setting = prefix + JsonSerializer.Serialize(packs);
        if (row >= 0) lines[row] = setting;
        else lines.Insert(lines[^1] == "" ? lines.Count - 1 : lines.Count, setting);
        return string.Join(nl, lines);
    }

    public static string? Write(EraInstance instance, Dictionary<string, Dictionary<string, string>> translations,
        Dictionary<string, HashSet<string>>? native = null)
    {
        lock (Gate)
        {
            var folder = LocalFiles.Child(instance.GameDir, "resourcepacks");
            var output = LocalFiles.Child(folder, Name);
            var options = LocalFiles.Child(instance.GameDir, "options.txt");
            if (File.Exists(output))
            {
                using var existing = ZipFile.OpenRead(output);
                if (existing.GetEntry("credits.json") is not { } credit ||
                    !LocalFiles.Read(credit, 65536).Contains(CommunityCatalog.Repo, StringComparison.Ordinal))
                    throw new InvalidDataException("检测到非纪元生成的同名资源包，请先备份并移走。");
            }
            var all = File.Exists(output) ? ReadLanguages(output, "zh_cn") : [];
            foreach (var (domain, entries) in translations)
            {
                if (domain is "." or ".." || !Regex.IsMatch(domain, @"\A[a-z0-9_.-]+\z"))
                    throw new InvalidDataException("无效的 Mod 命名空间。");
                if (!all.TryGetValue(domain, out var d)) all[domain] = d = [];
                foreach (var kv in entries) d[kv.Key] = kv.Value;
            }
            foreach (var (domain, keys) in native ?? [])
                if (all.TryGetValue(domain, out var current))
                    foreach (var key in keys) current.Remove(key);
            if (all.Values.All(x => x.Count == 0) && !File.Exists(output)) return null;
            var before = LocalFiles.Read(options);
            var mounted = Mount(before); // validate before touching either file
            var format = Format(instance.McVersion);
            const string description = "纪元 · 本地简体中文补全";
            object meta = format >= 65 ? new { min_format = format, max_format = format, description }
                : new { pack_format = format, description };
            LocalFiles.Replace(output, stream =>
            {
                using var zip = new ZipArchive(stream, ZipArchiveMode.Create, true);
                void Put(string key, object value)
                {
                    var entry = zip.CreateEntry(key);
                    entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    using var writer = entry.Open();
                    JsonSerializer.Serialize(writer, value);
                }
                Put("pack.mcmeta", new { pack = meta });
                Put("credits.json", new { notice = CommunityCatalog.Credit, source = CommunityCatalog.Repo,
                    license = "https://creativecommons.org/licenses/by-nc-sa/4.0/", changes = "按键筛选、合并，缺失项由本地词典或模型补齐" });
                foreach (var kv in all.OrderBy(x => x.Key))
                    Put($"assets/{kv.Key}/lang/zh_cn.json", kv.Value);
            });
            if (before != mounted)
            {
                if (LocalFiles.Read(options) != before) throw new IOException("游戏设置已变动，请重新挂载。");
                LocalFiles.Write(options, mounted);
            }
            return output;
        }
    }
}

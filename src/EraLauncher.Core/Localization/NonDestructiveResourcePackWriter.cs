using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using EraLauncher.Core.Instances;

namespace EraLauncher.Core.Localization;

public record ModLanguage(string FileName, string Domain, int Total, int Missing, string? Warning = null, string Kind = "mod");
internal record LanguageSource(ModLanguage Status, Dictionary<string, string> Missing, string[] Native);

public static class NonDestructiveResourcePackWriter
{
    public const string Name = "EraAutoChinese.zip";
    private static readonly object Gate = new();
    private static readonly Regex Lang = new(@"^assets/([a-z0-9_.-]+)/lang/([a-z0-9_]+)\.json$",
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

    private static Dictionary<string, Dictionary<string, string>> ReadZipLanguages(string path, string locale)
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

    private static Dictionary<string, Dictionary<string, string>> ReadDirLanguages(string dir, string locale)
    {
        var result = new Dictionary<string, Dictionary<string, string>>();
        var assetsDir = Path.Combine(dir, "assets");
        if (!Directory.Exists(assetsDir)) return result;
        foreach (var nsDir in Directory.EnumerateDirectories(assetsDir))
        {
            var domain = Path.GetFileName(nsDir).ToLowerInvariant();
            if (domain is "." or ".." || !Regex.IsMatch(domain, @"\A[a-z0-9_.-]+\z")) continue;
            var langDir = Path.Combine(nsDir, "lang");
            if (!Directory.Exists(langDir)) continue;
            var file = Directory.EnumerateFiles(langDir, "*.json")
                .FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(locale, StringComparison.OrdinalIgnoreCase));
            if (file == null) continue;
            var raw = LocalFiles.Read(file, 8 << 20);
            if (!string.IsNullOrWhiteSpace(raw)) result[domain] = Strings(raw);
        }
        return result;
    }

    private static Dictionary<string, Dictionary<string, string>> ReadLanguages(string path, string locale)
        => Directory.Exists(path) ? ReadDirLanguages(path, locale) : ReadZipLanguages(path, locale);

    private static List<LanguageSource> InspectArchive(string path, string fileName, string kind, TranslationTarget target)
    {
        var sources = new List<LanguageSource>();
        try
        {
            var primary = ReadLanguages(path, target.SourceLocale);
            var fallback = ReadLanguages(path, target.FallbackSourceLocale);
            var existing = ReadLanguages(path, target.Code);

            var domains = primary.Keys.Concat(fallback.Keys).Concat(existing.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
            foreach (var domain in domains)
            {
                var srcMap = new Dictionary<string, string>();
                if (fallback.TryGetValue(domain, out var fb))
                    foreach (var kv in fb) srcMap[kv.Key] = kv.Value;
                if (primary.TryGetValue(domain, out var pr))
                    foreach (var kv in pr) srcMap[kv.Key] = kv.Value;

                var nativeMap = existing.GetValueOrDefault(domain) ?? [];
                if (target.Code == "en_us")
                {
                    foreach (var kv in nativeMap)
                        if (!srcMap.ContainsKey(kv.Key) && target.LooksLikeSourceText(kv.Value))
                            srcMap[kv.Key] = kv.Value;
                }

                if (srcMap.Count == 0) continue;

                var missing = new Dictionary<string, string>();
                var keptNative = new List<string>();
                foreach (var (key, srcText) in srcMap)
                {
                    nativeMap.TryGetValue(key, out var existingVal);
                    if (target.NeedsTranslation(srcText, existingVal))
                    {
                        if (target.LooksLikeSourceText(srcText)) missing[key] = srcText;
                    }
                    else
                    {
                        keptNative.Add(key);
                    }
                }
                sources.Add(new(new(fileName, domain, srcMap.Count, missing.Count, null, kind), missing, keptNative.ToArray()));
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            sources.Add(new(new(fileName, "", 0, 0, ex.Message, kind), [], []));
        }
        return sources;
    }

    internal static IEnumerable<LanguageSource> Sources(string game, string? name, CancellationToken ct,
        string? targetLang = null, bool includeResourcePacks = false)
    {
        var target = TranslationTarget.Resolve(targetLang);
        var modsFolder = LocalFiles.Child(game, "mods");
        if (name != null)
        {
            var isJar = name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase);
            var isZip = name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
            var rpFolder = LocalFiles.Child(game, "resourcepacks");
            var rpCandidate = Path.Combine(rpFolder, name);
            if (!isJar && (isZip || Directory.Exists(rpCandidate)))
            {
                if (TranslationTarget.IsGeneratedPack(name)) yield break;
                foreach (var s in InspectArchive(LocalFiles.Child(rpFolder, name), name, "resourcepack", target))
                    yield return s;
                yield break;
            }
            if (!isJar) throw new ArgumentException("请选择已安装的 Mod JAR 或资源包。");
            foreach (var s in InspectArchive(LocalFiles.Child(modsFolder, name), name, "mod", target))
                yield return s;
            yield break;
        }

        if (Directory.Exists(modsFolder))
        {
            foreach (var file in Directory.EnumerateFiles(modsFolder, "*.jar").Select(Path.GetFileName).Order(StringComparer.Ordinal))
            {
                if (file == null) continue;
                ct.ThrowIfCancellationRequested();
                foreach (var s in InspectArchive(LocalFiles.Child(modsFolder, file), file, "mod", target))
                    yield return s;
            }
        }

        if (includeResourcePacks)
        {
            var rpFolder = LocalFiles.Child(game, "resourcepacks");
            if (Directory.Exists(rpFolder))
            {
                var rpEntries = Directory.EnumerateFiles(rpFolder, "*.zip")
                    .Concat(Directory.EnumerateDirectories(rpFolder))
                    .Select(Path.GetFileName)
                    .Where(n => !string.IsNullOrWhiteSpace(n) && !TranslationTarget.IsGeneratedPack(n!))
                    .Order(StringComparer.Ordinal);
                foreach (var entry in rpEntries)
                {
                    ct.ThrowIfCancellationRequested();
                    foreach (var s in InspectArchive(LocalFiles.Child(rpFolder, entry!), entry!, "resourcepack", target))
                        yield return s;
                }
            }
        }
    }

    public static ModLanguage[] Scan(string game, CancellationToken ct = default)
        => Sources(game, null, ct, "zh_cn", includeResourcePacks: false).Select(x => x.Status).ToArray();

    public static ModLanguage[] Scan(string game, string? targetLang, bool includeResourcePacks = true, CancellationToken ct = default)
        => Sources(game, null, ct, targetLang, includeResourcePacks).Select(x => x.Status).ToArray();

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

    private static string Mount(string raw, string item)
    {
        const string prefix = "resourcePacks:";
        var nl = raw.Contains("\r\n") ? "\r\n" : "\n";
        var lines = raw.Replace("\r\n", "\n").Split('\n').ToList();
        int row = lines.FindIndex(l => l.StartsWith(prefix, StringComparison.Ordinal));
        if (lines.Count(l => l.StartsWith(prefix, StringComparison.Ordinal)) > 1)
            throw new InvalidDataException("options.txt 含多个资源包列表，未修改。");
        var packs = row < 0 ? [] : JsonSerializer.Deserialize<List<string>>(lines[row][prefix.Length..])
            ?? throw new InvalidDataException("现有资源包列表无效。");
        packs.RemoveAll(p => p == item);
        packs.Add(item);
        var setting = prefix + JsonSerializer.Serialize(packs);
        if (row >= 0) lines[row] = setting;
        else lines.Insert(lines[^1] == "" ? lines.Count - 1 : lines.Count, setting);
        return string.Join(nl, lines);
    }

    public static string? Write(EraInstance instance, Dictionary<string, Dictionary<string, string>> translations,
        Dictionary<string, HashSet<string>>? native = null, string? targetLang = null)
    {
        var target = TranslationTarget.Resolve(targetLang);
        var item = "file/" + target.PackName;
        lock (Gate)
        {
            var folder = LocalFiles.Child(instance.GameDir, "resourcepacks");
            var output = LocalFiles.Child(folder, target.PackName);
            var options = LocalFiles.Child(instance.GameDir, "options.txt");
            if (File.Exists(output))
            {
                using var existing = ZipFile.OpenRead(output);
                if (existing.GetEntry("credits.json") is not { } credit ||
                    !LocalFiles.Read(credit, 65536).Contains(CommunityCatalog.Repo, StringComparison.Ordinal))
                    throw new InvalidDataException("检测到非纪元生成的同名资源包，请先备份并移走。");
            }
            var all = File.Exists(output) ? ReadZipLanguages(output, target.Code) : [];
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
            var mounted = Mount(before, item);
            var format = Format(instance.McVersion);
            var description = target.Description;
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
                Put("credits.json", new
                {
                    notice = CommunityCatalog.Credit,
                    source = CommunityCatalog.Repo,
                    license = "https://creativecommons.org/licenses/by-nc-sa/4.0/",
                    target = target.Code,
                    changes = "按键筛选、合并，缺失项由本地词典或模型补齐"
                });
                foreach (var kv in all.OrderBy(x => x.Key))
                    Put($"assets/{kv.Key}/lang/{target.Code}.json", kv.Value);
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

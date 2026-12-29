using EraLauncher.Core.PackUpdates;
using EraLauncher.Core.Localization;
using System.Text.Json;
using System.Text.RegularExpressions;
using EraLauncher.Core.Config;

namespace EraLauncher.Core.Shaders;

public record ShaderInspection(ShaderPack Pack, Dictionary<string, string> Overrides, string Revision,
    string EffectiveName, bool Synced, bool HasCopy, bool InUse, int LanguageKeys);
public record ShaderList(string[] Packs, string Active);


public sealed class ShaderConfigService(AppPaths paths, Action<Action>? whileStopped = null)
{
    private static readonly object Gate = new();
    private static readonly Regex Entry = new(@"^(\s*)([^#!\s=:]+)(\s*[:=]\s*|\s+)(.*)$", RegexOptions.NonBacktracking);
    private static string Iris(string game) => PackIo.At(game, "config/iris.properties");
    private static string Sidecar(string game, string name)
    {
        var path = ShaderPackParser.Resolve(game, name);
        return PackIo.At(Path.GetDirectoryName(path)!, name + ".txt");
    }

    internal static string Selected(string game) =>
        ShaderPackParser.Properties(LocalFiles.Read(Iris(game))).GetValueOrDefault("shaderPack", "");

    internal static void SelectOnly(string game, string name)
    {
        var path = Iris(game);
        Update(path, LocalFiles.Read(path), new() { ["shaderPack"] = name });
    }

    public static string Active(string game)
    {
        var data = ShaderPackParser.Properties(LocalFiles.Read(Iris(game)));
        return data.GetValueOrDefault("enableShaders") == "false" ? "" : data.GetValueOrDefault("shaderPack", "");
    }

    public static string SetActive(string game, string name)
    {
        lock (Gate)
        {
            if (name.Length > 0) ShaderPackParser.Resolve(game, name);
            ShaderPublication.CheckPending(game);
            var path = Iris(game);
            Update(path, LocalFiles.Read(path), new() { ["shaderPack"] = name, ["enableShaders"] = name.Length > 0 ? "true" : "false" });
            return name;
        }
    }

    public string LanguagePath(string hash, string locale = "zh_cn")
    {
        if (!Regex.IsMatch(hash, "^[a-f0-9]{64}$")) throw new InvalidDataException("光影内容哈希无效。");
        var code = TranslationTarget.Resolve(locale).Code;
        return PackIo.At(paths.DataRoot, $"cache/shader-lang/{hash}.{code}.json");
    }

    private T Mutate<T>(Func<T> operation)
    {
        T result = default!;
        void Commit() { lock (Gate) result = operation(); }
        if (!PackIo.Gate.Wait(TimeSpan.FromSeconds(45))) throw new IOException("整合包正在更新，请稍后重试。");
        try
        {
            if (whileStopped == null) Commit();
            else whileStopped(Commit);
        }
        finally { PackIo.Gate.Release(); }
        return result;
    }

    public ShaderList List(string game)
    {
        lock (Gate)
        {
            var packs = ShaderPackParser.List(game);
            var active = Active(game);
            var hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in packs.Where(n => !ShaderPublication.Reserved(n)))
            {
                var copy = new ShaderPublication(paths, game, name);
                if (!copy.Owned) continue;
                hidden.Add(copy.Name);
                if (PackIo.Names.Equals(active, copy.Name)) active = name;
            }
            return new(packs.Where(n => !hidden.Contains(n)).ToArray(), active);
        }
    }

    internal Dictionary<string, string> Cache(ShaderPack pack)
    {
        if (pack.Hash.Length == 0) return [];
        var text = LocalFiles.Read(LanguagePath(pack.Hash), 16 << 20);
        if (text.Length == 0) return [];
        try { return NonDestructiveResourcePackWriter.Strings(text); }
        catch (JsonException) { return []; }
    }

    private static string Revision(string name, string raw) => LocalFiles.Hash(name + "\0" + raw);

    public ShaderInspection Inspect(string game, string name)
    {
        lock (Gate)
        {
            var pack = new ShaderPackParser().Parse(game, name);
            var copy = new ShaderPublication(paths, game, name);
            var cache = Cache(pack);
            // An older preview may have lost inline colors. It can still be displayed in plain
            // text, but only the fully validated Merge result may be sent to the game.
            foreach (var (key, label) in ShaderLabels.Merge(pack, cache))
                pack.Chinese.TryAdd(key, ShaderPackParser.Clean(label));
            foreach (var (key, source) in pack.English)
                if (!pack.Native.ContainsKey(key) && cache.TryGetValue(key, out var old) &&
                    !string.IsNullOrWhiteSpace(old) && !old.Contains('§') && PlaceholderShield.Matches(source, old))
                    pack.Chinese.TryAdd(key, old);
            var active = Active(game);
            bool inUse = copy.Owned && PackIo.Names.Equals(active, copy.Name);
            bool synced = copy.Matches(pack);
            string effective = inUse || (synced && !PackIo.Names.Equals(active, name)) ? copy.Name : name;
            var raw = LocalFiles.Read(Sidecar(game, effective));
            return new(pack, ShaderPackParser.Properties(raw), Revision(effective, raw),
                effective, synced, copy.HasReceipt, inUse, synced ? copy.LanguageKeys : 0);
        }
    }

    public string Activate(string game, string name) => Mutate(() =>
    {
        if (name.Length == 0) return SetActive(game, name);
        var copy = new ShaderPublication(paths, game, name);
        if (!copy.Owned) return SetActive(game, name);
        if (!copy.Matches(new ShaderPackParser().Parse(game, name)))
            throw new InvalidDataException("光影或副本已变更，请重新同步或还原。");
        copy.Activate();
        return name;
    });

    public ShaderInspection Sync(string game, string name) => Mutate(() =>
    {
        var pack = new ShaderPackParser().Parse(game, name);
        new ShaderPublication(paths, game, name).Publish(pack, ShaderLabels.Merge(pack, Cache(pack)), true);
        return Inspect(game, name);
    });

    internal string Publish(string game, ShaderPack initial, Dictionary<string, string> translated,
        List<string> warnings, CancellationToken ct) => Mutate(() =>
    {
        ct.ThrowIfCancellationRequested();
        var pack = new ShaderPackParser().Parse(game, initial.Name);
        if (pack.Invalid || pack.Hash != initial.Hash) throw new IOException("光影包已变化，请重新翻译。");
        var cache = Cache(pack);
        foreach (var (key, value) in translated) cache[key] = value;
        var labels = ShaderLabels.Merge(pack, cache);
        var previewOnly = pack.English.Keys.Count(k => cache.ContainsKey(k) &&
            !labels.ContainsKey(k) && !pack.Native.ContainsKey(k));
        if (previewOnly > 0) warnings.Add($"{previewOnly} 条缓存格式无法可靠还原，游戏中保留原文。");
        var file = LanguagePath(pack.Hash);
        if (labels.Count == 0)
        {
            warnings.Add("没有可安全同步的新译文，原包未改动。");
            return file;
        }
        var copy = new ShaderPublication(paths, game, pack.Name);
        var active = Active(game);
        ct.ThrowIfCancellationRequested();
        copy.Publish(pack, labels, PackIo.Names.Equals(active, pack.Name) || PackIo.Names.Equals(active, copy.Name));
        foreach (var (key, value) in labels) cache[key] = value;
        LocalFiles.Write(file, JsonSerializer.Serialize(cache, EraJson.Exact));
        return file;
    });

    internal string PublishLocale(string game, ShaderPack initial, TranslationTarget target,
        Dictionary<string, string> translated, List<string> warnings, CancellationToken ct) => Mutate(() =>
    {
        ct.ThrowIfCancellationRequested();
        var pack = new ShaderPackParser().Parse(game, initial.Name);
        if (pack.Invalid || pack.Hash != initial.Hash) throw new IOException("光影包已变化，请重新翻译。");
        var file = LanguagePath(pack.Hash, target.Code);
        var existingCache = LocalFiles.Read(file, 16 << 20);
        var cache = string.IsNullOrWhiteSpace(existingCache) ? new Dictionary<string, string>() : NonDestructiveResourcePackWriter.Strings(existingCache);
        foreach (var (k, v) in translated) cache[k] = v;
        if (cache.Count == 0)
        {
            warnings.Add("没有可安全同步的新译文，原包未改动。");
            return file;
        }
        var copy = new ShaderPublication(paths, game, pack.Name, target);
        var active = Active(game);
        ct.ThrowIfCancellationRequested();
        copy.Publish(pack, cache, PackIo.Names.Equals(active, pack.Name) || PackIo.Names.Equals(active, copy.Name));
        LocalFiles.Write(file, JsonSerializer.Serialize(cache, EraJson.Exact));
        return file;
    });

    public ShaderInspection Restore(string game, string name) => Mutate(() =>
    {
        new ShaderPublication(paths, game, name).Restore();
        return Inspect(game, name);
    });

    private static string WritableSettings(string game, ShaderInspection current)
    {
        if (current.HasCopy && !current.Synced)
            throw new InvalidDataException("汉化副本已变化，请先重新同步或还原。");
        ShaderPublication.CheckPending(game);
        return Sidecar(game, current.EffectiveName);
    }

    public ShaderInspection Save(string game, string name, Dictionary<string, string>? changes = null,
        string? profile = null, string? revision = null) => Mutate(() =>
    {
        var current = Inspect(game, name);
        var patch = profile == null ? new Dictionary<string, string>() :
            new(current.Pack.Profiles.GetValueOrDefault(profile) ?? throw new ArgumentException("未知画质预设。"));
        foreach (var (key, val) in changes ?? []) patch[key] = val;
        var allowed = current.Pack.Options.ToDictionary(x => x.Key);
        foreach (var (key, val) in patch)
        {
            if (!allowed.TryGetValue(key, out var opt) || !opt.Values.Contains(val))
                throw new ArgumentException("非法光影选项或值：" + key);
            if (val == opt.DefaultValue) patch[key] = "";
        }
        var path = WritableSettings(game, current);
        var raw = LocalFiles.Read(path);
        CheckRevision(current.EffectiveName, raw, revision ?? current.Revision);
        Update(path, raw, patch);
        return Inspect(game, name);
    });

    public ShaderInspection Reset(string game, string name, string? revision = null) => Mutate(() =>
    {
        var current = Inspect(game, name);
        var path = WritableSettings(game, current);
        CheckRevision(current.EffectiveName, LocalFiles.Read(path), revision ?? current.Revision);
        File.Delete(path);
        return Inspect(game, name);
    });

    private static void CheckRevision(string name, string raw, string? revision)
    {
        if (revision != null && Revision(name, raw) != revision)
            throw new IOException("光影配置已被其他程序修改，请重新读取后再保存。");
    }

    private static void Update(string path, string raw, Dictionary<string, string> patch)
    {
        var lines = new List<string>();
        var newline = raw.Contains("\r\n") ? "\r\n" : "\n";
        using var reader = new StringReader(raw);
        while (reader.ReadLine() is { } line)
        {
            var m = Entry.Match(line);
            bool keep = !m.Success || !patch.ContainsKey(m.Groups[2].Value);
            if (keep) lines.Add(line);
            if (!m.Success) continue;
            while ((line.Length - line.TrimEnd('\\').Length) % 2 != 0)
            {
                if (reader.ReadLine() is not { } continuation)
                    throw new InvalidDataException("光影配置末尾有未完成的续行。");
                line = continuation;
                if (keep) lines.Add(line);
            }
        }
        foreach (var (key, val) in patch)
            if (val.Length != 0 || key == "shaderPack") lines.Add(key + "=" + ShaderPropertiesText.Escape(val, ascii: true));
        LocalFiles.Write(path, lines.Count == 0 ? "" : string.Join(newline, lines) + newline);
    }
}

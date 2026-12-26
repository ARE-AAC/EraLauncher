using System.Text.Json;
using System.Text.RegularExpressions;
using EraLauncher.Core.Config;

namespace EraLauncher.Core.Shaders;

public record ShaderInspection(ShaderPack Pack, Dictionary<string, string> Overrides, string Revision);

public sealed class ShaderConfigService(AppPaths paths)
{
    private static readonly object Gate = new();
    private static readonly Regex Entry = new(@"^(\s*)([^#!\s=:]+)(\s*[:=]\s*|\s+)(.*)$", RegexOptions.NonBacktracking);
    private static string Iris(string game) => LocalFiles.Child(LocalFiles.Child(game, "config"), "iris.properties");
    private static string Sidecar(string game, string name)
    {
        var path = ShaderPackParser.Resolve(game, name);
        return LocalFiles.Child(Path.GetDirectoryName(path)!, name + ".txt");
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
            var path = Iris(game);
            Update(path, LocalFiles.Read(path), new() { ["shaderPack"] = name, ["enableShaders"] = name.Length > 0 ? "true" : "false" });
            return Active(game);
        }
    }

    public string LanguagePath(string hash)
    {
        if (!Regex.IsMatch(hash, "^[a-f0-9]{64}$")) throw new InvalidDataException("光影内容哈希无效。");
        return LocalFiles.Child(LocalFiles.Child(paths.CacheDir, "shader-lang"), hash + ".zh_cn.json");
    }

    public ShaderInspection Inspect(string game, string name)
    {
        var pack = new ShaderPackParser().Parse(game, name);
        if (pack.Hash.Length != 0)
        {
            var cache = LocalFiles.Read(LanguagePath(pack.Hash), 16 << 20);
            if (cache.Length > 0)
            {
                try
                {
                    foreach (var (key, label) in JsonSerializer.Deserialize<Dictionary<string, string>>(cache) ?? [])
                        if (!string.IsNullOrWhiteSpace(label)) pack.Chinese.TryAdd(key, ShaderPackParser.Clean(label));
                }
                catch (JsonException) { pack = pack with { Warning = "本地译文缓存损坏，请重新汉化。" }; }
            }
        }
        var raw = LocalFiles.Read(Sidecar(game, name));
        return new(pack, ShaderPackParser.Properties(raw), LocalFiles.Hash(raw));
    }

    public ShaderInspection Save(string game, string name, Dictionary<string, string>? changes = null,
        string? profile = null, string? revision = null)
    {
        lock (Gate)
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
            var path = Sidecar(game, name);
            var raw = LocalFiles.Read(path);
            CheckRevision(raw, revision ?? current.Revision);
            Update(path, raw, patch);
            return Inspect(game, name);
        }
    }

    public ShaderInspection Reset(string game, string name, string? revision = null)
    {
        lock (Gate)
        {
            var path = Sidecar(game, name);
            CheckRevision(LocalFiles.Read(path), revision);
            File.Delete(path);
            return Inspect(game, name);
        }
    }

    private static void CheckRevision(string raw, string? revision)
    {
        if (revision != null && LocalFiles.Hash(raw) != revision)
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
            if (!m.Success || !patch.ContainsKey(m.Groups[2].Value)) lines.Add(line);
        }
        foreach (var (key, val) in patch)
            if (val.Length != 0 || key == "shaderPack") lines.Add(key + "=" + val);
        LocalFiles.Write(path, lines.Count == 0 ? "" : string.Join(newline, lines) + newline);
    }
}

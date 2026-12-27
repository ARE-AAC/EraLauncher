using System.Text.RegularExpressions;
using EraLauncher.Core.Localization;

namespace EraLauncher.Core.Shaders;

internal static class ShaderLabels
{
    private const string Color = @"§[0-9a-fk-orx]";
    private static readonly Regex Leading = new("^(?:" + Color + ")+", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
    private static readonly Regex Trailing = new("(?:" + Color + @")+\z", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
    private static readonly Regex Badge = new(@"(?:§[0-9a-fk-orx])+\[[*+-]\](?:§r)?",
        RegexOptions.IgnoreCase | RegexOptions.NonBacktracking);
    private static readonly Regex Frame = new(
        @"^(?<left>(?:§.)+-(?:§.)+)(?<text>[^§]+)(?<right>(?:§.)+-(?: (?:§.)+\[-\])?)$",
        RegexOptions.NonBacktracking);
    private static readonly Regex Angle = new(
        @"^(?<number>-?\d+) §r\((?<color>§[0-9a-f])[^§()]+§r\)$", RegexOptions.NonBacktracking);
    private static readonly Dictionary<string, string> Glossary = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Potato"] = "土豆", ["High (Default)"] = "高 (默认)", ["Very Low"] = "极低",
        ["Light Highlight"] = "光源高光", ["PBR Reflections"] = "PBR 反射", ["TAA"] = "时间抗锯齿",
        ["Leaf Shadow Optimisation"] = "树叶阴影优化", ["Water Refraction"] = "水面折射",
        ["Sky Effect Reflection Translucent"] = "半透明表面天空效果反射",
        ["Sky Effect Reflection Opaque"] = "不透明表面天空效果反射",
        ["Low Quality Nether Storm"] = "低质量下界风暴", ["Low Quality Motion Blur"] = "低质量动态模糊",
        ["Low Quality Water Material"] = "低质量水体材质", ["Hand Transparency Fix"] = "手部透明度修复",
        ["HQ Night Nebula"] = "高质量夜空星云", ["Connected Glass Corner Fix"] = "连接玻璃边角修复",
        ["ACT Corner Leak Fix"] = "ACT 边角漏光修复", ["Do More Foliage Waving"] = "更多植被摆动",
        ["Do Nether Vine Waving Outside Nether"] = "下界以外的下界藤蔓摆动",
        ["Entity TAA Noisy Cloud Fix"] = "实体 TAA 云层噪点修复",
        ["Reflection Blur Depth Check"] = "反射模糊深度检测",
        ["ACT Corner Leak Fix For WSR"] = "WSR 的 ACT 边角漏光修复",
        ["Anisotropic Filter On Translucents"] = "半透明表面各向异性过滤",
        ["Shadow Hardware Filtering"] = "硬件阴影过滤", ["Vanilla §e[*]"] = "原版 §e[*]"
    };

    // Only name known generated shader flags. Never infer a stage name from arbitrary prose.
    private static string? Fallback(string key, string source)
    {
        if (Glossary.TryGetValue(Core(source), out var value)) return value;
        if (!key.StartsWith("option.", StringComparison.Ordinal)) return null;
        var clear = Regex.Match(key, @"^option\.colortex(\d{1,2})Clear$");
        if (clear.Success && source == key[7..]) return "清空颜色缓冲 " + clear.Groups[1].Value;
        var stage = Regex.Match(key, @"^option\.(COMPOSITE|DEFERRED)(\d{0,2})$");
        if (stage.Success && source == key[7..])
            return (stage.Groups[1].Value == "COMPOSITE" ? "合成通道" : "延迟渲染通道") + stage.Groups[2].Value;
        return null;
    }

    private static string? RestoreFrame(string source, string label)
    {
        var frame = Frame.Match(source);
        if (frame.Success)
        {
            var end = source.EndsWith("[-]", StringComparison.Ordinal) ? "-[-]" : "-";
            if (label.Length > 1 + end.Length && label.StartsWith('-') && label.EndsWith(end, StringComparison.Ordinal))
                return frame.Groups["left"].Value + label[1..^end.Length] + frame.Groups["right"].Value;
        }
        var angle = Angle.Match(source);
        var start = angle.Groups["number"].Value + " (";
        if (angle.Success && label.StartsWith(start, StringComparison.Ordinal) && label.EndsWith(')'))
            return angle.Groups["number"].Value + " §r(" + angle.Groups["color"].Value + label[start.Length..^1] + "§r)";
        return null;
    }

    // Keep the source key for the cache; formatting for the game comes from the unstripped source.
    internal static Dictionary<string, string> Sources(ShaderPack pack)
    {
        var source = new Dictionary<string, string>(pack.RawEnglish);
        static string Humanize(string key) => Regex.Replace(key.Replace('_', ' '), "([a-z])([A-Z])", "$1 $2");
        foreach (var option in pack.Options) source.TryAdd("option." + option.Key, Humanize(option.Key));
        foreach (var screen in pack.Screens.Where(s => s.Name != "")) source.TryAdd("screen." + screen.Name, Humanize(screen.Name));
        foreach (var id in pack.Profiles.Keys) source.TryAdd("profile." + id, Humanize(id));
        foreach (var key in pack.Native.Keys) source.Remove(key);
        return source;
    }

    internal static string Core(string text) => Trailing.Replace(Leading.Replace(text, ""), "");

    // Older caches have no section codes. Reattach unambiguous boundaries or literal badges only.
    internal static string? Restore(string source, string? label)
    {
        if (string.IsNullOrWhiteSpace(label) || label.Contains("[[P", StringComparison.Ordinal)) return null;
        if (PlaceholderShield.Matches(source, label)) return label;
        var start = Leading.Match(source).Value;
        var end = Trailing.Match(source[start.Length..]).Value;
        if (!label.Contains('§'))
        {
            var framed = RestoreFrame(source, label);
            if (framed != null && PlaceholderShield.Matches(source, framed)) return framed;
            if (Badge.Match(source) is { Success: true, Index: 0 }) start = "";
            int cursor = 0;
            foreach (Match badge in Badge.Matches(source[start.Length..^end.Length]))
            {
                var marker = ShaderPackParser.Clean(badge.Value);
                int index = label.IndexOf(marker, cursor, StringComparison.Ordinal);
                if (index < 0) return null;
                label = string.Concat(label.AsSpan(0, index), badge.Value, label.AsSpan(index + marker.Length));
                cursor = index + badge.Length;
            }
        }
        var rebuilt = start + label + end;
        return PlaceholderShield.Matches(source, rebuilt) ? rebuilt : null;
    }

    internal static Dictionary<string, string> Merge(ShaderPack pack, Dictionary<string, string> cache)
    {
        var labels = new Dictionary<string, string>();
        foreach (var (k, source) in Sources(pack))
        {
            var value = Restore(source, cache.GetValueOrDefault(k)) ??
                Restore(source, Fallback(k, source));
            if (value != null) labels[k] = value;
        }
        return labels;
    }

    internal static Dictionary<string, string> Missing(ShaderPack pack, Dictionary<string, string> labels) =>
        Sources(pack).Where(x => !labels.ContainsKey(x.Key) &&
            Regex.IsMatch(ShaderPackParser.Clean(x.Value), "[a-zA-Z]") &&
            !Regex.IsMatch(ShaderPackParser.Clean(x.Value), @"^\d+x(?: \[-\])?$"))
            .ToDictionary(x => x.Key, x => Core(x.Value));
}

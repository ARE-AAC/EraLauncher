using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using EraLauncher.Core.Config;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Shaders;

namespace EraLauncher.Core.Localization;

public record TranslationProgress(int Total, int Processed, int Tier1, int Tier2, int Cached)
{
    public int Missing => Processed - Tier1 - Tier2 - Cached;
}
public record TranslationResult(TranslationProgress Counts, string? Output, string[] Warnings);

public sealed class LocalTranslationService(AppPaths paths, ILocalInference? engine = null, CommunityCatalog? community = null,
    ShaderConfigService? shaders = null)
{
    private static readonly SemaphoreSlim Gate = new(1);
    private static readonly JsonSerializerOptions Json = EraJson.Exact;
    private static readonly JsonSerializerOptions CompactJson = new(JsonSerializerDefaults.General)
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    private static readonly Dictionary<string, string> Terms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Redstone"]="红石", ["Redstone Dust"]="红石粉", ["Chunk"]="区块", ["Chunks"]="区块", ["Block"]="方块",
        ["Item"]="物品", ["Inventory"]="物品栏", ["Crafting Table"]="工作台", ["Crafting"]="合成", ["Furnace"]="熔炉",
        ["Chest"]="箱子", ["Ender Chest"]="末影箱", ["Hopper"]="漏斗", ["Iron Ingot"]="铁锭", ["Gold Ingot"]="金锭",
        ["Copper Ingot"]="铜锭", ["Diamond"]="钻石", ["Netherite"]="下界合金", ["Pickaxe"]="镐", ["Axe"]="斧",
        ["Enchantment"]="附魔", ["Enchanting Table"]="附魔台", ["Overworld"]="主世界", ["Nether"]="下界",
        ["The End"]="末地", ["Biome"]="生物群系", ["Durability"]="耐久度", ["Armor"]="护甲", ["Health"]="生命值",
        ["Energy"]="能量", ["Power"]="功率", ["Generator"]="发电机", ["Cable"]="线缆", ["Fluid"]="流体",
        ["Tank"]="储罐", ["Mana"]="魔力", ["Spell"]="法术", ["Recipe"]="配方", ["Settings"]="设置",
        ["Bloom"]="泛光", ["Ambient Occlusion"]="环境光遮蔽", ["Volumetric Clouds"]="体积云", ["Volumetric Fog"]="体积雾",
        ["Volumetric Lighting"]="体积光", ["Shadow Distance"]="阴影距离", ["Shadow Map Resolution"]="阴影贴图分辨率",
        ["Shadow Quality"]="阴影质量", ["Shadow Resolution"]="阴影分辨率", ["Shadows"]="阴影", ["Shadow"]="阴影",
        ["Sun Shadows"]="太阳阴影", ["Path Tracing"]="路径追踪", ["Ray Tracing"]="光线追踪", ["PBR"]="基于物理的渲染",
        ["Motion Blur"]="动态模糊", ["Depth of Field"]="景深", ["Tone Mapping"]="色调映射", ["Exposure"]="曝光",
        ["Saturation"]="饱和度", ["Brightness"]="亮度", ["Contrast"]="对比度", ["Anti Aliasing"]="抗锯齿",
        ["Water"]="水体", ["Water Quality"]="水体质量", ["Reflections"]="反射", ["Sky"]="天空", ["Clouds"]="云层",
        ["Fog"]="雾", ["Lighting"]="光照", ["Post Processing"]="后处理", ["Performance"]="性能", ["Quality"]="画质",
        ["Low"]="低", ["Medium"]="中", ["High"]="高", ["Very High"]="极高", ["Ultra"]="极致", ["Extreme"]="极致",
        ["Default"]="默认", ["Enabled"]="启用", ["Disabled"]="禁用", ["On"]="开", ["Off"]="关", ["Custom"]="自定义"
    };

    private static readonly Dictionary<string, string> ReverseTerms = BuildReverseTerms();

    private static Dictionary<string, string> BuildReverseTerms()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (en, zh) in Terms) map.TryAdd(zh, en);
        return map;
    }

    private static string? Term(string source, TranslationTarget target)
    {
        var dict = target.Code == "en_us" ? ReverseTerms : (target.Code == "zh_cn" ? Terms : null);
        if (dict == null) return null;
        var shield = new PlaceholderShield(source);
        var core = Regex.Replace(shield.Masked, @"\[\[P\d+\]\]", "").Trim(' ', ':', '-', '\t');
        if (core.Length == 0 || !shield.Masked.Contains(core, StringComparison.Ordinal)) return null;
        if (!dict.TryGetValue(core, out var mapped)) return null;
        var result = shield.Restore(shield.Masked.Replace(core, mapped));
        return result != source ? result : null;
    }

    private static string Prompt(Dictionary<string, string> fields, TranslationTarget target)
    {
        var dict = target.Code == "en_us" ? ReverseTerms : Terms;
        var glossary = dict.Where(t => fields.Values.Any(s => s.Contains(t.Key, StringComparison.OrdinalIgnoreCase)))
            .Take(24)
            .Select(t => $"{t.Key}={t.Value}").ToArray();
        var hint = glossary.Length > 0 ? "参考术语：" + string.Join("，", glossary) + "。" : "";
        return $"将下面 JSON 对象中每个 Minecraft 游戏文本值翻译为{target.PromptLanguage}，只返回同键 JSON 对象，不要增删键，按原顺序保留所有 [[P数字]] 占位符。"
            + hint + "\n" + JsonSerializer.Serialize(fields, CompactJson);
    }

    private static string UnwrapJson(string raw)
    {
        var text = (raw ?? string.Empty).Trim();
        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewline = text.IndexOf('\n');
            if (firstNewline >= 0) text = text[(firstNewline + 1)..];
            var endFence = text.LastIndexOf("```", StringComparison.Ordinal);
            if (endFence >= 0) text = text[..endFence];
            text = text.Trim();
        }
        return text;
    }

    private static Dictionary<string, string> Parse(string json, Dictionary<string, string> fields)
    {
        var parsed = new Dictionary<string, string>();
        using var doc = JsonDocument.Parse(UnwrapJson(json));
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return [];
        foreach (var item in doc.RootElement.EnumerateObject())
            if (item.Value.ValueKind != JsonValueKind.String || !fields.ContainsKey(item.Name)
                || !parsed.TryAdd(item.Name, item.Value.GetString()!)) return [];
        return parsed;
    }

    private static IEnumerable<string[]> Batches(IEnumerable<string> sources)
    {
        var batch = new List<string>();
        int chars = 0;
        foreach (var text in sources)
        {
            if (text.Length > 2600) continue;
            if (batch.Count == 20 || (batch.Count > 0 && chars + text.Length > 1400))
            {
                yield return batch.ToArray();
                batch.Clear();
                chars = 0;
            }
            chars += text.Length;
            batch.Add(text);
        }
        if (batch.Count > 0) yield return batch.ToArray();
    }

    private async Task<Dictionary<string, string>> InferAsync(string[] batch, TranslationTarget target, CancellationToken ct)
    {
        var translated = new Dictionary<string, string>();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var pending = batch.Where(s => !translated.ContainsKey(s)).ToArray();
            if (pending.Length == 0) break;
            var shields = pending.Select(s => new PlaceholderShield(s)).ToArray();
            var fields = shields.Select((s, i) => (Key: $"k{i}", s.Masked)).ToDictionary(x => x.Key, x => x.Masked);
            try
            {
                var json = await engine!.CompleteAsync(Prompt(fields, target), ct);
                var result = Parse(json, fields);
                for (int i = 0; i < pending.Length; i++)
                {
                    var value = shields[i].Restore(result.GetValueOrDefault($"k{i}"));
                    if (target.IsValidOutput(pending[i], value)) translated[pending[i]] = value;
                }
            }
            catch (JsonException) { /* Malformed completions are retried once, then left untranslated. */ }
        }
        return translated;
    }

    private async Task<TranslationResult> RunAsync(Dictionary<string, Dictionary<string, string>> work, string? version,
        TranslationTarget langTarget,
        Func<Dictionary<string, Dictionary<string, string>>, string?> publish, List<string> warnings,
        Action<TranslationProgress>? report, CancellationToken ct)
    {
        var total = work.Values.Sum(x => x.Count);
        int processed = 0, tier1 = 0, tier2 = 0, cached = 0;
        TranslationProgress Counts() => new(total, processed, tier1, tier2, cached);
        var output = new Dictionary<string, Dictionary<string, string>>();
        bool useModel = engine != null;
        await Gate.WaitAsync(ct);
        try
        {
            var cache = new TranslationCacheStore(paths);
            foreach (var (domain, raw) in work)
            {
                ct.ThrowIfCancellationRequested();
                var target = output[domain] = new();
                var cfpa = langTarget.UseCfpa && version != null ? community?.Lookup(version, domain) : null;
                var cacheDomain = langTarget.CacheDomain(domain);
                var known = cache.Lookup(cacheDomain, raw.Values);
                var fresh = new Dictionary<string, string>();
                var pending = new Dictionary<string, List<string>>();
                foreach (var (key, text) in raw)
                {
                    if (cfpa?.GetValueOrDefault(key) is { } manual && PlaceholderShield.Matches(text, manual))
                    {
                        target[key] = manual;
                        tier1++;
                    }
                    else if (known.TryGetValue(text, out var hit))
                    {
                        target[key] = hit;
                        cached++;
                    }
                    else if (Term(text, langTarget) is { } mapped)
                    {
                        target[key] = fresh[text] = mapped;
                        tier1++;
                    }
                    else
                    {
                        if (!pending.TryGetValue(text, out var keys)) pending[text] = keys = [];
                        keys.Add(key);
                        continue;
                    }
                    processed++;
                }
                cache.Save(cacheDomain, fresh);
                report?.Invoke(Counts());
                if (useModel)
                {
                    foreach (var batch in Batches(pending.Keys.ToArray()))
                    {
                        ct.ThrowIfCancellationRequested();
                        Dictionary<string, string> translated;
                        try { translated = await InferAsync(batch, langTarget, ct); }
                        catch (Exception ex) when (!ct.IsCancellationRequested && ex is IOException or HttpRequestException
                            or OperationCanceledException or System.ComponentModel.Win32Exception or InvalidOperationException or KeyNotFoundException)
                        {
                            warnings.Add("本地推理中断，未通过的词条保留原文：" + ex.Message);
                            useModel = false;
                            break;
                        }
                        cache.Save(cacheDomain, translated);
                        foreach (var text in batch)
                        {
                            var keys = pending[text];
                            if (translated.TryGetValue(text, out var tr))
                            {
                                foreach (var k in keys) target[k] = tr;
                                tier2 += keys.Count;
                            }
                            processed += keys.Count;
                            pending.Remove(text);
                        }
                        report?.Invoke(Counts());
                    }
                }
                processed += pending.Values.Sum(x => x.Count);
            }
            ct.ThrowIfCancellationRequested();
            report?.Invoke(Counts());
            return new(Counts(), publish(output), warnings.ToArray());
        }
        finally { Gate.Release(); }
    }

    public Task<TranslationResult> TranslateModsAsync(EraInstance instance, string? name = null,
        Action<TranslationProgress>? report = null, CancellationToken ct = default)
        => TranslateModsAsync(instance, name, "zh_cn", false, report, ct);

    public Task<TranslationResult> TranslateModsAsync(EraInstance instance, string? name,
        string? targetLang, bool includeResourcePacks = true,
        Action<TranslationProgress>? report = null, CancellationToken ct = default)
    {
        var target = TranslationTarget.Resolve(targetLang);
        var work = new Dictionary<string, Dictionary<string, string>>();
        var native = new Dictionary<string, HashSet<string>>();
        var warnings = new List<string>();
        foreach (var src in NonDestructiveResourcePackWriter.Sources(instance.GameDir, name, ct, target.Code, includeResourcePacks))
        {
            var domain = src.Status.Domain;
            if (src.Status.Warning != null) { warnings.Add(src.Status.FileName + "：" + src.Status.Warning); continue; }
            if (!work.TryGetValue(domain, out var pending)) { work[domain] = pending = []; native[domain] = []; }
            native[domain].UnionWith(src.Native);
            foreach (var kv in src.Missing) pending[kv.Key] = kv.Value;
        }
        foreach (var (domain, keys) in native)
            foreach (var key in keys) work[domain].Remove(key);
        return RunAsync(work, instance.McVersion, target, output =>
        {
            foreach (var (domain, fields) in work)
                native[domain].UnionWith(fields.Keys.Except(output[domain].Keys));
            return work.Count == 0 ? null : NonDestructiveResourcePackWriter.Write(instance, output, native, target.Code);
        },
            warnings, report, ct);
    }

    public Task<TranslationResult> TranslateShaderAsync(string game, string name,
        Action<TranslationProgress>? report = null, CancellationToken ct = default)
        => TranslateShaderAsync(game, name, "zh_cn", report, ct);

    public Task<TranslationResult> TranslateShaderAsync(string game, string name,
        string? targetLang, Action<TranslationProgress>? report = null, CancellationToken ct = default)
    {
        var target = TranslationTarget.Resolve(targetLang);
        var service = shaders ?? new ShaderConfigService(paths);
        var pack = new ShaderPackParser().Parse(game, name);
        if (pack.Invalid || (pack.Options.Length == 0 && pack.English.Count == 0 && pack.Native.Count == 0))
            throw new InvalidDataException(pack.Warning ?? "光影包中没有可翻译的选项。");
        var warnings = new List<string>();
        if (target.Code == "zh_cn")
        {
            var labels = ShaderLabels.Merge(pack, service.Cache(pack));
            var work = ShaderLabels.Missing(pack, labels);
            return RunAsync(new() { ["shader"] = work }, null, target,
                output => service.Publish(game, pack, output["shader"], warnings, ct), warnings, report, ct);
        }

        // Multi-language shader translation (zh_tw / en_us)
        var sourceMap = target.Code == "en_us"
            ? pack.Native.Where(kv => target.LooksLikeSourceText(kv.Value)).ToDictionary(kv => kv.Key, kv => kv.Value)
            : (pack.Native.Count > 0 ? new Dictionary<string, string>(pack.Native) : new Dictionary<string, string>(pack.English));
        if (sourceMap.Count == 0)
            throw new InvalidDataException(target.Code == "en_us" ? "该光影包未找到待英化的中文语言表。" : "光影包中没有可翻译的选项。");

        var existingTarget = target.Code == "en_us" ? pack.English : new Dictionary<string, string>();
        var pending = sourceMap
            .Where(kv => target.NeedsTranslation(kv.Value, existingTarget.GetValueOrDefault(kv.Key)))
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        return RunAsync(new() { ["shader"] = pending }, null, target,
            output => service.PublishLocale(game, pack, target, output["shader"], warnings, ct), warnings, report, ct);
    }
}

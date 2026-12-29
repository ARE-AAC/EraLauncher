using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using EraLauncher.Core.Config;

namespace EraLauncher.Core.Localization;

public sealed class WebPageTranslator(AppPaths paths, ConfigStore config, ModelManager models, HttpClient http) : IDisposable
{
    private static readonly JsonSerializerOptions CompactJson = new(JsonSerializerDefaults.General)
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly SemaphoreSlim _sidecarLock = new(1, 1);
    private LlamaSidecar? _sidecar;

    public static string NormalizeTarget(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "zh-CN";
        var v = raw.Trim().ToLowerInvariant();
        if (v.StartsWith("en", StringComparison.Ordinal)) return "en-US";
        if (v is "zh-tw" or "zh_tw" or "zh-hk" or "zh-hant") return "zh-TW";
        return "zh-CN";
    }

    public async Task<string[]> TranslateBatchAsync(string targetLang, IReadOnlyList<string> texts, CancellationToken ct = default)
    {
        if (texts.Count == 0) return [];
        var target = NormalizeTarget(targetLang);
        var results = new string[texts.Count];
        var cacheDomain = "web:" + target;
        var cache = new TranslationCacheStore(paths);
        var cached = cache.Lookup(cacheDomain, texts);

        var pending = new List<(int Index, string Text)>();
        for (int i = 0; i < texts.Count; i++)
        {
            var src = (texts[i] ?? "").Trim();
            if (src.Length == 0)
            {
                results[i] = "";
                continue;
            }
            if (cached.TryGetValue(src, out var hit))
            {
                results[i] = hit;
                continue;
            }
            if (AlreadyInTargetLanguage(src, target))
            {
                results[i] = src;
                continue;
            }
            pending.Add((i, src));
        }

        if (pending.Count == 0) return results;

        var fresh = new Dictionary<string, string>(StringComparer.Ordinal);
        var distinctPending = pending.Select(p => p.Text).Distinct().ToArray();
        var translated = await TryLocalAiBatchAsync(target, distinctPending, ct);
        var missed = distinctPending.Where(s => !translated.ContainsKey(s)).ToArray();
        if (missed.Length > 0)
        {
            var online = await TryOnlineBatchAsync(target, missed, ct);
            foreach (var (k, v) in online) translated.TryAdd(k, v);
        }

        foreach (var (idx, src) in pending)
        {
            if (translated.TryGetValue(src, out var tr) && !string.IsNullOrWhiteSpace(tr))
            {
                results[idx] = tr;
                fresh[src] = tr;
            }
            else
            {
                results[idx] = src;
            }
        }

        if (fresh.Count > 0) cache.Save(cacheDomain, fresh);
        return results;
    }

    internal static bool AlreadyInTargetLanguage(string text, string target)
    {
        int cjk = Regex.Matches(text, @"[\u3400-\u9fff]").Count;
        int latin = Regex.Matches(text, @"[A-Za-z]").Count;
        return target switch
        {
            "en-US" => cjk == 0 && latin > 0,
            "zh-CN" => cjk >= 2 && (latin == 0 || cjk * 3 >= latin),
            _ => false
        };
    }

    private async Task<Dictionary<string, string>> TryLocalAiBatchAsync(string target, string[] items, CancellationToken ct)
    {
        if (items.Length == 0) return [];
        var cfg = await config.LoadAsync(ct);
        var status = models.Status(cfg);
        if (!status.Ready) return [];

        await _sidecarLock.WaitAsync(ct);
        try
        {
            _sidecar ??= new LlamaSidecar(status);
            var fields = items.Select((s, i) => (Key: $"k{i}", Value: s)).ToDictionary(x => x.Key, x => x.Value);
            var langName = target switch
            {
                "en-US" => "natural idiomatic English",
                "zh-TW" => "繁體中文",
                _ => "简体中文"
            };
            var prompt = $"将下面 JSON 对象中每个网页段落翻译为{langName}，只返回同键 JSON 对象，保持原键名不变，保留代码/专有名词与数字：\n"
                + JsonSerializer.Serialize(fields, CompactJson);
            var raw = await _sidecar.CompleteAsync(prompt, ct);
            return ParseBatchJson(raw, items);
        }
        catch
        {
            return [];
        }
        finally
        {
            _sidecarLock.Release();
        }
    }

    private static Dictionary<string, string> ParseBatchJson(string raw, string[] items)
    {
        var text = (raw ?? "").Trim();
        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            var nl = text.IndexOf('\n');
            if (nl >= 0) text = text[(nl + 1)..];
            var end = text.LastIndexOf("```", StringComparison.Ordinal);
            if (end >= 0) text = text[..end];
            text = text.Trim();
        }
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(text);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return map;
        for (int i = 0; i < items.Length; i++)
        {
            if (doc.RootElement.TryGetProperty($"k{i}", out var el) && el.ValueKind == JsonValueKind.String)
            {
                var val = el.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(val)) map[items[i]] = val;
            }
        }
        return map;
    }

    private async Task<Dictionary<string, string>> TryOnlineBatchAsync(string target, string[] items, CancellationToken ct)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        using var sem = new SemaphoreSlim(4);
        var tasks = items.Select(async src =>
        {
            await sem.WaitAsync(ct);
            try
            {
                var tr = await TranslateSingleOnlineAsync(target, src, ct);
                if (!string.IsNullOrWhiteSpace(tr))
                    lock (map) map[src] = tr;
            }
            catch { }
            finally { sem.Release(); }
        });
        await Task.WhenAll(tasks);
        return map;
    }

    private async Task<string?> TranslateSingleOnlineAsync(string target, string text, CancellationToken ct)
    {
        if (text.Length > 480) text = text[..480];
        bool hasCjk = Regex.IsMatch(text, @"[\u3400-\u9fff]");
        var srcLang = hasCjk ? "zh-CN" : "en";
        var dstLang = target switch { "en-US" => "en", "zh-TW" => "zh-TW", _ => "zh-CN" };
        if (srcLang.Equals(dstLang, StringComparison.OrdinalIgnoreCase)) return text;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(6));
        var url = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(text)}&langpair={srcLang}|{dstLang}";
        using var resp = await http.GetAsync(url, cts.Token);
        if (!resp.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
        if (doc.RootElement.TryGetProperty("responseData", out var rd) &&
            rd.TryGetProperty("translatedText", out var tt) && tt.ValueKind == JsonValueKind.String)
        {
            var val = tt.GetString()?.Trim();
            if (!string.IsNullOrWhiteSpace(val) && !val.Contains("MYMEMORY WARNING", StringComparison.OrdinalIgnoreCase))
                return val;
        }
        return null;
    }

    public void Dispose()
    {
        _sidecar?.Dispose();
        _sidecar = null;
        _sidecarLock.Dispose();
    }
}

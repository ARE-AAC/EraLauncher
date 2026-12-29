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

    private static readonly Dictionary<string, (string ZhCn, string ZhTw)> McWebGlossary = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Mods"] = ("模组", "模組"),
        ["Mod"] = ("模组", "模組"),
        ["Modpacks"] = ("整合包", "整合包"),
        ["Modpack"] = ("整合包", "整合包"),
        ["Shaders"] = ("光影", "光影"),
        ["Shader"] = ("光影", "光影"),
        ["Resource Packs"] = ("资源包", "資源包"),
        ["Data Packs"] = ("数据包", "資料包"),
        ["Plugins"] = ("插件", "外掛"),
        ["Worlds"] = ("地图存档", "地圖存檔"),
        ["Description"] = ("简介", "簡介"),
        ["Files"] = ("文件", "檔案"),
        ["Gallery"] = ("图库", "圖庫"),
        ["Relations"] = ("依赖关系", "相依關係"),
        ["Dependencies"] = ("前置依赖", "前置相依"),
        ["Issues"] = ("问题反馈", "問題回報"),
        ["Source"] = ("源码", "原始碼"),
        ["Changelog"] = ("更新日志", "更新日誌"),
        ["Versions"] = ("版本", "版本"),
        ["Version"] = ("版本", "版本"),
        ["Download"] = ("下载", "下載"),
        ["Downloads"] = ("下载量", "下載量"),
        ["Details"] = ("详情", "詳情"),
        ["Created"] = ("创建时间", "建立時間"),
        ["Updated"] = ("更新时间", "更新時間"),
        ["License"] = ("协议", "授權協議"),
        ["Browse"] = ("浏览", "瀏覽"),
        ["Browse All"] = ("浏览全部", "瀏覽全部"),
        ["Discover"] = ("发现", "探索"),
        ["Create"] = ("创作", "創作"),
        ["Search"] = ("搜索", "搜尋"),
        ["Sign In"] = ("登录", "登入"),
        ["Sign Up"] = ("注册", "註冊"),
        ["Go Premium"] = ("升级会员", "升級會員"),
        ["Get CurseForge App"] = ("获取 CurseForge 客户端", "取得 CurseForge 用戶端"),
        ["Platforms"] = ("平台", "平台"),
        ["Loaders"] = ("加载器", "載入器"),
        ["Game Versions"] = ("游戏版本", "遊戲版本"),
        ["Categories"] = ("分类", "分類"),
        ["Supported environments"] = ("支持的环境", "支援的環境"),
        ["Client"] = ("客户端", "用戶端"),
        ["Server"] = ("服务端", "伺服器"),
        ["Client and server"] = ("客户端与服务端", "用戶端與伺服器"),
        ["Required"] = ("必需", "必需"),
        ["Optional"] = ("可选", "可選"),
        ["Minecraft"] = ("我的世界", "當個創世神"),
        ["Minecraft: Java Edition"] = ("我的世界：Java 版", "當個創世神：Java 版")
    };

    private readonly SemaphoreSlim _sidecarLock = new(1, 1);
    private LlamaSidecar? _sidecar;
    private volatile bool _disposed;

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
        ct.ThrowIfCancellationRequested();
        if (texts.Count == 0) return [];
        var target = NormalizeTarget(targetLang);
        var results = new string[texts.Count];
        var cacheDomain = "web:v2:" + target; // Old positional batches could contain shifted rows.
        var cache = new TranslationCacheStore(paths);
        var cached = cache.Lookup(cacheDomain, texts);

        var pending = new List<(int Index, string Text)>();
        for (int i = 0; i < texts.Count; i++)
        {
            var src = (texts[i] ?? "").Trim();
            if (Regex.IsMatch(src, @"(?i)^(?:v|mc|version|minecraft|neoforge|forge|fabric|quilt)?\s*\d[\d.]*(?:[+_-][\w.-]+)*$"))
            {
                results[i] = src;
                continue;
            }
            if (src.Length == 0)
            {
                results[i] = "";
                continue;
            }
            if (TryGlossary(src, target, out var glossaryHit))
            {
                results[i] = glossaryHit;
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

        // Online batched translation first (~0.8-1.2s per screen); fall back to local offline AI only when offline/missed.
        var translated = await TryOnlineBatchedAsync(target, distinctPending, ct);
        var missed = distinctPending.Where(s => !translated.ContainsKey(s)).ToArray();
        if (missed.Length > 0)
        {
            var local = await TryLocalAiBatchAsync(target, missed, ct);
            foreach (var (k, v) in local) translated.TryAdd(k, v);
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

        ct.ThrowIfCancellationRequested();
        if (fresh.Count > 0) cache.Save(cacheDomain, fresh);
        return results;
    }

    internal static bool TryGlossary(string text, string target, out string translated)
    {
        if (target is "zh-CN" or "zh-TW" && McWebGlossary.TryGetValue(text, out var entry))
        {
            translated = target == "zh-TW" ? entry.ZhTw : entry.ZhCn;
            return true;
        }
        translated = "";
        return false;
    }

    internal static bool AlreadyInTargetLanguage(string text, string target)
    {
        int cjk = Regex.Count(text, @"[\u3400-\u9fff]");
        int latin = Regex.Count(text, @"[A-Za-z]");
        return target switch
        {
            "en-US" => cjk == 0 && latin > 0,
            "zh-CN" => cjk >= 2 && (latin == 0 || cjk * 3 >= latin),
            _ => false
        };
    }

    private async Task<Dictionary<string, string>> TryOnlineBatchedAsync(string target, string[] items, CancellationToken ct)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var groups = PackOnlineBatches(items);
        using var sem = new SemaphoreSlim(6);
        var tasks = groups.Select(async group =>
        {
            await sem.WaitAsync(ct);
            try
            {
                if (group.Count == 1)
                {
                    var tr = await TranslateSingleOrChunkedOnlineAsync(target, group[0], ct);
                    if (!string.IsNullOrWhiteSpace(tr)) lock (map) map[group[0]] = tr;
                    return;
                }

                var combined = WebTranslationLines.Join(group);
                var raw = await TranslateSingleOnlineAsync(target, combined, ct);
                if (WebTranslationLines.TryAlign(raw, group.Count, out var lines))
                {
                    lock (map)
                    {
                        for (int i = 0; i < group.Count; i++) map[group[i]] = lines[i];
                    }
                    return;
                }

                // Fallback only for this small batch if the API merged/split lines
                foreach (var src in group)
                {
                    var tr = await TranslateSingleOrChunkedOnlineAsync(target, src, ct);
                    if (!string.IsNullOrWhiteSpace(tr)) lock (map) map[src] = tr;
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested &&
                ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
            {
                // Unresolved rows are eligible for local translation, not a partial positional merge.
                System.Diagnostics.Debug.WriteLine(ex.GetType().Name);
            }
            finally { sem.Release(); }
        });
        await Task.WhenAll(tasks);
        return map;
    }

    private static List<List<string>> PackOnlineBatches(string[] items)
    {
        var batches = new List<List<string>>();
        var current = new List<string>();
        foreach (var raw in items)
        {
            if (current.Count > 0 && !WebTranslationLines.CanAppend(current, raw))
            {
                batches.Add(current);
                current = [];
            }
            current.Add(raw);
        }
        if (current.Count > 0) batches.Add(current);
        return batches;
    }

    private async Task<string?> TranslateSingleOrChunkedOnlineAsync(string target, string text, CancellationToken ct)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(text) <= 480)
            return await TranslateSingleOnlineAsync(target, text, ct);

        // Losslessly split multi-sentence long paragraphs into <= 440-byte chunks (never truncate unbreakable tokens)
        var sentences = Regex.Split(text, @"(?<=[.!?。！？;；])\s+")
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToArray();
        if (sentences.Length < 2) return null;

        var chunks = new List<string>();
        var current = "";
        foreach (var s in sentences)
        {
            if (System.Text.Encoding.UTF8.GetByteCount(s) > 460) return null;
            var candidate = current.Length == 0 ? s : current + " " + s;
            if (System.Text.Encoding.UTF8.GetByteCount(candidate) > 440)
            {
                if (current.Length > 0) chunks.Add(current);
                current = s;
            }
            else
            {
                current = candidate;
            }
        }
        if (current.Length > 0) chunks.Add(current);
        if (chunks.Count is < 2 or > 6) return null;

        var translatedChunks = new List<string>(chunks.Count);
        foreach (var chunk in chunks)
        {
            var tr = await TranslateSingleOnlineAsync(target, chunk, ct);
            if (string.IsNullOrWhiteSpace(tr)) return null;
            translatedChunks.Add(tr);
        }
        var sep = target == "en-US" ? " " : "";
        return string.Join(sep, translatedChunks);
    }

    private async Task<string?> TranslateSingleOnlineAsync(string target, string text, CancellationToken ct)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(text) > 480) return null;
        bool hasCjk = Regex.IsMatch(text, @"[\u3400-\u9fff]");
        var srcLang = hasCjk ? "zh-CN" : "en";
        var dstLang = target switch { "en-US" => "en", "zh-TW" => "zh-TW", _ => "zh-CN" };
        if (srcLang.Equals(dstLang, StringComparison.OrdinalIgnoreCase)) return text;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(5));
        var url = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(text)}&langpair={srcLang}|{dstLang}";
        using var resp = await http.GetAsync(url, cts.Token);
        if (!resp.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
        if (doc.RootElement.ValueKind == JsonValueKind.Object &&
            doc.RootElement.TryGetProperty("responseData", out var rd) && rd.ValueKind == JsonValueKind.Object &&
            rd.TryGetProperty("translatedText", out var tt) && tt.ValueKind == JsonValueKind.String)
        {
            var val = tt.GetString();
            if (!string.IsNullOrWhiteSpace(val) && !val.Contains("MYMEMORY WARNING", StringComparison.OrdinalIgnoreCase))
                return val;
        }
        return null;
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
            if (_disposed) return [];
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
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return [];
        }
        finally
        {
            if (_disposed) _sidecar?.Dispose();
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

    public void Dispose()
    {
        _disposed = true;
        // An outstanding request owns the sidecar until its finally block.
        if (!_sidecarLock.Wait(0)) return;
        try { _sidecar?.Dispose(); _sidecar = null; }
        finally { _sidecarLock.Release(); }
    }
}

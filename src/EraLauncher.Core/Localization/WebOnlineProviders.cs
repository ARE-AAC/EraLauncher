using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EraLauncher.Core.Infrastructure;

namespace EraLauncher.Core.Localization;

/// <summary>
/// 3-tier online web translation pipeline:
/// 1) Google clients5 native multi-item POST array (fast, neural MT, no 480-byte cap or line-marker drift)
/// 2) Bing Translator (China-direct no-VPN neural MT with short-lived cached token)
/// 3) MyMemory safe line-marked batch + sentence-chunk fallback
/// </summary>
internal sealed class WebOnlineProviders(HttpClient http) : IDisposable
{
    private const string BrowserUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private static readonly Regex BingAbuseRegex = new(
        @"params_AbusePreventionHelper\s*=\s*\[(?<key>\d+),""(?<token>[^""]+)""",
        RegexOptions.NonBacktracking);

    private static readonly Regex BingIgRegex = new(
        @"IG:""(?<ig>[^""]+)""",
        RegexOptions.NonBacktracking);

    private readonly SemaphoreSlim _bingAuthLock = new(1, 1);
    private BingAuthToken? _bingAuth;

    private sealed record BingAuthToken(string Key, string Token, string Ig, DateTimeOffset FetchedUtc);

    internal async Task<Dictionary<string, string>> TranslateAllAsync(string target, string[] items, CancellationToken ct)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (items.Length == 0) return map;

        // Tier 1: Google clients5 native JSON array batching
        await TryGoogleClients5Async(target, items, map, ct);
        var missed = items.Where(s => !map.ContainsKey(s)).ToArray();
        if (missed.Length == 0) return map;

        // Tier 2: Bing Translator (China-direct neural MT without VPN)
        await TryBingAsync(target, missed, map, ct);
        missed = items.Where(s => !map.ContainsKey(s)).ToArray();
        if (missed.Length == 0) return map;

        // Tier 3: MyMemory line-marked batch + sentence chunking fallback
        await TryMyMemoryAsync(target, missed, map, ct);
        return map;
    }

    private async Task TryGoogleClients5Async(string target, string[] items, Dictionary<string, string> map, CancellationToken ct)
    {
        var dst = target switch { "en-US" => "en", "zh-TW" => "zh-TW", _ => "zh-CN" };
        var batches = PackByLimits(items, maxItems: 16, maxUtf8Bytes: 3600);
        using var sem = new SemaphoreSlim(4);
        var tasks = batches.Select(async batch =>
        {
            await sem.WaitAsync(ct);
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(7));
                var form = string.Join('&', batch.Select(s => "q=" + Uri.EscapeDataString(s)));
                using var req = new HttpRequestMessage(HttpMethod.Post,
                    $"https://clients5.google.com/translate_a/t?client=dict-chrome-ex&sl=auto&tl={dst}");
                req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
                req.Content = new StringContent(form, Encoding.UTF8, "application/x-www-form-urlencoded");
                using var resp = await http.SendAsync(req, cts.Token);
                if (!resp.IsSuccessStatusCode) return;

                var body = await resp.Content.ReadAsStringAsync(cts.Token);
                if (TryParseClients5Response(body, batch.Count, out var lines))
                {
                    lock (map)
                    {
                        for (int i = 0; i < batch.Count; i++)
                        {
                            var cleaned = WebTranslationGlossary.CleanOutput(lines[i], target);
                            if (cleaned.Length > 0) map[batch[i]] = cleaned;
                        }
                    }
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested &&
                ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
            {
                System.Diagnostics.Debug.WriteLine("clients5: " + ex.GetType().Name);
            }
            finally { sem.Release(); }
        });
        await Task.WhenAll(tasks);
    }

    internal static bool TryParseClients5Response(string body, int expectedCount, out string[] lines)
    {
        lines = [];
        if (string.IsNullOrWhiteSpace(body) || expectedCount <= 0) return false;
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Array) return false;

        // Single-item shape may be ["translated", "en"] when sent via GET or [["translated", "en"]] via POST.
        if (expectedCount == 1 && root.GetArrayLength() == 2 &&
            root[0].ValueKind == JsonValueKind.String && root[1].ValueKind == JsonValueKind.String)
        {
            var single = root[0].GetString();
            if (string.IsNullOrWhiteSpace(single)) return false;
            lines = [single];
            return true;
        }

        if (root.GetArrayLength() != expectedCount) return false;
        var parsed = new string[expectedCount];
        for (int i = 0; i < expectedCount; i++)
        {
            var el = root[i];
            string? val = el.ValueKind switch
            {
                JsonValueKind.Array when el.GetArrayLength() >= 1 && el[0].ValueKind == JsonValueKind.String => el[0].GetString(),
                JsonValueKind.String => el.GetString(),
                _ => null
            };
            if (string.IsNullOrWhiteSpace(val)) return false;
            parsed[i] = val;
        }
        lines = parsed;
        return true;
    }

    private async Task TryBingAsync(string target, string[] items, Dictionary<string, string> map, CancellationToken ct)
    {
        var auth = await GetBingAuthAsync(ct);
        if (auth == null) return;

        var dst = target switch { "en-US" => "en", "zh-TW" => "zh-Hant", _ => "zh-Hans" };
        var batches = PackLineMarkedBatches(items, maxUtf8Bytes: 1800);
        using var sem = new SemaphoreSlim(3);
        var tasks = batches.Select(async batch =>
        {
            await sem.WaitAsync(ct);
            try
            {
                if (batch.Count == 1)
                {
                    var tr = await TranslateSingleBingAsync(auth, dst, batch[0], ct);
                    if (!string.IsNullOrWhiteSpace(tr))
                        lock (map) map[batch[0]] = WebTranslationGlossary.CleanOutput(tr, target);
                    return;
                }

                var raw = await TranslateSingleBingAsync(auth, dst, WebTranslationLines.Join(batch), ct);
                if (WebTranslationLines.TryAlign(raw, batch.Count, out var lines))
                {
                    lock (map)
                    {
                        for (int i = 0; i < batch.Count; i++)
                            map[batch[i]] = WebTranslationGlossary.CleanOutput(lines[i], target);
                    }
                    return;
                }

                foreach (var src in batch)
                {
                    var tr = await TranslateSingleBingAsync(auth, dst, src, ct);
                    if (!string.IsNullOrWhiteSpace(tr))
                        lock (map) map[src] = WebTranslationGlossary.CleanOutput(tr, target);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested &&
                ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
            {
                System.Diagnostics.Debug.WriteLine("bing: " + ex.GetType().Name);
            }
            finally { sem.Release(); }
        });
        await Task.WhenAll(tasks);
    }

    private async Task<BingAuthToken?> GetBingAuthAsync(CancellationToken ct)
    {
        var cached = _bingAuth;
        if (cached != null && DateTimeOffset.UtcNow - cached.FetchedUtc < TimeSpan.FromMinutes(20))
            return cached;

        await _bingAuthLock.WaitAsync(ct);
        try
        {
            if (_bingAuth != null && DateTimeOffset.UtcNow - _bingAuth.FetchedUtc < TimeSpan.FromMinutes(20))
                return _bingAuth;

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(6));
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://www.bing.com/translator");
            req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
            using var resp = await http.SendAsync(req, cts.Token);
            if (!resp.IsSuccessStatusCode) return null;
            var html = await resp.Content.ReadAsStringAsync(cts.Token);
            var m = BingAbuseRegex.Match(html);
            if (!m.Success) return null;
            var ig = BingIgRegex.Match(html);
            _bingAuth = new BingAuthToken(
                m.Groups["key"].Value,
                m.Groups["token"].Value,
                ig.Success ? ig.Groups["ig"].Value : "",
                DateTimeOffset.UtcNow);
            return _bingAuth;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is HttpRequestException or OperationCanceledException or IOException)
        {
            return null;
        }
        finally { _bingAuthLock.Release(); }
    }

    private async Task<string?> TranslateSingleBingAsync(BingAuthToken auth, string dst, string text, CancellationToken ct)
    {
        if (text.Length > 2500) return null;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(7));
        var form = $"fromLang=auto-detect&text={Uri.EscapeDataString(text)}&to={Uri.EscapeDataString(dst)}&token={Uri.EscapeDataString(auth.Token)}&key={Uri.EscapeDataString(auth.Key)}";
        using var req = new HttpRequestMessage(HttpMethod.Post,
            $"https://www.bing.com/ttranslatev3?isVertical=1&IG={Uri.EscapeDataString(auth.Ig)}&IID=translator.5028");
        req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
        req.Headers.Referrer = new Uri("https://www.bing.com/translator");
        req.Content = new StringContent(form, Encoding.UTF8, "application/x-www-form-urlencoded");
        using var resp = await http.SendAsync(req, cts.Token);
        if (!resp.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
        if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0 &&
            doc.RootElement[0].TryGetProperty("translations", out var trs) &&
            trs.ValueKind == JsonValueKind.Array && trs.GetArrayLength() > 0 &&
            trs[0].TryGetProperty("text", out var txt) && txt.ValueKind == JsonValueKind.String)
        {
            return txt.GetString();
        }
        return null;
    }

    private async Task TryMyMemoryAsync(string target, string[] items, Dictionary<string, string> map, CancellationToken ct)
    {
        var groups = PackLineMarkedBatches(items, maxUtf8Bytes: 480);
        using var sem = new SemaphoreSlim(6);
        var tasks = groups.Select(async group =>
        {
            await sem.WaitAsync(ct);
            try
            {
                if (group.Count == 1)
                {
                    var tr = await TranslateSingleOrChunkedMyMemoryAsync(target, group[0], ct);
                    if (!string.IsNullOrWhiteSpace(tr))
                        lock (map) map[group[0]] = WebTranslationGlossary.CleanOutput(tr, target);
                    return;
                }

                var raw = await TranslateSingleMyMemoryAsync(target, WebTranslationLines.Join(group), ct);
                if (WebTranslationLines.TryAlign(raw, group.Count, out var lines))
                {
                    lock (map)
                    {
                        for (int i = 0; i < group.Count; i++)
                            map[group[i]] = WebTranslationGlossary.CleanOutput(lines[i], target);
                    }
                    return;
                }

                foreach (var src in group)
                {
                    var tr = await TranslateSingleOrChunkedMyMemoryAsync(target, src, ct);
                    if (!string.IsNullOrWhiteSpace(tr))
                        lock (map) map[src] = WebTranslationGlossary.CleanOutput(tr, target);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested &&
                ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
            {
                System.Diagnostics.Debug.WriteLine("mymemory: " + ex.GetType().Name);
            }
            finally { sem.Release(); }
        });
        await Task.WhenAll(tasks);
    }

    private async Task<string?> TranslateSingleOrChunkedMyMemoryAsync(string target, string text, CancellationToken ct)
    {
        if (Encoding.UTF8.GetByteCount(text) <= 480)
            return await TranslateSingleMyMemoryAsync(target, text, ct);

        var sentences = Regex.Split(text, @"(?<=[.!?。！？;；])\s+")
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToArray();
        if (sentences.Length < 2) return null;

        var chunks = new List<string>();
        var current = "";
        foreach (var s in sentences)
        {
            if (Encoding.UTF8.GetByteCount(s) > 460) return null;
            var candidate = current.Length == 0 ? s : current + " " + s;
            if (Encoding.UTF8.GetByteCount(candidate) > 440)
            {
                if (current.Length > 0) chunks.Add(current);
                current = s;
            }
            else current = candidate;
        }
        if (current.Length > 0) chunks.Add(current);
        if (chunks.Count is < 2 or > 6) return null;

        var translatedChunks = new List<string>(chunks.Count);
        foreach (var chunk in chunks)
        {
            var tr = await TranslateSingleMyMemoryAsync(target, chunk, ct);
            if (string.IsNullOrWhiteSpace(tr)) return null;
            translatedChunks.Add(tr);
        }
        return string.Join(target == "en-US" ? " " : "", translatedChunks);
    }

    private async Task<string?> TranslateSingleMyMemoryAsync(string target, string text, CancellationToken ct)
    {
        if (Encoding.UTF8.GetByteCount(text) > 480) return null;
        bool hasCjk = Regex.IsMatch(text, @"[\u3400-\u9fff]");
        var srcLang = hasCjk ? "zh-CN" : "en";
        var dstLang = target switch { "en-US" => "en", "zh-TW" => "zh-TW", _ => "zh-CN" };
        if (srcLang.Equals(dstLang, StringComparison.OrdinalIgnoreCase)) return text;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(5));
        using var req = new HttpRequestMessage(HttpMethod.Get,
            $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(text)}&langpair={srcLang}|{dstLang}");
        req.Headers.TryAddWithoutValidation("User-Agent", EraHttp.UserAgent);
        using var resp = await http.SendAsync(req, cts.Token);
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

    private static List<List<string>> PackByLimits(string[] items, int maxItems, int maxUtf8Bytes)
    {
        var batches = new List<List<string>>();
        var current = new List<string>();
        int bytes = 0;
        foreach (var item in items)
        {
            var b = Encoding.UTF8.GetByteCount(item);
            if (current.Count > 0 && (current.Count >= maxItems || bytes + b > maxUtf8Bytes))
            {
                batches.Add(current);
                current = [];
                bytes = 0;
            }
            current.Add(item);
            bytes += b;
        }
        if (current.Count > 0) batches.Add(current);
        return batches;
    }

    private static List<List<string>> PackLineMarkedBatches(string[] items, int maxUtf8Bytes)
    {
        var batches = new List<List<string>>();
        var current = new List<string>();
        foreach (var raw in items)
        {
            if (current.Count > 0 && !WebTranslationLines.CanAppend(current, raw, maxUtf8Bytes))
            {
                batches.Add(current);
                current = [];
            }
            current.Add(raw);
        }
        if (current.Count > 0) batches.Add(current);
        return batches;
    }

    public void Dispose() => _bingAuthLock.Dispose();
}

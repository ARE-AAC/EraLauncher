using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EraLauncher.Core.Infrastructure;

namespace EraLauncher.Core.Localization;

internal sealed partial class WebOnlineProviders
{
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
                        lock (map) map[batch[0]] = WebTranslationGlossary.CleanOutput(tr, target, batch[0]);
                    return;
                }

                var raw = await TranslateSingleBingAsync(auth, dst, WebTranslationLines.Join(batch), ct);
                if (WebTranslationLines.TryAlign(raw, batch.Count, out var lines))
                {
                    lock (map)
                    {
                        for (int i = 0; i < batch.Count; i++)
                            map[batch[i]] = WebTranslationGlossary.CleanOutput(lines[i], target, batch[i]);
                    }
                    return;
                }

                foreach (var src in batch)
                {
                    var tr = await TranslateSingleBingAsync(auth, dst, src, ct);
                    if (!string.IsNullOrWhiteSpace(tr))
                        lock (map) map[src] = WebTranslationGlossary.CleanOutput(tr, target, src);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested &&
                ex is HttpRequestException or OperationCanceledException or JsonException or IOException or InvalidOperationException)
            {
                System.Diagnostics.Debug.WriteLine("bing: " + ex.GetType().Name);
            }
            finally { sem.Release(); }
        });
        await Task.WhenAll(tasks);
    }

    private async Task<BingAuthToken?> GetBingAuthAsync(CancellationToken ct)
    {
        var cached = Volatile.Read(ref _bingAuth);
        if (cached != null && DateTimeOffset.UtcNow - cached.FetchedUtc < TimeSpan.FromMinutes(20))
            return cached;

        await _bingAuthLock.WaitAsync(ct);
        try
        {
            cached = Volatile.Read(ref _bingAuth);
            if (cached != null && DateTimeOffset.UtcNow - cached.FetchedUtc < TimeSpan.FromMinutes(20))
                return cached;

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(6));
            using var req = new HttpRequestMessage(HttpMethod.Get, "https://www.bing.com/translator");
            req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
            using var resp = await SendAsync(req, cts.Token);
            if (!resp.IsSuccessStatusCode) return null;
            var html = await HttpBody.TextAsync(resp.Content, 2 << 20, cts.Token);
            var m = BingAbuseRegex.Match(html);
            if (!m.Success) return null;
            var ig = BingIgRegex.Match(html);
            var acquired = new BingAuthToken(
                m.Groups["key"].Value,
                m.Groups["token"].Value,
                ig.Success ? ig.Groups["ig"].Value : "",
                DateTimeOffset.UtcNow);
            Volatile.Write(ref _bingAuth, acquired);
            return acquired;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is HttpRequestException or OperationCanceledException or IOException)
        {
            return null;
        }
        finally { _bingAuthLock.Release(); }
    }

    private async Task<string?> TranslateSingleBingAsync(BingAuthToken auth, string dst, string text, CancellationToken ct, bool retry = true)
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
        using var resp = await SendAsync(req, cts.Token);
        if ((int)resp.StatusCode is 401 or 403)
        {
            resp.Dispose();
            // A late response for an old ticket must not erase another request's refresh.
            Interlocked.CompareExchange(ref _bingAuth, null, auth);
            if (retry && await GetBingAuthAsync(ct) is { } next)
                return await TranslateSingleBingAsync(next, dst, text, ct, retry: false);
            throw new HttpRequestException("Translation ticket rejected.");
        }
        if (!resp.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await HttpBody.TextAsync(resp.Content, 2 << 20, cts.Token));
        if (doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 0 &&
            doc.RootElement[0].TryGetProperty("translations", out var trs) &&
            trs.ValueKind == JsonValueKind.Array && trs.GetArrayLength() > 0 &&
            trs[0].TryGetProperty("text", out var txt) && txt.ValueKind == JsonValueKind.String)
        {
            return txt.GetString();
        }
        return null;
    }
}

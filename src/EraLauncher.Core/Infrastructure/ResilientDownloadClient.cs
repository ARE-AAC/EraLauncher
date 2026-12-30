using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace EraLauncher.Core.Infrastructure;

internal sealed class ResilientDownloadClient(HttpClient http, int timeoutSeconds = 90)
{
    private readonly TimeSpan _timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 5, 300));
    private const long MultiChunkThresholdBytes = 4L << 20;

    internal async Task<T> DocumentAsync<T>(IEnumerable<string> urls, Func<string, T> parse, CancellationToken ct, int limit = 16 << 20)
    {
        Exception? last = null;
        foreach (var url in urls)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var buffer = new MemoryStream();
                await TransferAsync(url, buffer, limit, null, ct);
                buffer.Position = 0;
                using var reader = new StreamReader(buffer);
                return parse(await reader.ReadToEndAsync(ct));
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or IOException
                or InvalidDataException or JsonException or OperationCanceledException) { last = ex; }
        }
        throw new InvalidDataException("下载或校验失败：" + last?.Message, last);
    }

    private async Task TransferAsync(string url, Stream output, long limit, Action<long,long>? progress, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_timeout);
        using var request = new HttpRequestMessage(HttpMethod.Get, MirrorPolicy.Https(url));
        request.Headers.UserAgent.ParseAdd($"EraLauncher/{Updates.UpdateService.CurrentVersion}");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        MirrorPolicy.Https(response.RequestMessage?.RequestUri?.AbsoluteUri ?? url);
        var expected = response.Content.Headers.ContentLength;
        if (expected > limit) throw new InvalidDataException("下载文件超出声明大小。");
        await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
        var buffer = new byte[131072];
        long size = 0;
        while (await input.ReadAsync(buffer, timeout.Token) is int n && n > 0)
        {
            if ((size += n) > limit) throw new InvalidDataException("下载文件超出声明大小。");
            timeout.CancelAfter(_timeout);
            await output.WriteAsync(buffer.AsMemory(0, n), ct);
            progress?.Invoke(size, expected ?? limit);
        }
        if (expected != null && expected != size) throw new InvalidDataException("下载文件不完整。");
    }

    internal async Task DownloadAsync((string Label, string Url)[] sources, string? digest, string dest, long limit,
        int concurrency, Action<int, string?> progress, CancellationToken ct, long? exactSize = null, Action<long>? bytes = null,
        string? modrinthSha1 = null, string? modrinthSha512 = null)
    {
        for (int i = 0; i < sources.Length; i++)
        {
            var (label, url) = sources[i];
            bool hasFallback = i + 1 < sources.Length;
            string tmp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                progress(0, $"{label} · 正在连接...");
                MirrorPolicy.Https(url);
                ct.ThrowIfCancellationRequested();
                long? rangeTotal = concurrency > 1 ? await ProbeRangeSizeAsync(url, limit, ct) : null;
                if (rangeTotal is { } totalSize && totalSize >= MultiChunkThresholdBytes && concurrency > 1)
                {
                    await DownloadParallelAsync(label, url, tmp, totalSize, concurrency, progress, bytes, ct);
                }
                else
                {
                    await using var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true);
                    var overall = Stopwatch.StartNew();
                    var clock = Stopwatch.StartNew();
                    await TransferAsync(url, output, limit, (done, total) =>
                    {
                        bytes?.Invoke(done);
                        if (clock.ElapsedMilliseconds < 200 && done != total) return;
                        clock.Restart();
                        double speed = done / 1048576.0 / Math.Max(0.2, overall.Elapsed.TotalSeconds);
                        progress((int)(done * 99 / Math.Max(1, total)), $"{label} · {done / 1048576.0:F1} / {total / 1048576.0:F1} MB · {speed:F1} MB/s");
                    }, ct);
                }

                if (digest != null) progress(99, $"{label} · 正在校验 SHA-256...");
                if (exactSize != null && new FileInfo(tmp).Length != exactSize)
                    throw new InvalidDataException("文件大小不匹配。");
                if (digest != null && !await VerifySha256Async(tmp, digest, ct))
                    throw new InvalidDataException("SHA-256 不匹配，已丢弃下载文件。");

                if (modrinthSha512 != null)
                {
                    await using var file = File.OpenRead(tmp);
                    var actual = Convert.ToHexString(await SHA512.HashDataAsync(file, ct));
                    if (!actual.Equals(modrinthSha512, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("下载资源 SHA-512 校验失败。");
                }
                if (modrinthSha1 != null) await VerifyResourceAsync(tmp, modrinthSha1, ct);
                ct.ThrowIfCancellationRequested();
                File.Move(tmp, dest, overwrite: true);
                return;
            }
            catch (Exception ex) when (hasFallback && !ct.IsCancellationRequested &&
                ex is HttpRequestException or IOException or InvalidDataException or OperationCanceledException)
            {
                // Fall through to next mirror/official source.
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }
        throw new InvalidDataException("文件下载或 SHA-256 校验失败，请检查网络后重试。");
    }

    private async Task<long?> ProbeRangeSizeAsync(string url, long limit, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Range = new RangeHeaderValue(0, 0);
            using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            MirrorPolicy.Https(res.RequestMessage?.RequestUri?.AbsoluteUri ?? url);
            if (res.StatusCode != HttpStatusCode.PartialContent || res.Content.Headers.ContentRange is not { From: 0, To: 0 }) return null;
            var total = res.Content.Headers.ContentRange?.Length;
            if (total > limit) throw new InvalidDataException("下载文件超出大小限制。");
            if (total is null || total <= 0) return null;
            return total;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or IOException or OperationCanceledException)
        {
            return null;
        }
    }

    private async Task DownloadParallelAsync(string label, string url, string tmp, long totalSize, int concurrency,
        Action<int, string?> progress, Action<long>? bytes, CancellationToken ct)
    {
        int parts = Math.Clamp(concurrency, 2, 8);
        long partSize = (totalSize + parts - 1) / parts;
        long downloaded = 0;
        var sw = Stopwatch.StartNew();
        long lastEmitMs = -1000;
        var progressLock = new object();

        void ReportProgress(bool force = false)
        {
            long now = sw.ElapsedMilliseconds;
            lock (progressLock)
            {
                if (!force && now - lastEmitMs < 200) return;
                lastEmitMs = now;
                long done = Interlocked.Read(ref downloaded);
                bytes?.Invoke(done);
                int pct = (int)Math.Clamp(done * 99L / totalSize, 0, 99);
                double mbDone = done / 1048576.0;
                double mbTotal = totalSize / 1048576.0;
                double speed = done / 1048576.0 / Math.Max(0.2, sw.Elapsed.TotalSeconds);
                progress(pct, $"{label}（{parts} 线程）· {mbDone:F1} / {mbTotal:F0} MB · {speed:F1} MB/s");
            }
        }

        // Pre-allocate destination file so parallel chunks write lock-free at exact offsets.
        await using (var init = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite))
            init.SetLength(totalSize);

        using var handle = File.OpenHandle(tmp, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, FileOptions.Asynchronous);
        var tasks = new List<Task>(parts);

        for (int idx = 0; idx < parts; idx++)
        {
            long start = idx * partSize;
            if (start >= totalSize) break;
            long end = Math.Min(totalSize - 1, start + partSize - 1);
            tasks.Add(DownloadRangeWithRetryAsync(url, handle, start, end, delta =>
            {
                Interlocked.Add(ref downloaded, delta);
                ReportProgress();
            }, ct));
        }

        await Task.WhenAll(tasks);
        ReportProgress(force: true);
    }

    private async Task DownloadRangeWithRetryAsync(string url, Microsoft.Win32.SafeHandles.SafeFileHandle handle,
        long start, long end, Action<int> onBytes, CancellationToken ct)
    {
        long cursor = start;
        const int maxRetries = 4;
        for (int attempt = 0; attempt <= maxRetries; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(45));
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Range = new RangeHeaderValue(cursor, end);
                using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                MirrorPolicy.Https(res.RequestMessage?.RequestUri?.AbsoluteUri ?? url);
                var range = res.Content.Headers.ContentRange;
                if (res.StatusCode != HttpStatusCode.PartialContent || range?.From != cursor || range.To != end)
                    throw new IOException($"分片响应异常（HTTP {(int)res.StatusCode}）。");

                await using var input = await res.Content.ReadAsStreamAsync(timeout.Token);
                var buf = new byte[131072];
                while (cursor <= end)
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(45));
                    int read = await input.ReadAsync(buf, timeout.Token);
                    if (read == 0) break;
                    int toWrite = (int)Math.Min(read, end - cursor + 1);
                    await RandomAccess.WriteAsync(handle, buf.AsMemory(0, toWrite), cursor, ct);
                    cursor += toWrite;
                    onBytes(toWrite);
                }

                if (cursor > end) return;
                throw new IOException("分片下载提前断开，准备续传重试。");
            }
            catch (Exception ex) when (attempt < maxRetries && !ct.IsCancellationRequested &&
                ex is HttpRequestException or IOException or OperationCanceledException)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(400 * (attempt + 1)), ct);
            }
        }
        throw new IOException("分片下载重试耗尽。");
    }

    // This identifier is supplied by the existing Modrinth API, not an update signature.
    private static async Task VerifyResourceAsync(string path, string expected, CancellationToken ct)
    {
        await using var input = File.OpenRead(path);
#pragma warning disable CA5350 // Modrinth protocol compatibility only
        var actual = Convert.ToHexString(await SHA1.HashDataAsync(input, ct));
#pragma warning restore CA5350
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("下载资源 SHA-1 校验失败。");
    }

    private static async Task<bool> VerifySha256Async(string path, string expectedHex, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 262144, true);
        var hash = await SHA256.HashDataAsync(stream, ct);
        return Convert.ToHexString(hash).Equals(expectedHex, StringComparison.OrdinalIgnoreCase);
    }
}

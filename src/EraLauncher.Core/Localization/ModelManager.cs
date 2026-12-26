using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using EraLauncher.Core.Config;

namespace EraLauncher.Core.Localization;

public record ModelStatus(string ModelPath, string ServerPath, bool HasModel, bool HasServer, bool Ready);

public sealed class ModelManager(AppPaths paths, HttpClient http)
{
    private const string Model = "HY-MT1.5-1.8B-Q4_K_M.gguf";
    private const string ModelHash = "4383ac0c3c8e476de98ff979c2a3f069f8c4fb385e7860cf2d28da896cc477c7";
    private const string ModelScopeUrl = "https://www.modelscope.cn/models/Tencent-Hunyuan/HY-MT1.5-1.8B-GGUF/resolve/master/" + Model;
    private const string ServerUrl = "https://github.com/ggml-org/llama.cpp/releases/download/b13721/llama-b13721-bin-win-cpu-x64.zip";
    private const string ServerHash = "70a96c31253011ed1950834ecb530e59a69054539a57d09ac87f83ca1ceea9a4";
    private const long MultiChunkThresholdBytes = 16L << 20;
    private string Root => LocalFiles.Child(paths.DataRoot, "translation-models");
    private string ServerDir => LocalFiles.Child(Root, "llama-b13721");
    private static bool Local(string p) => Path.IsPathFullyQualified(p) && !p.StartsWith(@"\\") && File.Exists(p);

    public ModelStatus Status(LauncherConfig cfg)
    {
        string model = string.IsNullOrWhiteSpace(cfg.TranslationModelPath) ? Path.Combine(Root, Model) : cfg.TranslationModelPath;
        string exe = string.IsNullOrWhiteSpace(cfg.TranslationServerPath) ? Path.Combine(ServerDir, "llama-server.exe") : cfg.TranslationServerPath;
        bool hasModel = model.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) && Local(model);
        bool hasServer = Path.GetFileName(exe).Equals("llama-server.exe", StringComparison.OrdinalIgnoreCase) && Local(exe);
        return new(model, exe, hasModel, hasServer, hasModel && hasServer && cfg.TranslationEngine != "dictionary");
    }

    public Task<ModelStatus> InstallAsync(LauncherConfig cfg, Action<string, int> report, CancellationToken ct)
        => InstallAsync(cfg, (stage, percent, _) => report(stage, percent), ct);

    public async Task<ModelStatus> InstallAsync(LauncherConfig cfg, Action<string, int, string?> report, CancellationToken ct)
    {
        var state = Status(cfg);
        var official = cfg.MirrorSource == "official";
        var chunks = Math.Clamp(cfg.DownloadConcurrency / 2, 4, 8);
        if (!state.HasModel && !string.IsNullOrWhiteSpace(cfg.TranslationModelPath) ||
            !state.HasServer && !string.IsNullOrWhiteSpace(cfg.TranslationServerPath))
            throw new InvalidOperationException("自定义路径无效，请重新选择或恢复默认路径。");
        Directory.CreateDirectory(Root);
        if (!state.HasServer)
        {
            string archive = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".zip");
            string stage = archive + ".stage";
            try
            {
                var serverSources = official
                    ? new[] { ("GitHub", ServerUrl) }
                    : new[] { ("gh-proxy 镜像", "https://gh-proxy.com/" + ServerUrl), ("GitHub", ServerUrl) };
                await FetchAsync(serverSources, ServerHash, archive, 256L << 20, chunks,
                    (p, detail) => report("下载 llama.cpp CPU 引擎", p / 10, detail), ct);
                Directory.CreateDirectory(stage);
                using var zip = ZipFile.OpenRead(archive);
                long left = 768L << 20;
                foreach (var entry in zip.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (entry.Name != "llama-server.exe" && !entry.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                        && !entry.Name.StartsWith("LICENSE", StringComparison.OrdinalIgnoreCase)) continue;
                    if ((left -= entry.Length) < 0) throw new InvalidDataException("引擎解压大小异常。");
                    entry.ExtractToFile(LocalFiles.Child(stage, entry.Name));
                }
                if (!File.Exists(Path.Combine(stage, "llama-server.exe"))) throw new InvalidDataException("缺少 llama-server.exe。");
                ct.ThrowIfCancellationRequested();
                Directory.Move(stage, ServerDir);
            }
            finally
            {
                File.Delete(archive);
                if (Directory.Exists(stage)) Directory.Delete(stage, true);
            }
        }
        if (!state.HasModel)
        {
            var suffix = "/tencent/HY-MT1.5-1.8B-GGUF/resolve/main/" + Model;
            var modelSources = official
                ? new[] { ("HuggingFace", "https://huggingface.co" + suffix) }
                : new[]
                {
                    ("魔搭 ModelScope", ModelScopeUrl),
                    ("hf-mirror 镜像", "https://hf-mirror.com" + suffix),
                    ("HuggingFace", "https://huggingface.co" + suffix)
                };
            await FetchAsync(modelSources, ModelHash, state.ModelPath, 1133080512, chunks,
                (p, detail) => report("下载 HY-MT1.5 · Q4_K_M", 10 + p * 89 / 100, detail), ct);
        }
        return Status(cfg);
    }

    public async Task FetchAsync((string Label, string Url)[] sources, string digest, string dest, long limit,
        int concurrency, Action<int, string?> progress, CancellationToken ct)
    {
        for (int i = 0; i < sources.Length; i++)
        {
            var (label, url) = sources[i];
            bool hasFallback = i + 1 < sources.Length;
            string tmp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                progress(0, $"{label} · 正在连接...");
                long? rangeTotal = await ProbeRangeSizeAsync(url, limit, ct);
                if (rangeTotal is { } totalSize && totalSize >= MultiChunkThresholdBytes && concurrency > 1)
                {
                    await DownloadParallelAsync(label, url, tmp, totalSize, concurrency, progress, ct);
                }
                else
                {
                    await DownloadSingleStreamAsync(label, url, tmp, limit, progress, ct);
                }

                progress(99, $"{label} · 正在校验 SHA-256...");
                if (!await VerifySha256Async(tmp, digest, ct))
                    throw new InvalidDataException("SHA-256 不匹配，已丢弃下载文件。");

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
        throw new InvalidDataException("模型下载或 SHA-256 校验失败，请检查网络后重试。");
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
            if (res.StatusCode != HttpStatusCode.PartialContent) return null;
            var total = res.Content.Headers.ContentRange?.Length;
            if (total is null || total <= 0 || total > limit) return null;
            return total;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or IOException or OperationCanceledException)
        {
            return null;
        }
    }

    private async Task DownloadParallelAsync(string label, string url, string tmp, long totalSize, int concurrency,
        Action<int, string?> progress, CancellationToken ct)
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
                if (!force && now - lastEmitMs < 250) return;
                lastEmitMs = now;
                long done = Interlocked.Read(ref downloaded);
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
                if (res.StatusCode != HttpStatusCode.PartialContent)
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

    private async Task DownloadSingleStreamAsync(string label, string url, string tmp, long limit,
        Action<int, string?> progress, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        using var res = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        res.EnsureSuccessStatusCode();
        long size = res.Content.Headers.ContentLength ?? limit;
        if (size <= 0 || size > limit) throw new InvalidDataException("安装文件大小异常。");

        var sw = Stopwatch.StartNew();
        long lastEmitMs = -1000;
        await using var input = await res.Content.ReadAsStreamAsync(timeout.Token);
        await using var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 131072, true);
        var buf = new byte[131072];
        long total = 0;
        int count;
        while ((count = await input.ReadAsync(buf, timeout.Token)) != 0)
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(90));
            total += count;
            if (total > limit) throw new InvalidDataException("下载超过大小上限。");
            await output.WriteAsync(buf.AsMemory(0, count), ct);
            long now = sw.ElapsedMilliseconds;
            if (now - lastEmitMs >= 250 || total == size)
            {
                lastEmitMs = now;
                int pct = (int)Math.Clamp(total * 99L / size, 0, 99);
                double speed = total / 1048576.0 / Math.Max(0.2, sw.Elapsed.TotalSeconds);
                progress(pct, $"{label} · {total / 1048576.0:F1} / {size / 1048576.0:F0} MB · {speed:F1} MB/s");
            }
        }
    }

    private static async Task<bool> VerifySha256Async(string path, string expectedHex, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 262144, true);
        var hash = await SHA256.HashDataAsync(stream, ct);
        return Convert.ToHexString(hash).Equals(expectedHex, StringComparison.OrdinalIgnoreCase);
    }
}

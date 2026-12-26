using System.IO.Compression;
using System.Security.Cryptography;
using EraLauncher.Core.Config;

namespace EraLauncher.Core.Localization;

public record ModelStatus(string ModelPath, string ServerPath, bool HasModel, bool HasServer, bool Ready);

public sealed class ModelManager(AppPaths paths, HttpClient http)
{
    private const string Model = "HY-MT1.5-1.8B-Q4_K_M.gguf";
    private const string ModelHash = "4383ac0c3c8e476de98ff979c2a3f069f8c4fb385e7860cf2d28da896cc477c7";
    private const string ServerUrl = "https://github.com/ggml-org/llama.cpp/releases/download/b13721/llama-b13721-bin-win-cpu-x64.zip";
    private const string ServerHash = "70a96c31253011ed1950834ecb530e59a69054539a57d09ac87f83ca1ceea9a4";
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

    public async Task<ModelStatus> InstallAsync(LauncherConfig cfg, Action<string, int> report, CancellationToken ct)
    {
        var state = Status(cfg);
        var official = cfg.MirrorSource == "official";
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
                await FetchAsync(ServerUrl, official ? null : "https://gh-proxy.com/" + ServerUrl, ServerHash, archive,
                    256L << 20, p => report("下载 llama.cpp CPU 引擎", p / 10), ct);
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
            await FetchAsync("https://huggingface.co" + suffix, official ? null : "https://hf-mirror.com" + suffix,
                ModelHash, state.ModelPath, 1133080512, p => report("下载 HY-MT1.5 · Q4_K_M", 10 + p * 89 / 100), ct);
        }
        return Status(cfg);
    }

    private async Task FetchAsync(string official, string? mirror, string digest, string dest, long limit,
        Action<int> progress, CancellationToken ct)
    {
        foreach (string url in mirror == null ? [official] : new[] { mirror, official })
        {
            string tmp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(90));
                using var res = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                res.EnsureSuccessStatusCode();
                long size = res.Content.Headers.ContentLength ?? limit;
                if (size <= 0 || size > limit) throw new InvalidDataException("安装文件大小异常。");
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using var input = await res.Content.ReadAsStreamAsync(timeout.Token);
                await using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true))
                {
                    var buf = new byte[131072];
                    long total = 0;
                    int count, last = -1;
                    while ((count = await input.ReadAsync(buf, timeout.Token)) != 0)
                    {
                        timeout.CancelAfter(TimeSpan.FromSeconds(90));
                        total += count;
                        if (total > limit) throw new InvalidDataException("下载超过大小上限。");
                        hash.AppendData(buf, 0, count);
                        await output.WriteAsync(buf.AsMemory(0, count), ct);
                        int percent = (int)(100 * total / size);
                        if (percent != last) progress(last = percent);
                    }
                }
                if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(digest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("SHA-256 不匹配，已丢弃下载文件。");
                ct.ThrowIfCancellationRequested();
                File.Move(tmp, dest);
                return;
            }
            catch (Exception ex) when (url != official && !ct.IsCancellationRequested &&
                ex is HttpRequestException or IOException or InvalidDataException or OperationCanceledException) { }
            finally { File.Delete(tmp); }
        }
    }
}

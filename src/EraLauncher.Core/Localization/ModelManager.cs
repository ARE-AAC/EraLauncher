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
    private string Root => LocalFiles.Child(paths.DataRoot, "translation-models");
    private string ServerDir => LocalFiles.Child(Root, "llama-b13721");
    private static bool Local(string p) => Path.IsPathFullyQualified(p) && !p.StartsWith(@"\\", StringComparison.Ordinal) && File.Exists(p);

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
                var serverSources = MirrorPolicy.Sources(ServerUrl, cfg.MirrorSource)
                    .Select(url => (url == ServerUrl ? "GitHub" : "国内镜像", url)).ToArray();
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

    internal Task FetchAsync((string Label, string Url)[] sources, string digest, string dest, long limit,
        int concurrency, Action<int, string?> progress, CancellationToken ct)
        => new ResilientDownloadClient(http).DownloadAsync(sources, digest, dest, limit, concurrency, progress, ct);
}

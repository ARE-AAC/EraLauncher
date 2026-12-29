using System.Diagnostics;
using System.Text.Json;
using EraLauncher.Core.Composition;
using EraLauncher.Core.Localization;
using EraLauncher.Core.Shaders;

namespace EraLauncher.Core.Bridge.Modules;

internal sealed class ShadersAndLocalizationRpcModule : RpcModule
{
    internal ShadersAndLocalizationRpcModule(EraServices services) : base(services)
    {
        RegisterGroup(ExecuteShaderAsync,
            "shaders.list", "shaders.inspect", "shaders.saveConfig",
            "shaders.resetConfig", "shaders.setActive", "shaders.syncChinese", "shaders.restoreOriginal");
        RegisterGroup(ExecuteLocalizationAsync,
            "i18n.status", "i18n.cancel", "i18n.downloadModel",
            "i18n.syncCommunity", "i18n.scanInstanceMods", "i18n.translateMod",
            "i18n.translateInstanceMods", "i18n.translateShader");
    }

    private readonly object _jobLock = new();
    private CancellationTokenSource? _job;

    public bool CancelLocalization()
    {
        lock (_jobLock)
        {
            _job?.Cancel();
            return _job != null;
        }
    }


    private async Task<object> ExecuteShaderAsync(string method, JsonElement p, CancellationToken ct)
    {
        var game = (await InstanceAsync(p, ct)).GameDir;
        var service = Services.Shaders;
        string name = GetStr(p, "name") ?? "";
        string? revision = GetStr(p, "revision");
        return method switch
        {
            "shaders.list" => service.List(game),
            "shaders.inspect" => service.Inspect(game, name),
            "shaders.saveConfig" => service.Save(game, name,
                p.TryGetProperty("changes", out var changes) ? changes.Deserialize<Dictionary<string, string>>() : null,
                GetStr(p, "profile"), revision),
            "shaders.resetConfig" => service.Reset(game, name, revision),
            "shaders.setActive" => new { active = service.Activate(game, name) },
            "shaders.syncChinese" => service.Sync(game, name),
            "shaders.restoreOriginal" => service.Restore(game, name),
            _ => throw new NotSupportedException(method)
        };
    }

    private async Task<object> ExecuteLocalizationAsync(string method, JsonElement p, CancellationToken ct)
    {
        if (method == "i18n.cancel")
            return new { cancelled = CancelLocalization() };
        var cfg = await Services.Config.LoadAsync(ct);
        var manager = Services.Models;
        var status = manager.Status(cfg);
        if (method == "i18n.status") return status;
        using var job = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (_jobLock)
        {
            if (_job != null) throw new InvalidOperationException("已有汉化任务正在进行。");
            _job = job;
        }
        void Progress(string stage, int percent, string? detail = null, TranslationProgress? counts = null)
            => Services.Emit("task.progress", new { job = "i18n", stage, percent, detail, counts });
        void Update(TranslationProgress t) => Progress("本地离线汉化", t.Processed * 99 / Math.Max(1, t.Total),
            $"Tier 1 命中 {t.Tier1} · Tier 2 已译 {t.Tier2} · 缓存 {t.Cached} · {t.Processed}/{t.Total}", t);
        try
        {
            var token = job.Token;
            Progress(method == "i18n.downloadModel" ? "准备离线模型" : "扫描本地语言表", 0);
            if (method == "i18n.downloadModel")
                return await manager.InstallAsync(cfg, (stage, percent, detail) => Progress(stage, percent, detail), token);
            var inst = await InstanceAsync(p, token);
            var targetLang = GetStr(p, "targetLang") ?? "zh_cn";
            var includeResourcePacks = GetBool(p, "includeResourcePacks") ?? true;
            if (method == "i18n.scanInstanceMods")
                return NonDestructiveResourcePackWriter.Scan(inst.GameDir, targetLang, includeResourcePacks, token);
            var catalog = Services.Community;
            if (method == "i18n.syncCommunity")
            {
                var domains = NonDestructiveResourcePackWriter.Scan(inst.GameDir, token).Where(m => m.Missing > 0).Select(m => m.Domain);
                Progress("读取 CFPA 社区索引", 1);
                return new { synced = await catalog.SyncAsync(inst.McVersion, domains, cfg.MirrorSource,
                    (done, total) => Progress("同步社区词库", done * 99 / total, $"{done}/{total}"), token) };
            }
            if (method == "i18n.translateShader" && Services.Launch.IsRunning(inst.Id))
                throw new InvalidOperationException("请先退出当前游戏再翻译光影。");
            using var sidecar = status.Ready ? new LlamaSidecar(status) : null;
            using var onCancel = token.Register(() => sidecar?.Stop());
            var service = Services.Translation(sidecar);
            string RequiredName() => GetStr(p, "name") ?? throw new ArgumentException("请选择需要翻译的资源。");
            return method switch
            {
                "i18n.translateMod" => await service.TranslateModsAsync(inst, RequiredName(), targetLang, includeResourcePacks, Update, token),
                "i18n.translateInstanceMods" => await service.TranslateModsAsync(inst, null, targetLang, includeResourcePacks, Update, token),
                "i18n.translateShader" => await service.TranslateShaderAsync(inst.GameDir, RequiredName(), targetLang, Update, token),
                _ => throw new NotSupportedException(method)
            };
        }
        catch (OperationCanceledException) when (job.IsCancellationRequested) { throw new OperationCanceledException("已取消汉化任务。"); }
        finally
        {
            Progress("结束", 100);
            lock (_jobLock) _job = null;
        }
    }
}

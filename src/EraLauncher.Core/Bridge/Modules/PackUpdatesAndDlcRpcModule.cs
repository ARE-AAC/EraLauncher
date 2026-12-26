using System.Text.Json;
using EraLauncher.Core.Composition;
using EraLauncher.Core.PackUpdates;

namespace EraLauncher.Core.Bridge.Modules;

internal sealed class PackUpdatesAndDlcRpcModule : RpcModule
{
    internal PackUpdatesAndDlcRpcModule(EraServices services) : base(services)
    {
        RegisterGroup(ExecutePackAsync,
            "packUpdate.bind", "packUpdate.unbind", "packUpdate.check",
            "packUpdate.apply", "packUpdate.installFromManifest", "packUpdate.listBackups",
            "packUpdate.rollback", "packUpdate.cancel", "packUpdate.featured",
            "dlc.list", "dlc.syncCatalog", "dlc.enable",
            "dlc.disable", "dlc.bindSave", "dlc.listVault",
            "packPublish.buildManifest", "packPublish.buildDlc");
    }

    internal bool Busy => _packJob != null;
    private readonly object _packLock = new();
    private volatile CancellationTokenSource? _packJob;

    public bool CancelPackTask()
    {
        lock (_packLock)
        {
            _packJob?.Cancel();
            return _packJob != null;
        }
    }

    private async Task<object> ExecutePackAsync(string method, JsonElement p, CancellationToken ct)
    {
        if (method == "packUpdate.cancel") return new { cancelled = CancelPackTask() };
        if (method == "packUpdate.featured")
            return await Services.Featured.GetAsync(GetBool(p, "forceRefresh") == true, ct);
        var service = Services.Packs;
        var dlc = Services.Dlc;
        string Required(string key) => GetStr(p, key) ?? throw new ArgumentException("缺少参数：" + key);
        string[]? Worlds() => p.TryGetProperty("worlds", out var value) ? value.Deserialize<string[]>() : null;
        var id = GetStr(p, "instanceId") ?? "";
        if (method == "packUpdate.check" && GetBool(p, "summaryOnly") == true) return await service.PeekAsync(id, ct);
        if (method == "packUpdate.check") return await service.CheckAsync(id, ct);
        if (method == "packUpdate.listBackups") return await service.ListBackups(id, ct);
        if (method == "dlc.list") return await dlc.ListAsync(id, ct);
        if (method == "dlc.listVault") return (await dlc.ListAsync(id, ct)).Vault;
        using var job = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (_packLock)
        {
            if (_packJob != null) throw new InvalidOperationException("已有整合包任务在进行中。");
            if (Services.Launch.IsRunning(id)) throw new InvalidOperationException("请先退出该实例的游戏，再操作整合包或 DLC。");
            _packJob = job;
        }
        void Progress(PackProgress t) => Services.Emit("task.progress",
            new { job = "pack", t.Stage, t.Percent, t.Detail });
        var token = job.Token;
        try
        {
            Progress(new("正在处理整合包", 1));
            switch (method)
            {
                case "packUpdate.bind": return await service.BindAsync(id, Required("source"), token);
                case "packUpdate.unbind": return await service.UnbindAsync(id, token);
                case "packUpdate.apply": return await service.ApplyAsync(id, Required("fingerprint"), Progress, token);
                case "packUpdate.installFromManifest": return await service.InstallFromManifestAsync(Required("source"), Progress, token);
                case "packUpdate.rollback": return await service.RollbackAsync(id, Required("backupId"), token);
                case "dlc.syncCatalog": return await dlc.SyncCatalogAsync(id, token);
                case "dlc.enable": return await dlc.EnableAsync(id, Required("dlcId"), Worlds(), Progress, token);
                case "dlc.disable": return await dlc.DisableAsync(id, Required("dlcId"), Worlds(), token);
                case "dlc.bindSave": return await dlc.BindSaveAsync(id, Required("dlcId"), Required("world"), token);
                case "packPublish.buildManifest":
                case "packPublish.buildDlc":
                {
                    var r = p.Deserialize<PublishRequest>(EraJson.Web) ?? throw new ArgumentException("缺少发包参数。");
                    if (!string.IsNullOrEmpty(id))
                    {
                        var i = await InstanceAsync(p, token);
                        r = r with { Input = i.GameDir, McVersion = i.McVersion, LoaderType = i.LoaderType, LoaderVersion = i.LoaderVersion };
                    }
                    var publisher = Services.Publisher;
                    return method == "packPublish.buildDlc" ? publisher.BuildDlc(r, Progress, token)
                        : await publisher.BuildManifestAsync(r, Progress, token);
                }
                default: throw new NotSupportedException(method);
            }
        }
        catch (OperationCanceledException) when (job.IsCancellationRequested) { throw new OperationCanceledException("已取消整合包任务。"); }
        finally
        {
            lock (_packLock) _packJob = null;
            Progress(new("完成", 100));
        }
    }
}

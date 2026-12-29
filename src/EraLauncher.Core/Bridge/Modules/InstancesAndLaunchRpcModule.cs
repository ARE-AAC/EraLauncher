using System.Diagnostics;
using System.Text.Json;
using EraLauncher.Core.Composition;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;
using EraLauncher.Core.Maintenance;

namespace EraLauncher.Core.Bridge.Modules;

internal sealed class InstancesAndLaunchRpcModule : RpcModule
{
    internal InstancesAndLaunchRpcModule(EraServices services, PackUpdatesAndDlcRpcModule packs) : base(services)
    {
        Register("instances.list", async (p, ct) =>
        {
            return await Services.Instances.ListAsync(ct);
        });
        Register("instances.create", async (p, ct) =>
        {
            var req = JsonSerializer.Deserialize<CreateInstanceRequest>(p.GetRawText(), EraJson.Web)
                ?? throw new ArgumentException("无效的创建实例参数。");
            return await Services.Instances.CreateAsync(req, ct);
        });
        Register("instances.adopt", async (p, ct) =>
        {
            return await Services.Instances.AdoptExternalDirectoryAsync(GetStr(p, "path") ?? "", GetStr(p, "customName"), ct);
        });
        Register("instances.update", async (p, ct) =>
        {
            var id = GetStr(p, "id") ?? "";
            var patch = JsonSerializer.Deserialize<InstanceSettingsPatch>(p.GetRawText(), EraJson.Web) ?? new InstanceSettingsPatch();
            return await Services.Instances.UpdateSettingsAsync(id, patch, ct);
        });
        Register("instances.delete", async (p, ct) =>
        {
            var id = GetStr(p, "id") ?? "";
            if (packs.Busy) throw new InvalidOperationException("请等待整合包任务完成后再移除实例。");
            if (Services.Launch.IsRunning(id)) throw new InvalidOperationException("请先关闭正在运行的游戏实例。");
            await Services.Instances.DeleteAsync(id, GetBool(p, "deleteDiskFiles") ?? false, ct);
            return new { deleted = true };
        });
        Register("instances.inspectStorage", async (p, ct) =>
        {
            var inst = await Services.Instances.GetAsync(GetStr(p, "id") ?? "", ct)
                ?? throw new KeyNotFoundException("实例不存在。");
            return Services.InstanceMaintenance.InspectStorage(inst);
        });
        Register("instances.uninstall", async (p, ct) =>
        {
            var id = GetStr(p, "id") ?? "";
            if (packs.Busy) throw new InvalidOperationException("请等待整合包任务完成后再卸载实例。");
            if (Services.Launch.IsRunning(id)) throw new InvalidOperationException("请先关闭正在运行的游戏实例，再执行卸载。");
            var deleteDisk = GetBool(p, "deleteDiskFiles") ?? false;
            var backupPath = GetStr(p, "backupSavesPath");
            return await Services.InstanceMaintenance.UninstallAsync(id, deleteDisk, backupPath, ct);
        });
        Register("instances.contentList", async (p, ct) =>
        {
            var inst = await Services.Instances.GetAsync(GetStr(p, "instanceId") ?? "", ct)
                ?? throw new KeyNotFoundException("实例不存在。");
            return InstanceMaintenanceService.ListContent(inst, GetStr(p, "kind") ?? "mod");
        });
        Register("instances.inspectMod", async (p, ct) =>
        {
            var inst = await Services.Instances.GetAsync(GetStr(p, "instanceId") ?? "", ct)
                ?? throw new KeyNotFoundException("实例不存在。");
            return await InstanceMaintenanceService.InspectModAsync(inst, GetStr(p, "name") ?? "", Services.DownloadHttp, ct);
        });
        Register("instances.contentToggle", async (p, ct) =>
        {
            var id = GetStr(p, "instanceId") ?? "";
            if (Services.Launch.IsRunning(id)) throw new InvalidOperationException("游戏运行中无法切换 Mod，请先退出游戏。");
            var inst = await Services.Instances.GetAsync(id, ct) ?? throw new KeyNotFoundException("实例不存在。");
            return InstanceMaintenanceService.ToggleContent(
                inst,
                GetStr(p, "kind") ?? "mod",
                GetStr(p, "name") ?? "",
                GetBool(p, "enabled") ?? true);
        });
        Register("instances.contentDelete", async (p, ct) =>
        {
            var id = GetStr(p, "instanceId") ?? "";
            if (packs.Busy) throw new InvalidOperationException("请等待整合包任务完成后再删除内容。");
            if (Services.Launch.IsRunning(id)) throw new InvalidOperationException("游戏运行中无法卸载内容，请先退出游戏。");
            var inst = await Services.Instances.GetAsync(id, ct) ?? throw new KeyNotFoundException("实例不存在。");
            var freed = InstanceMaintenanceService.DeleteContent(
                inst,
                GetStr(p, "kind") ?? "mod",
                GetStr(p, "name") ?? "");
            return new { deleted = true, freedBytes = freed };
        });
        Register("instances.openFolder", async (p, ct) =>
        {
            var inst = await Services.Instances.GetAsync(GetStr(p, "id") ?? "", ct)
                ?? throw new KeyNotFoundException("实例不存在。");
            var folder = inst.GameDir;
            if (GetStr(p, "folder") == "saves")
                folder = Directory.CreateDirectory(LocalFiles.Child(folder, "saves")).FullName;
            if (Directory.Exists(folder))
            {
                var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
                psi.ArgumentList.Add(Path.GetFullPath(folder));
                Process.Start(psi);
            }
            return new { opened = folder };
        });
        Register("java.scan", async (p, ct) =>
        {
            return await Services.Java.ScanLocalJavasAsync(ct);
        });
        Register("java.download", async (p, ct) =>
        {
            var major = GetInt(p, "majorVersion") ?? 21;
            var prog = new Progress<TransferProgress>(tp => Services.Emit("task.progress", tp));
            return await Services.Java.DownloadTemurinAsync(major, prog, ct);
        });
        Register("launch.start", async (p, ct) =>
        {
            if (packs.Busy) throw new InvalidOperationException("请等待整合包任务完成再启动游戏。");
            var instId = GetStr(p, "instanceId") ?? "";
            var accId = GetStr(p, "accountId") ?? "";
            var inst = await Services.Instances.GetAsync(instId, ct) ?? throw new KeyNotFoundException("未找到选中的游戏实例。");
            var acc = (await Services.Accounts.LoadAllAsync(ct)).FirstOrDefault(a => a.Id.Equals(accId, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("请先在右上角或首页添加并选择一个玩家账号。");

            var cfg = await Services.Config.LoadAsync(ct);
            var launchProg = new Progress<LaunchProgress>(lp => Services.Emit("launch.progress", lp));
            var liveLines = new List<string>();
            var handle = await Services.Launch.LaunchAsync(inst, acc, new LaunchOptions
            {
                QuickPlaySingleplayerWorld = GetStr(p, "world"),
                QuickPlayMultiplayerAddress = GetStr(p, "server")
            }, launchProg, line =>
            {
                lock (liveLines)
                {
                    liveLines.Add(line);
                    if (liveLines.Count > 240) liveLines.RemoveAt(0);
                }
                Services.Emit("launch.log", new { instanceId = instId, line });
            }, exitCode =>
            {
                if (exitCode != 0 && cfg.AutoOpenCrashAnalyzer)
                {
                    List<string> snapshot;
                    lock (liveLines) { snapshot = liveLines.ToList(); }
                    var report = Services.CrashAnalyzer.AnalyzeInstance(inst, exitCode, snapshot);
                    Services.Emit("launch.crashed", report);
                }
            }, ct);

            await Services.Instances.MarkPlayedAsync(instId, ct);
            if (string.Equals(cfg.LauncherActionAfterLaunch, "minimize", StringComparison.OrdinalIgnoreCase))
            {
                Services.Dialogs.WindowCommand?.Invoke("minimize");
            }
            return handle;
        });
        Sync("launch.stop", p =>
        {
            return new { stopped = Services.Launch.StopInstance(GetStr(p, "instanceId") ?? "") };
        });
    }
}

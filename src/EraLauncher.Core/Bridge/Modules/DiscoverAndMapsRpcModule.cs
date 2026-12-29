using System.Text.Json;
using EraLauncher.Core.Composition;
using EraLauncher.Core.Discover;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;
using EraLauncher.Core.Modpacks;

namespace EraLauncher.Core.Bridge.Modules;

internal sealed class DiscoverAndMapsRpcModule : RpcModule
{
    internal DiscoverAndMapsRpcModule(EraServices services) : base(services)
    {
        Register("discover.versions", async (p, ct) =>
        {
            var cfg = await Services.Config.LoadAsync(ct);
            var preferOfficial = string.Equals(cfg.MirrorSource, "official", StringComparison.OrdinalIgnoreCase);
            return await Services.Discover.GetMinecraftVersionManifestAsync(GetBool(p, "forceRefresh") ?? false, preferOfficial, ct);
        });
        Register("discover.search", async (p, ct) =>
        {
            var q = JsonSerializer.Deserialize<DiscoverSearchQuery>(p.GetRawText(), EraJson.Web) ?? new DiscoverSearchQuery();
            return await Services.Discover.SearchModrinthAsync(q, ct);
        });
        Register("discover.downloadResource", async (p, ct) =>
        {
            var instId = GetStr(p, "instanceId") ?? "";
            var inst = await Services.Instances.GetAsync(instId, ct) ?? throw new KeyNotFoundException("请先创建或选择一个目标游戏实例后再下载资源。");
            var prog = new Progress<TransferProgress>(tp => Services.Emit("task.progress", tp));
            using var lease = Services.Launch.ReserveInstall(inst);
            return await Services.Discover.DownloadResourceToInstanceAsync(
                GetStr(p, "projectId") ?? "",
                GetStr(p, "channel") ?? "mod",
                inst,
                Services.DownloadHttp,
                prog,
                ct);
        });
        Register("discover.installVersion", async (p, ct) =>
        {
            var mcVer = GetStr(p, "mcVersion") ?? throw new ArgumentException("缺少 MC 版本号。");
            var name = GetStr(p, "name") ?? $"Minecraft {mcVer}";
            var loaderStr = GetStr(p, "loaderType") ?? "Vanilla";
            if (!Enum.TryParse<ModLoaderType>(loaderStr, true, out var loaderType)) loaderType = ModLoaderType.Vanilla;
            var inst = await Services.Instances.CreateAsync(new CreateInstanceRequest
            {
                Name = name,
                McVersion = mcVer,
                LoaderType = loaderType,
                LoaderVersion = GetStr(p, "loaderVersion"),
                MemoryMb = GetInt(p, "memoryMb") ?? 5120
            }, ct);
            var lp = new Progress<LaunchProgress>(x => Services.Emit("task.progress", new TransferProgress(x.Stage, x.Percent, Detail: x.Detail)));
            await Services.Launch.InstallLoaderIfNeededAsync(inst, lp, ct);
            return inst;
        });
        Register("discover.links", async (p, ct) =>
        {
            return await Services.Discover.GetProjectFullLinksAsync(
                GetStr(p, "projectId") ?? "",
                GetStr(p, "slug") ?? "",
                GetStr(p, "title") ?? "",
                GetStr(p, "channel") ?? "mod",
                ct);
        });
        Register("discover.installModpack", async (p, ct) =>
        {
            var progress = new Progress<TransferProgress>(tp => Services.Emit("task.progress", tp));
            var archive = await Services.Discover.DownloadPackAsync(GetStr(p, "projectId") ?? "",
                GetStr(p, "mcVersion"), GetStr(p, "loader"), Services.Paths.CacheDir, Services.DownloadHttp, progress, ct);
            try
            {
                var options = new ImportOptions { CustomInstanceName = GetStr(p, "customName") };
                return await Services.Importer.ImportAsync(archive, options, progress, ct);
            }
            finally { File.Delete(archive); }
        });
        Register("maps.featured", async (p, ct) => await Services.Maps.FeaturedAsync(GetBool(p, "forceRefresh") == true, ct));
        Register("maps.searchOnline", async (p, ct) =>
        {
            var query = p.ValueKind == JsonValueKind.Object
                ? p.Deserialize<Maps.OnlineMapQuery>(EraJson.Web) ?? new Maps.OnlineMapQuery()
                : new Maps.OnlineMapQuery();
            return await Services.OnlineMaps.SearchAsync(query, ct);
        });
        Register("maps.onlineFiles", async (p, ct) =>
            await Services.OnlineMaps.ListFilesAsync(GetInt(p, "mapId") ?? 0, GetStr(p, "gameVersion"), ct));
        Register("maps.listInstalled", async (p, ct) => Maps.MapArchiveInstaller.List((await InstanceAsync(p, ct)).GameDir, ct));
        Register("maps.importZip", async (p, ct) =>
        {
            var instance = await WritableInstanceAsync(p, ct);
            return Services.Worlds.Install(instance.GameDir, GetStr(p, "path") ?? "", GetStr(p, "name"), ct);
        });
        Register("maps.installFromUrl", async (p, ct) =>
        {
            var instance = await WritableInstanceAsync(p, ct);
            var request = p.Deserialize<Maps.MapDownload>(EraJson.Web) ?? throw new ArgumentException("缺少地图地址。");
            return await Services.Maps.InstallAsync(Services.Worlds, instance.GameDir, request, ct);
        });
        Register("maps.backupWorld", async (p, ct) =>
        {
            var instance = await WritableInstanceAsync(p, ct);
            return Maps.MapArchiveInstaller.Backup(instance.GameDir, GetStr(p, "world") ?? "", GetStr(p, "outputPath") ?? "", ct);
        });
    }

    private async Task<EraInstance> WritableInstanceAsync(JsonElement p, CancellationToken ct)
    {
        var instance = await InstanceAsync(p, ct);
        if (Services.Launch.IsRunning(instance.Id)) throw new InvalidOperationException("请先退出该实例再操作存档。");
        return instance;
    }
}

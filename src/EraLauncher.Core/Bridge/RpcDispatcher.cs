using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using EraLauncher.Core.Auth;
using EraLauncher.Core.Config;
using EraLauncher.Core.Diagnostics;
using EraLauncher.Core.Discover;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;
using EraLauncher.Core.Modpacks;
using EraLauncher.Core.Multiplayer;
using EraLauncher.Core.News;
using EraLauncher.Core.Skins;
using EraLauncher.Core.Updates;

namespace EraLauncher.Core.Bridge;

public sealed record NativeDialogHooks
{
    public Func<string, string, Task<string?>>? PickFileAsync { get; init; }
    public Func<string, Task<string?>>? PickFolderAsync { get; init; }
    public Func<string, string, string, Task<string?>>? SaveFileAsync { get; init; }
    public Action<string>? WindowCommand { get; init; }
}

public sealed partial class RpcDispatcher
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly AppPaths _paths;
    private readonly ConfigStore _config;
    private readonly InstanceManager _instances;
    private readonly AccountStore _accounts;
    private readonly AuthService _auth;
    private readonly JavaDiscoveryService _java;
    private readonly GameLaunchService _launch;
    private readonly ModpackImporter _importer;
    private readonly ModpackExporter _exporter;
    private readonly SkinService _skins;
    private readonly DiscoverService _discover;
    private readonly NewsService _news;
    private readonly TerracottaService _terracotta;
    private readonly CrashAnalyzerService _crashAnalyzer;
    private readonly UpdateService _updater;
    private readonly HttpClient _downloadHttp;
    private readonly Func<string, bool> _openExternalUrl;
    private readonly NativeDialogHooks _dialogs;

    public event Action<string, object?>? NotificationEmitted;

    public RpcDispatcher(
        AppPaths paths,
        ConfigStore config,
        InstanceManager instances,
        AccountStore accounts,
        AuthService auth,
        JavaDiscoveryService java,
        GameLaunchService launch,
        ModpackImporter importer,
        ModpackExporter exporter,
        SkinService skins,
        DiscoverService discover,
        NewsService news,
        Func<string, bool>? openExternalUrl = null,
        NativeDialogHooks? dialogs = null,
        HttpClient? downloadHttp = null,
        TerracottaService? terracotta = null,
        CrashAnalyzerService? crashAnalyzer = null)
    {
        _paths = paths;
        _config = config;
        _instances = instances;
        _accounts = accounts;
        _auth = auth;
        _java = java;
        _launch = launch;
        _importer = importer;
        _exporter = exporter;
        _skins = skins;
        _discover = discover;
        _news = news;
        _downloadHttp = downloadHttp ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        _terracotta = terracotta ?? new TerracottaService(paths, _downloadHttp);
        _crashAnalyzer = crashAnalyzer ?? new CrashAnalyzerService();
        _updater = new UpdateService(paths, new HttpClient { Timeout = TimeSpan.FromSeconds(15) }, _downloadHttp);
        _openExternalUrl = openExternalUrl ?? DefaultOpenHttpsUrl;
        _dialogs = dialogs ?? new NativeDialogHooks();
    }

    public async Task<string> DispatchAsync(string rawJson, CancellationToken ct = default)
    {
        string id = "";
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            id = root.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
            var method = root.TryGetProperty("method", out var mEl) ? mEl.GetString() ?? "" : "";
            var p = root.TryGetProperty("params", out var pEl) ? pEl : default;

            var result = await ExecuteMethodAsync(method, p, ct);
            return SerializeOk(id, result);
        }
        catch (Exception ex)
        {
            return SerializeError(id, ex.Message);
        }
    }

    private async Task<object?> ExecuteMethodAsync(string method, JsonElement p, CancellationToken ct)
    {
        switch (method)
        {
            case "packUpdate.bind":
            case "packUpdate.unbind":
            case "packUpdate.check":
            case "packUpdate.apply":
            case "packUpdate.installFromManifest":
            case "packUpdate.listBackups":
            case "packUpdate.rollback":
            case "packUpdate.cancel":
            case "packUpdate.featured":
            case "dlc.list":
            case "dlc.syncCatalog":
            case "dlc.enable":
            case "dlc.disable":
            case "dlc.bindSave":
            case "dlc.listVault":
            case "packPublish.buildManifest":
            case "packPublish.buildDlc":
                return await ExecutePackAsync(method, p, ct);

            case "shaders.list":
            case "shaders.inspect":
            case "shaders.saveConfig":
            case "shaders.resetConfig":
            case "shaders.setActive":
                return await ExecuteShaderAsync(method, p, ct);

            case "i18n.status":
            case "i18n.cancel":
            case "i18n.downloadModel":
            case "i18n.syncCommunity":
            case "i18n.scanInstanceMods":
            case "i18n.translateMod":
            case "i18n.translateInstanceMods":
            case "i18n.translateShader":
                return await ExecuteLocalizationAsync(method, p, ct);

            case "app.info":
                return new
                {
                    name = "Era Launcher",
                    displayName = "纪元启动器",
                    version = UpdateService.CurrentVersion,
                    isPortable = _paths.IsPortable,
                    dataRoot = _paths.DataRoot
                };

            case "update.check":
            {
                var cfg = await _config.LoadAsync(ct);
                var repo = GetStr(p, "repository") ?? cfg.UpdateRepository;
                return await _updater.CheckForUpdatesAsync(
                    UpdateService.CurrentVersion,
                    _paths.IsPortable,
                    cfg.MirrorSource,
                    repo,
                    ct);
            }

            case "update.apply":
            {
                var cfg = await _config.LoadAsync(ct);
                var updateObj = JsonSerializer.Deserialize<UpdateCheckResult>(p.GetRawText(), JsonOptions)
                    ?? throw new ArgumentException("无效的更新元数据。");
                var prog = new Progress<TransferProgress>(tp => NotificationEmitted?.Invoke("task.progress", tp));
                var script = await _updater.DownloadAndLaunchUpdaterAsync(
                    updateObj,
                    cfg.MirrorSource,
                    prog,
                    () => _dialogs.WindowCommand?.Invoke("close"),
                    ct);
                return new { launched = true, script };
            }

            case "app.openDataDir":
            {
                _paths.EnsureDirectories();
                Process.Start(new ProcessStartInfo("explorer.exe", _paths.DataRoot) { UseShellExecute = true });
                return new { opened = _paths.DataRoot };
            }

            case "app.getSystemMemory":
            {
                var totalMb = (int)(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024 * 1024));
                var recommendedMb = Math.Clamp(((int)(totalMb * 0.42) / 512) * 512, 2048, 8192);
                return new { totalMb, recommendedMb };
            }

            case "app.clearCache":
            {
                long freedBytes = 0;
                if (Directory.Exists(_paths.CacheDir))
                {
                    foreach (var f in Directory.EnumerateFiles(_paths.CacheDir, "*", SearchOption.AllDirectories))
                    {
                        try
                        {
                            var len = new FileInfo(f).Length;
                            File.Delete(f);
                            freedBytes += len;
                        }
                        catch { }
                    }
                }
                return new { freedMb = Math.Round(freedBytes / 1048576.0, 2) };
            }

            case "app.getCustomHeroUrl":
            {
                var cfg = await _config.LoadAsync(ct);
                if (!string.IsNullOrWhiteSpace(cfg.CustomHeroBackgroundPath) && File.Exists(cfg.CustomHeroBackgroundPath))
                {
                    var bytes = await File.ReadAllBytesAsync(cfg.CustomHeroBackgroundPath, ct);
                    var ext = Path.GetExtension(cfg.CustomHeroBackgroundPath).ToLowerInvariant();
                    var mime = ext == ".png" ? "image/png" : ext == ".webp" ? "image/webp" : "image/jpeg";
                    return new { dataUrl = $"data:{mime};base64,{Convert.ToBase64String(bytes)}" };
                }
                return new { dataUrl = (string?)null };
            }

            case "app.setCustomHero":
            {
                var srcPath = GetStr(p, "path") ?? "";
                if (string.IsNullOrWhiteSpace(srcPath) || !File.Exists(srcPath))
                    throw new FileNotFoundException("找不到所选背景图片。");
                if (new FileInfo(srcPath).Length > 15 * 1024 * 1024)
                    throw new InvalidOperationException("背景图片大小不能超过 15 MB。");
                var ext = Path.GetExtension(srcPath).ToLowerInvariant();
                if (ext is not (".png" or ".jpg" or ".jpeg" or ".webp"))
                    throw new InvalidOperationException("仅支持 PNG / JPG / WebP 图片格式。");

                var brandDir = Path.Combine(_paths.DataRoot, "brand");
                Directory.CreateDirectory(brandDir);
                var dest = Path.Combine(brandDir, "custom-hero" + ext);
                File.Copy(srcPath, dest, overwrite: true);

                var cfg = await _config.LoadAsync(ct);
                await _config.SaveAsync(cfg with { CustomHeroBackgroundPath = dest }, ct);
                var bytes = await File.ReadAllBytesAsync(dest, ct);
                var mime = ext == ".png" ? "image/png" : ext == ".webp" ? "image/webp" : "image/jpeg";
                return new { savedPath = dest, dataUrl = $"data:{mime};base64,{Convert.ToBase64String(bytes)}" };
            }

            case "app.clearCustomHero":
            {
                var cfg = await _config.LoadAsync(ct);
                await _config.SaveAsync(cfg with { CustomHeroBackgroundPath = null }, ct);
                return new { cleared = true };
            }

            case "app.window":
                _dialogs.WindowCommand?.Invoke(GetStr(p, "action") ?? "");
                return new { done = true };

            case "app.openExternalUrl":
            {
                var url = GetStr(p, "url") ?? "";
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                    throw new ArgumentException("出于安全限制，仅允许打开标准 HTTPS 网页链接。");
                if (!_openExternalUrl(uri.AbsoluteUri))
                    throw new InvalidOperationException("无法调用系统浏览器打开链接。");
                return new { opened = uri.AbsoluteUri };
            }

            case "config.get":
                return await _config.LoadAsync(ct);

            case "config.save":
            {
                var cfg = JsonSerializer.Deserialize<LauncherConfig>(p.GetRawText(), JsonOptions) ?? new LauncherConfig();
                await _config.SaveAsync(cfg, ct);
                return cfg;
            }

            case "accounts.list":
                return await _accounts.LoadAllAsync(ct);

            case "accounts.addOffline":
                return await _auth.AddOfflineAccountAsync(GetStr(p, "username") ?? "", ct);

            case "accounts.loginAuthlib":
                return await _auth.LoginAuthlibAsync(
                    GetStr(p, "serverUrl") ?? "",
                    GetStr(p, "email") ?? "",
                    GetStr(p, "password") ?? "",
                    ct);

            case "accounts.loginMicrosoft":
                return await _auth.BeginMicrosoftDeviceCodeLoginAsync(prompt =>
                {
                    NotificationEmitted?.Invoke("auth.deviceCode", prompt);
                }, ct);

            case "accounts.remove":
                await _accounts.RemoveAsync(GetStr(p, "id") ?? "", ct);
                return new { removed = true };

            case "skins.importLocal":
            {
                var modelStr = GetStr(p, "model") ?? "classic";
                var model = modelStr.Equals("slim", StringComparison.OrdinalIgnoreCase) ? SkinArmModel.Slim : SkinArmModel.Classic;
                return await _skins.ImportLocalSkinAsync(GetStr(p, "accountId") ?? "", GetStr(p, "pngPath") ?? "", model, ct);
            }

            case "skins.setModel":
            {
                var modelStr = GetStr(p, "model") ?? "classic";
                var model = modelStr.Equals("slim", StringComparison.OrdinalIgnoreCase) ? SkinArmModel.Slim : SkinArmModel.Classic;
                return await _skins.SetAccountSkinModelAsync(GetStr(p, "accountId") ?? "", model, ct);
            }

            case "skins.applyRemote":
            {
                var modelStr = GetStr(p, "model") ?? "classic";
                var model = modelStr.Equals("slim", StringComparison.OrdinalIgnoreCase) ? SkinArmModel.Slim : SkinArmModel.Classic;
                return await _skins.ApplyRemoteSkinAsync(GetStr(p, "accountId") ?? "", GetStr(p, "textureUrl") ?? "", model, ct);
            }

            case "skins.fetchByName":
                return await _skins.FetchSkinByUsernameAsync(GetStr(p, "accountId") ?? "", GetStr(p, "username") ?? "", ct);

            case "skins.getDataUrl":
                return new { dataUrl = await _skins.GetAccountSkinDataUrlAsync(GetStr(p, "accountId") ?? "", ct) };

            case "skins.gallery":
                return await _skins.ListFeaturedSkinsAsync(
                    GetStr(p, "query"),
                    GetInt(p, "page") ?? 1,
                    GetStr(p, "sort") ?? "likes",
                    GetStr(p, "filter") ?? "skin",
                    ct);

            case "instances.list":
                return await _instances.ListAsync(ct);

            case "instances.create":
            {
                var req = JsonSerializer.Deserialize<CreateInstanceRequest>(p.GetRawText(), JsonOptions)
                    ?? throw new ArgumentException("无效的创建实例参数。");
                return await _instances.CreateAsync(req, ct);
            }

            case "instances.adopt":
                return await _instances.AdoptExternalDirectoryAsync(GetStr(p, "path") ?? "", GetStr(p, "customName"), ct);

            case "instances.update":
            {
                var id = GetStr(p, "id") ?? "";
                var patch = JsonSerializer.Deserialize<InstanceSettingsPatch>(p.GetRawText(), JsonOptions) ?? new InstanceSettingsPatch();
                return await _instances.UpdateSettingsAsync(id, patch, ct);
            }

            case "instances.delete":
                await _instances.DeleteAsync(GetStr(p, "id") ?? "", GetBool(p, "deleteDiskFiles") ?? false, ct);
                return new { deleted = true };

            case "instances.openFolder":
            {
                var inst = await _instances.GetAsync(GetStr(p, "id") ?? "", ct)
                    ?? throw new KeyNotFoundException("实例不存在。");
                if (Directory.Exists(inst.GameDir))
                {
                    var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
                    psi.ArgumentList.Add(Path.GetFullPath(inst.GameDir));
                    Process.Start(psi);
                }
                return new { opened = inst.GameDir };
            }

            case "java.scan":
                return await _java.ScanLocalJavasAsync(ct);

            case "java.download":
            {
                var major = GetInt(p, "majorVersion") ?? 21;
                var prog = new Progress<TransferProgress>(tp => NotificationEmitted?.Invoke("task.progress", tp));
                return await _java.DownloadTemurinAsync(major, prog, ct);
            }

            case "launch.start":
            {
                if (_packJob != null) throw new InvalidOperationException("请等待整合包任务完成再启动游戏。");
                var instId = GetStr(p, "instanceId") ?? "";
                var accId = GetStr(p, "accountId") ?? "";
                var inst = await _instances.GetAsync(instId, ct) ?? throw new KeyNotFoundException("未找到选中的游戏实例。");
                var acc = (await _accounts.LoadAllAsync(ct)).FirstOrDefault(a => a.Id.Equals(accId, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException("请先在右上角或首页添加并选择一个玩家账号。");

                var cfg = await _config.LoadAsync(ct);
                var launchProg = new Progress<LaunchProgress>(lp => NotificationEmitted?.Invoke("launch.progress", lp));
                var liveLines = new List<string>();
                var handle = await _launch.LaunchAsync(inst, acc, new LaunchOptions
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
                    NotificationEmitted?.Invoke("launch.log", new { instanceId = instId, line });
                }, exitCode =>
                {
                    if (exitCode != 0 && cfg.AutoOpenCrashAnalyzer)
                    {
                        List<string> snapshot;
                        lock (liveLines) { snapshot = liveLines.ToList(); }
                        var report = _crashAnalyzer.AnalyzeInstance(inst, exitCode, snapshot);
                        NotificationEmitted?.Invoke("launch.crashed", report);
                    }
                }, ct);

                await _instances.MarkPlayedAsync(instId, ct);
                if (string.Equals(cfg.LauncherActionAfterLaunch, "minimize", StringComparison.OrdinalIgnoreCase))
                {
                    _dialogs.WindowCommand?.Invoke("minimize");
                }
                return handle;
            }

            case "launch.stop":
                return new { stopped = _launch.StopInstance(GetStr(p, "instanceId") ?? "") };

            case "crash.analyze":
            {
                var inst = await _instances.GetAsync(GetStr(p, "instanceId") ?? "", ct)
                    ?? throw new KeyNotFoundException("未找到目标游戏实例。");
                return _crashAnalyzer.AnalyzeInstance(inst, GetInt(p, "exitCode"));
            }

            case "crash.exportZip":
            {
                var inst = await _instances.GetAsync(GetStr(p, "instanceId") ?? "", ct)
                    ?? throw new KeyNotFoundException("未找到目标游戏实例。");
                var outPath = GetStr(p, "outputPath") ?? throw new ArgumentException("缺少导出路径。");
                var saved = await _crashAnalyzer.ExportCrashReportZipAsync(inst, outPath, GetInt(p, "exitCode"), ct);
                return new { savedPath = saved };
            }

            case "terracotta.status":
                return await _terracotta.GetStatusAsync(ct);

            case "terracotta.install":
            {
                var cfg = await _config.LoadAsync(ct);
                var preferOfficial = string.Equals(cfg.MirrorSource, "official", StringComparison.OrdinalIgnoreCase);
                var prog = new Progress<TransferProgress>(tp => NotificationEmitted?.Invoke("task.progress", tp));
                return await _terracotta.EnsureInstalledAsync(prog, preferOfficial, ct);
            }

            case "terracotta.host":
                return await _terracotta.StartHostAsync(GetStr(p, "playerName"), GetStr(p, "roomCode"), ct);

            case "terracotta.join":
                return await _terracotta.JoinRoomAsync(GetStr(p, "roomCode") ?? "", GetStr(p, "playerName"), ct);

            case "terracotta.idle":
                return await _terracotta.ResetToIdleAsync(ct);

            case "terracotta.shutdown":
                await _terracotta.ShutdownAsync(ct);
                return new { stopped = true };

            case "modpacks.inspect":
                return await ModpackFormatSniffer.InspectAsync(GetStr(p, "path") ?? "", ct);

            case "modpacks.import":
            {
                var path = GetStr(p, "path") ?? "";
                var opts = new ImportOptions
                {
                    CustomInstanceName = GetStr(p, "customName"),
                    OverrideMemoryMb = GetInt(p, "memoryMb")
                };
                var prog = new Progress<TransferProgress>(tp => NotificationEmitted?.Invoke("task.progress", tp));
                return await _importer.ImportAsync(path, opts, prog, ct);
            }

            case "modpacks.export":
            {
                var instId = GetStr(p, "instanceId") ?? "";
                var inst = await _instances.GetAsync(instId, ct) ?? throw new KeyNotFoundException("未找到目标实例。");
                var opts = JsonSerializer.Deserialize<ExportOptions>(p.GetRawText(), JsonOptions)
                    ?? throw new ArgumentException("无效的导出配置。");
                var prog = new Progress<TransferProgress>(tp => NotificationEmitted?.Invoke("task.progress", tp));
                return await _exporter.ExportAsync(inst, opts, prog, ct);
            }

            case "discover.versions":
            {
                var cfg = await _config.LoadAsync(ct);
                var preferOfficial = string.Equals(cfg.MirrorSource, "official", StringComparison.OrdinalIgnoreCase);
                return await _discover.GetMinecraftVersionManifestAsync(GetBool(p, "forceRefresh") ?? false, preferOfficial, ct);
            }

            case "discover.search":
            {
                var q = JsonSerializer.Deserialize<DiscoverSearchQuery>(p.GetRawText(), JsonOptions) ?? new DiscoverSearchQuery();
                return await _discover.SearchModrinthAsync(q, ct);
            }

            case "discover.downloadResource":
            {
                var instId = GetStr(p, "instanceId") ?? "";
                var inst = await _instances.GetAsync(instId, ct) ?? throw new KeyNotFoundException("请先创建或选择一个目标游戏实例后再下载资源。");
                var prog = new Progress<TransferProgress>(tp => NotificationEmitted?.Invoke("task.progress", tp));
                return await _discover.DownloadResourceToInstanceAsync(
                    GetStr(p, "projectId") ?? "",
                    GetStr(p, "channel") ?? "mod",
                    inst,
                    _downloadHttp,
                    prog,
                    ct);
            }

            case "discover.installVersion":
            {
                var mcVer = GetStr(p, "mcVersion") ?? throw new ArgumentException("缺少 MC 版本号。");
                var name = GetStr(p, "name") ?? $"Minecraft {mcVer}";
                var loaderStr = GetStr(p, "loaderType") ?? "Vanilla";
                if (!Enum.TryParse<ModLoaderType>(loaderStr, true, out var loaderType)) loaderType = ModLoaderType.Vanilla;
                var inst = await _instances.CreateAsync(new CreateInstanceRequest
                {
                    Name = name,
                    McVersion = mcVer,
                    LoaderType = loaderType,
                    LoaderVersion = GetStr(p, "loaderVersion"),
                    MemoryMb = GetInt(p, "memoryMb") ?? 5120
                }, ct);
                var lp = new Progress<LaunchProgress>(x => NotificationEmitted?.Invoke("task.progress", new TransferProgress(x.Stage, x.Percent, Detail: x.Detail)));
                await _launch.InstallLoaderIfNeededAsync(inst, lp, ct);
                return inst;
            }

            case "discover.links":
                return await _discover.GetProjectFullLinksAsync(
                    GetStr(p, "projectId") ?? "",
                    GetStr(p, "slug") ?? "",
                    GetStr(p, "title") ?? "",
                    GetStr(p, "channel") ?? "mod",
                    ct);

            case "discover.installModpack":
            {
                var pid = GetStr(p, "projectId") ?? "";
                var dl = await _discover.ResolveLatestDownloadAsync(pid, GetStr(p, "mcVersion"), GetStr(p, "loader"), ct)
                    ?? throw new InvalidOperationException("未找到该整合包的兼容下载文件。");
                if (!Uri.TryCreate(dl.DownloadUrl, UriKind.Absolute, out var dlUri) || dlUri.Scheme != Uri.UriSchemeHttps)
                    throw new InvalidOperationException("远程整合包链接非安全 HTTPS 地址，已拦截。");

                _paths.EnsureDirectories();
                var safeFileName = Path.GetFileName(dl.FileName);
                if (string.IsNullOrWhiteSpace(safeFileName) || safeFileName.Contains(".."))
                    safeFileName = $"{Guid.NewGuid():N}.mrpack";

                var cacheFull = Path.GetFullPath(_paths.CacheDir);
                if (!cacheFull.EndsWith(Path.DirectorySeparatorChar)) cacheFull += Path.DirectorySeparatorChar;
                var tmpPath = Path.GetFullPath(Path.Combine(cacheFull, safeFileName));
                if (!tmpPath.StartsWith(cacheFull, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("检测到非法的远程整合包文件名。");

                NotificationEmitted?.Invoke("task.progress", new TransferProgress("下载整合包索引", 15, Detail: safeFileName));
                using (var resp = await _downloadHttp.GetAsync(dlUri, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    resp.EnsureSuccessStatusCode();
                    await using var src = await resp.Content.ReadAsStreamAsync(ct);
                    await using var dst = File.Create(tmpPath);
                    await src.CopyToAsync(dst, ct);
                }

                if (!string.IsNullOrWhiteSpace(dl.Sha1) && dl.Sha1.Length == 40)
                {
                    await using var vs = File.OpenRead(tmpPath);
                    var actual = Convert.ToHexString(await System.Security.Cryptography.SHA1.HashDataAsync(vs, ct));
                    if (!actual.Equals(dl.Sha1, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Delete(tmpPath);
                        throw new InvalidDataException("下载的整合包 SHA-1 校验失败，已中止安装。");
                    }
                }

                var prog = new Progress<TransferProgress>(tp => NotificationEmitted?.Invoke("task.progress", tp));
                return await _importer.ImportAsync(tmpPath, new ImportOptions { CustomInstanceName = GetStr(p, "customName") }, prog, ct);
            }

            case "news.feed":
                return await _news.FetchFeedAsync(GetStr(p, "category"), GetBool(p, "forceRefresh") ?? false, ct);

            case "dialog.pickFile":
                if (_dialogs.PickFileAsync is null) return new { path = (string?)null };
                return new { path = await _dialogs.PickFileAsync(GetStr(p, "title") ?? "选择文件", GetStr(p, "filter") ?? "所有文件|*.*") };

            case "dialog.pickFolder":
                if (_dialogs.PickFolderAsync is null) return new { path = (string?)null };
                return new { path = await _dialogs.PickFolderAsync(GetStr(p, "title") ?? "选择目录") };

            case "dialog.saveFile":
                if (_dialogs.SaveFileAsync is null) return new { path = (string?)null };
                return new { path = await _dialogs.SaveFileAsync(GetStr(p, "title") ?? "保存文件", GetStr(p, "defaultName") ?? "export.zip", GetStr(p, "filter") ?? "ZIP 压缩包|*.zip") };

            default:
                throw new NotSupportedException($"未知的 RPC 方法：{method}");
        }
    }

    private static bool DefaultOpenHttpsUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? GetStr(JsonElement p, string prop)
        => p.ValueKind == JsonValueKind.Object && p.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static int? GetInt(JsonElement p, string prop)
        => p.ValueKind == JsonValueKind.Object && p.TryGetProperty(prop, out var el) && el.TryGetInt32(out var v) ? v : null;

    private static bool? GetBool(JsonElement p, string prop)
        => p.ValueKind == JsonValueKind.Object && p.TryGetProperty(prop, out var el) && (el.ValueKind == JsonValueKind.True || el.ValueKind == JsonValueKind.False) ? el.GetBoolean() : null;

    private static string SerializeOk(string id, object? data)
        => JsonSerializer.Serialize(new { id, ok = true, data }, JsonOptions);

    private static string SerializeError(string id, string error)
        => JsonSerializer.Serialize(new { id, ok = false, error }, JsonOptions);
}

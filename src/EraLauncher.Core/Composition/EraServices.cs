using System.Diagnostics;
using EraLauncher.Core.Bridge;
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
using EraLauncher.Core.Dlc;
using EraLauncher.Core.Infrastructure;
using EraLauncher.Core.Localization;
using EraLauncher.Core.Maintenance;
using EraLauncher.Core.Maps;
using EraLauncher.Core.PackUpdates;
using EraLauncher.Core.Shaders;
using EraLauncher.Core.Vault;

namespace EraLauncher.Core.Composition;

public sealed record QuickInstallOutcome(bool Ok, string Kind, string Message);

/// <summary>One graph per launcher window. Borrowed clients remain caller-owned.</summary>
public sealed class EraServices : IDisposable
{
    private readonly HttpClient? _ownedApi;
    private readonly HttpClient? _ownedDownload;
    private readonly HttpClient _updateHttp;

    public RpcDispatcher Dispatcher { get; }
    internal AppPaths Paths { get; }
    internal ConfigStore Config { get; }
    internal InstanceManager Instances { get; }
    internal AccountStore Accounts { get; }
    internal AuthService Auth { get; }
    internal JavaDiscoveryService Java { get; }
    internal GameLaunchService Launch { get; }
    internal ModpackImporter Importer { get; }
    internal ModpackExporter Exporter { get; }
    internal SkinService Skins { get; }
    internal DiscoverService Discover { get; }
    internal NewsService News { get; }
    internal TerracottaService Terracotta { get; }
    internal CrashAnalyzerService CrashAnalyzer { get; }
    internal UpdateService Updater { get; }
    internal HttpClient DownloadHttp { get; }
    internal Func<string, bool> OpenExternalUrl { get; }
    internal NativeDialogHooks Dialogs { get; }
    internal ShaderConfigService Shaders { get; }
    internal ModelManager Models { get; }
    internal CommunityCatalog Community { get; }
    internal ModpackUpdateService Packs { get; }
    internal FeaturedPackCatalogService Featured { get; }
    internal DlcManagerService Dlc { get; }
    internal PackPublisherService Publisher { get; }
    internal MapCatalogService Maps { get; }
    internal OnlineMapSearchService OnlineMaps { get; }
    internal MapArchiveInstaller Worlds { get; }
    internal InstanceMaintenanceService InstanceMaintenance { get; }
    internal StorageMaintenanceService StorageMaintenance { get; }
    internal ResourceVaultService Vault { get; }
    private readonly WebPageTranslator _webTranslator;
    internal event Action<string, object?>? Notification;
    internal void Emit(string name, object? data) => Notification?.Invoke(name, data);
    internal LocalTranslationService Translation(LlamaSidecar? engine) => new(Paths, engine, Community, Shaders);
    public Task LoadSettingsAsync() => Config.LoadAsync();
    public string UiLanguage => Config.Current.UiLanguage;
    public event Action? SettingsChanged
    {
        add => Config.Changed += value;
        remove => Config.Changed -= value;
    }
    public bool CloseToTrayEnabled => Config.Current.CloseToTray;
    public Task<string[]> TranslateWebBatchAsync(string targetLang, IReadOnlyList<string> texts, CancellationToken ct = default)
        => _webTranslator.TranslateBatchAsync(targetLang, texts, ct);

    public VaultItem SaveDownloadToVault(string filePath, string? sourceUrl = null)
    {
        var item = Vault.ImportLocalFile(filePath, sourceUrl: sourceUrl);
        Emit("vault.changed", Vault.Summary());
        return item;
    }

    public string? ActiveInstanceId => Config.Current.ActiveInstanceId;

    public Task<QuickInstallOutcome> InstallDownloadToActiveInstanceAsync(string filePath, CancellationToken ct = default)
        => InstallDownloadAsync(filePath, ActiveInstanceId, ct);

    public async Task<QuickInstallOutcome> InstallDownloadAsync(string filePath, string? targetId, CancellationToken ct)
    {
        string Say(string cn, string tw, string en) => UiLanguage switch { "en-US" => en, "zh-TW" => tw, _ => cn };
        if (!File.Exists(filePath) || !ResourceVaultClassifier.IsSupportedArchive(filePath))
            return new(false, "", Say("文件不存在或类型不支持", "檔案不存在或類型不支援", "Missing or unsupported file"));
        ct.ThrowIfCancellationRequested();
        using var input = File.OpenRead(filePath);
        var kind = ResourceVaultClassifier.DetectKind(filePath);
        if (kind == "modpack")
        {
            var prog = new Progress<TransferProgress>(tp => Emit("task.progress", tp));
            var imported = await Importer.ImportAsync(filePath, new ImportOptions(), prog, ct);
            Emit("instances.changed", new { instanceId = imported.Instance.Id });
            return new(true, kind, Say("已导入整合包", "已匯入整合包", "Imported modpack") + ": " + imported.Instance.Name);
        }
        if (kind == "datapack")
            return new(false, kind, Say("请手动放入世界目录", "請手動放入世界目錄", "Copy manually to") + " saves/<world>/datapacks");
        var inst = string.IsNullOrWhiteSpace(targetId) ? null : await Instances.GetAsync(targetId, ct);
        if (inst == null || ActiveInstanceId != targetId)
            return new(false, kind, Say("请重新选择实例", "請重新選擇實例", "Select the target instance again"));
        using var lease = Launch.ReserveInstall(inst);
        var name = Vault.Deploy(inst.GameDir, filePath, kind, ct);
        if (name != null) Emit("instances.changed", new { instanceId = inst.Id });
        var status = name == null ? Say("已存在", "已存在", "Already present") : Say("已装入", "已裝入", "Installed");
        return new(true, kind, $"{status}: {inst.Name}");
    }

    public static EraServices Create(AppPaths paths, NativeDialogHooks dialogs)
    {
        var configStore = new ConfigStore(paths);
        string? Proxy() => configStore.Current.ProxyUrl;
        var api = EraHttp.Create(TimeSpan.FromSeconds(25), Proxy);
        var download = EraHttp.Create(Timeout.InfiniteTimeSpan, Proxy);
        var instanceManager = new InstanceManager(paths);
        var casStore = new CasAssetStore(paths.StoreDir);
        var accountStore = new AccountStore(paths);
        var authService = new AuthService(accountStore, configStore, api);
        var javaService = new JavaDiscoveryService(paths, download);
        var launchService = new GameLaunchService(paths, javaService, configStore, download);
        var modpackImporter = new ModpackImporter(paths, casStore, instanceManager, download);
        var hashLookup = new ModHashLookupClient(paths, api);
        var modpackExporter = new ModpackExporter(hashLookup);
        var skinService = new SkinService(paths, accountStore, download);
        var discoverService = new DiscoverService(api);
        var newsService = new NewsService(paths, configStore, api, EraHttp.PublicSubscriptions);
        var terracotta = new TerracottaService(paths, download);
        var crashAnalyzer = new CrashAnalyzerService();
        return new EraServices(paths, configStore, instanceManager, accountStore, authService,
            javaService, launchService, modpackImporter, modpackExporter, skinService, discoverService,
            newsService, null, dialogs, download, terracotta, crashAnalyzer, api);
    }

    internal EraServices(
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
        CrashAnalyzerService? crashAnalyzer = null,
        HttpClient? ownedApi = null, RpcDispatcher? dispatcher = null)
    {
        Paths = paths;
        Config = config;
        Instances = instances;
        Accounts = accounts;
        Auth = auth;
        Java = java;
        Launch = launch;
        Importer = importer;
        Exporter = exporter;
        Skins = skins;
        Discover = discover;
        News = news;
        DownloadHttp = downloadHttp ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        Terracotta = terracotta ?? new TerracottaService(paths, DownloadHttp);
        CrashAnalyzer = crashAnalyzer ?? new CrashAnalyzerService();
        _updateHttp = EraHttp.Create(TimeSpan.FromSeconds(15), () => Config.Current.ProxyUrl);
        Updater = new UpdateService(paths, _updateHttp, DownloadHttp);
        OpenExternalUrl = openExternalUrl ?? DefaultOpenHttpsUrl;
        Dialogs = dialogs ?? new NativeDialogHooks();

        _ownedApi = ownedApi;
        if (ownedApi != null || downloadHttp == null) _ownedDownload = DownloadHttp;
        Shaders = new(paths, launch.WhileStopped);
        Models = new(paths, DownloadHttp);
        Community = new(paths, DownloadHttp);
        Packs = new(paths, config, instances, DownloadHttp);
        Featured = new(paths, config, DownloadHttp);
        Dlc = new(paths, config, instances, DownloadHttp);
        Publisher = new(new ModHashLookupClient(paths, DownloadHttp));
        Maps = new(paths, config, DownloadHttp);
        OnlineMaps = new(ownedApi ?? DownloadHttp, paths);
        Worlds = new();
        InstanceMaintenance = new(paths, instances);
        StorageMaintenance = new(paths);
        Vault = new(paths, instances, discover, Worlds, importer, launch, DownloadHttp);
        _webTranslator = new(paths, config, Models, ownedApi ?? DownloadHttp);
        Dispatcher = dispatcher ?? new RpcDispatcher(this);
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

    public void Dispose()
    {
        Dispatcher.CancelLocalization();
        Dispatcher.CancelPackTask();
        _webTranslator.Dispose();
        if (_ownedApi != null)
        {
            if (Config.Current.ShutdownTerracottaOnExit)
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                Terracotta.ShutdownOwnedAsync(limit.Token).GetAwaiter().GetResult();
            }
            Terracotta.Dispose();
            Config.Dispose();
            Instances.Dispose();
            Accounts.Dispose();
        }
        _updateHttp.Dispose();
        _ownedApi?.Dispose();
        _ownedDownload?.Dispose();
    }
}

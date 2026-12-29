using System.Diagnostics;
using EraLauncher.Core.Composition;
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
using EraLauncher.Core.Bridge.Modules;

namespace EraLauncher.Core.Bridge;

public sealed class RpcDispatcher
{
    private readonly Dictionary<string, RpcHandler> _routes = new(StringComparer.Ordinal);
    private readonly ShadersAndLocalizationRpcModule _translations;
    private readonly PackUpdatesAndDlcRpcModule _packs;
    public event Action<string, object?>? NotificationEmitted;
    public bool CancelLocalization() => _translations.CancelLocalization();
    public bool CancelPackTask() => _packs.CancelPackTask();
    internal IEnumerable<string> RouteNames => _routes.Keys;

    // Preserve the injectable constructor used by headless integrations.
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
        var graph = new EraServices(paths, config, instances, accounts, auth, java, launch, importer, exporter,
            skins, discover, news, openExternalUrl, dialogs, downloadHttp, terracotta, crashAnalyzer, dispatcher: this);
        (_translations, _packs) = Register(graph);
    }

    internal RpcDispatcher(EraServices graph) => (_translations, _packs) = Register(graph);

    private (ShadersAndLocalizationRpcModule, PackUpdatesAndDlcRpcModule) Register(EraServices graph)
    {
        graph.Notification += (name, value) => NotificationEmitted?.Invoke(name, value);
        var packs = new PackUpdatesAndDlcRpcModule(graph);
        var translations = new ShadersAndLocalizationRpcModule(graph);
        IRpcModule[] modules =
        [
            new AppAndConfigRpcModule(graph), new AccountsAndSkinsRpcModule(graph),
            new InstancesAndLaunchRpcModule(graph, packs), new DiscoverAndMapsRpcModule(graph),
            new ModpacksAndDiagnosticsRpcModule(graph), new MultiplayerAndNewsRpcModule(graph),
            new VaultRpcModule(graph), translations, packs
        ];
        foreach (var module in modules)
            foreach (var (name, handler) in module.Routes)
                _routes.Add(name, handler);
        return (translations, packs);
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

            if (!_routes.TryGetValue(method, out var handler))
                throw new NotSupportedException($"未知的 RPC 方法：{method}");
            var result = await handler(p, ct);
            return SerializeOk(id, result);
        }
        catch (Exception ex)
        {
            return SerializeError(id, ex);
        }
    }

    private static string SerializeOk(string id, object? data)
        => JsonSerializer.Serialize(new { id, ok = true, data }, EraJson.Web);

    private static string SerializeError(string id, Exception ex)
    {
        var code = ex switch
        {
            JsonException => -32700,
            NotSupportedException => -32601,
            ArgumentException or InvalidDataException => -32602,
            OperationCanceledException => -32800,
            _ => -32603
        };
        return JsonSerializer.Serialize(new { id, ok = false, error = ex.Message, code }, EraJson.Web);
    }
}

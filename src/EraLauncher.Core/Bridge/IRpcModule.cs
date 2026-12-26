using System.Text.Json;
using EraLauncher.Core.Composition;
using EraLauncher.Core.Instances;

namespace EraLauncher.Core.Bridge;

internal delegate Task<object?> RpcHandler(JsonElement parameters, CancellationToken ct);

internal interface IRpcModule
{
    IReadOnlyDictionary<string, RpcHandler> Routes { get; }
}

internal abstract class RpcModule(EraServices services) : IRpcModule
{
    private readonly Dictionary<string, RpcHandler> _routes = new(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, RpcHandler> Routes => _routes;
    protected EraServices Services { get; } = services;

    protected void Register(string method, RpcHandler handler) => _routes.Add(method, handler);
    protected void RegisterGroup(Func<string, JsonElement, CancellationToken, Task<object>> handler, params string[] names)
    {
        foreach (string name in names)
            Register(name, async (p, token) => await handler(name, p, token));
    }

    protected void Sync(string method, Func<JsonElement, object?> handler)
        => Register(method, (p, _) => Task.FromResult(handler(p)));

    protected async Task<EraInstance> InstanceAsync(JsonElement p, CancellationToken ct)
        => await Services.Instances.GetAsync(GetStr(p, "instanceId") ?? "", ct)
            ?? throw new KeyNotFoundException("请先选择游戏实例。");

    protected static string? GetStr(JsonElement p, string prop)
        => p.ValueKind == JsonValueKind.Object && p.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    protected static int? GetInt(JsonElement p, string prop)
        => p.ValueKind == JsonValueKind.Object && p.TryGetProperty(prop, out var el) && el.TryGetInt32(out var v) ? v : null;

    protected static bool? GetBool(JsonElement p, string prop)
        => p.ValueKind == JsonValueKind.Object && p.TryGetProperty(prop, out var el) && (el.ValueKind == JsonValueKind.True || el.ValueKind == JsonValueKind.False) ? el.GetBoolean() : null;

}

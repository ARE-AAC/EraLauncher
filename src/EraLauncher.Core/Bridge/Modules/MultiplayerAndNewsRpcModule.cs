using System.Text.Json;
using EraLauncher.Core.Composition;
using EraLauncher.Core.Launch;

namespace EraLauncher.Core.Bridge.Modules;

internal sealed class MultiplayerAndNewsRpcModule : RpcModule
{
    internal MultiplayerAndNewsRpcModule(EraServices services) : base(services)
    {
        Register("terracotta.status", async (p, ct) =>
        {
            return await Services.Terracotta.GetStatusAsync(ct);
        });
        Register("terracotta.install", async (p, ct) =>
        {
            var cfg = await Services.Config.LoadAsync(ct);
            var preferOfficial = string.Equals(cfg.MirrorSource, "official", StringComparison.OrdinalIgnoreCase);
            var prog = new Progress<TransferProgress>(tp => Services.Emit("task.progress", tp));
            return await Services.Terracotta.EnsureInstalledAsync(prog, preferOfficial, ct);
        });
        Register("terracotta.host", async (p, ct) =>
        {
            return await Services.Terracotta.StartHostAsync(GetStr(p, "playerName"), GetStr(p, "roomCode"), ct);
        });
        Register("terracotta.join", async (p, ct) =>
        {
            return await Services.Terracotta.JoinRoomAsync(GetStr(p, "roomCode") ?? "", GetStr(p, "playerName"), ct);
        });
        Register("terracotta.idle", async (p, ct) =>
        {
            return await Services.Terracotta.ResetToIdleAsync(ct);
        });
        Register("terracotta.shutdown", async (p, ct) =>
        {
            await Services.Terracotta.ShutdownAsync(ct);
            return new { stopped = true };
        });
        Register("news.feed", async (p, ct) =>
        {
            return await Services.News.FetchFeedAsync(GetStr(p, "category"), GetBool(p, "forceRefresh") ?? false, ct);
        });
    }
}

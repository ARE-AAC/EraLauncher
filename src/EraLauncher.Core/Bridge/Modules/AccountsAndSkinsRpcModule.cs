using System.Text.Json;
using EraLauncher.Core.Composition;
using EraLauncher.Core.Launch;
using EraLauncher.Core.Skins;

namespace EraLauncher.Core.Bridge.Modules;

internal sealed class AccountsAndSkinsRpcModule : RpcModule
{
    internal AccountsAndSkinsRpcModule(EraServices services) : base(services)
    {
        Register("accounts.list", async (p, ct) =>
        {
            return await Services.Accounts.LoadAllAsync(ct);
        });
        Register("accounts.addOffline", async (p, ct) =>
        {
            return await Services.Auth.AddOfflineAccountAsync(GetStr(p, "username") ?? "", ct);
        });
        Register("accounts.loginAuthlib", async (p, ct) =>
        {
            return await Services.Auth.LoginAuthlibAsync(
                GetStr(p, "serverUrl") ?? "",
                GetStr(p, "email") ?? "",
                GetStr(p, "password") ?? "",
                ct);
        });
        Register("accounts.loginMicrosoft", async (p, ct) =>
        {
            return await Services.Auth.BeginMicrosoftDeviceCodeLoginAsync(prompt =>
            {
                Services.Emit("auth.deviceCode", prompt);
            }, ct);
        });
        Register("accounts.remove", async (p, ct) =>
        {
            await Services.Accounts.RemoveAsync(GetStr(p, "id") ?? "", ct);
            return new { removed = true };
        });
        Register("skins.importLocal", async (p, ct) =>
        {
            var modelStr = GetStr(p, "model") ?? "classic";
            var model = modelStr.Equals("slim", StringComparison.OrdinalIgnoreCase) ? SkinArmModel.Slim : SkinArmModel.Classic;
            return await Services.Skins.ImportLocalSkinAsync(GetStr(p, "accountId") ?? "", GetStr(p, "pngPath") ?? "", model, ct);
        });
        Register("skins.setModel", async (p, ct) =>
        {
            var modelStr = GetStr(p, "model") ?? "classic";
            var model = modelStr.Equals("slim", StringComparison.OrdinalIgnoreCase) ? SkinArmModel.Slim : SkinArmModel.Classic;
            return await Services.Skins.SetAccountSkinModelAsync(GetStr(p, "accountId") ?? "", model, ct);
        });
        Register("skins.applyRemote", async (p, ct) =>
        {
            var modelStr = GetStr(p, "model") ?? "classic";
            var model = modelStr.Equals("slim", StringComparison.OrdinalIgnoreCase) ? SkinArmModel.Slim : SkinArmModel.Classic;
            return await Services.Skins.ApplyRemoteSkinAsync(GetStr(p, "accountId") ?? "", GetStr(p, "textureUrl") ?? "", model, ct);
        });
        Register("skins.fetchByName", async (p, ct) =>
        {
            return await Services.Skins.FetchSkinByUsernameAsync(GetStr(p, "accountId") ?? "", GetStr(p, "username") ?? "", ct);
        });
        Register("skins.getDataUrl", async (p, ct) =>
        {
            return new { dataUrl = await Services.Skins.GetAccountSkinDataUrlAsync(GetStr(p, "accountId") ?? "", ct) };
        });
        Register("skins.gallery", async (p, ct) =>
        {
            return await Services.Skins.ListFeaturedSkinsAsync(
                GetStr(p, "query"),
                GetInt(p, "page") ?? 1,
                GetStr(p, "sort") ?? "likes",
                GetStr(p, "filter") ?? "skin",
                ct);
        });
        Register("skins.peerSyncStatus", async (p, ct) =>
        {
            var instance = await Services.Instances.GetAsync(GetStr(p, "instanceId") ?? "", ct);
            return PeerSkinSyncSupport.GetStatus(instance);
        });
        Register("skins.installPeerSync", async (p, ct) =>
        {
            var id = GetStr(p, "instanceId") ?? "";
            var instance = await Services.Instances.GetAsync(id, ct)
                ?? throw new KeyNotFoundException("找不到指定游戏实例。");
            using var _ = Services.Launch.ReserveInstall(instance);
            var status = PeerSkinSyncSupport.EnsureInstalled(instance);
            Services.Emit("instances.changed", new { instanceId = instance.Id });
            return status;
        });
    }
}

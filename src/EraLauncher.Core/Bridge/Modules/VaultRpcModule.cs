using System.Text.Json;
using EraLauncher.Core.Composition;
using EraLauncher.Core.Launch;
using EraLauncher.Core.Modpacks;
using EraLauncher.Core.Vault;

namespace EraLauncher.Core.Bridge.Modules;

internal sealed class VaultRpcModule : RpcModule
{
    internal VaultRpcModule(EraServices services) : base(services)
    {
        Register("vault.list", (p, _) => Task.FromResult<object?>(Services.Vault.List(GetStr(p, "kind"))));

        Register("vault.summary", (_, _) => Task.FromResult<object?>(Services.Vault.Summary()));

        Register("vault.importLocal", async (p, _) =>
        {
            var kind = GetStr(p, "kind");
            var explicitPath = GetStr(p, "filePath");
            if (!string.IsNullOrWhiteSpace(explicitPath))
            {
                var one = Services.Vault.ImportLocalFile(explicitPath, kind, GetStr(p, "displayName"), GetStr(p, "sourceUrl"));
                Services.Emit("vault.changed", Services.Vault.Summary());
                return new[] { one };
            }

            string[] picked;
            var (title, files, all) = Services.UiLanguage switch
            {
                "en-US" => ("Choose files for your Vault", "Minecraft resources", "All files"),
                "zh-TW" => ("選擇要存入個人資源庫的檔案", "Minecraft 資源", "所有檔案"),
                _ => ("选择要存入个人资源库的文件", "Minecraft 资源", "所有文件")
            };
            string filter = $"{files} (*.jar;*.zip;*.mrpack)|*.jar;*.zip;*.mrpack|{all} (*.*)|*.*";
            if (Services.Dialogs.PickFilesAsync != null)
            {
                picked = await Services.Dialogs.PickFilesAsync(title, filter);
            }
            else if (Services.Dialogs.PickFileAsync != null)
            {
                var single = await Services.Dialogs.PickFileAsync(title, filter);
                picked = string.IsNullOrWhiteSpace(single) ? [] : [single];
            }
            else
            {
                picked = [];
            }

            var imported = new List<VaultItem>();
            foreach (var file in picked)
            {
                if (File.Exists(file)) imported.Add(Services.Vault.ImportLocalFile(file, kind));
            }
            if (imported.Count > 0) Services.Emit("vault.changed", Services.Vault.Summary());
            return imported;
        });

        Register("vault.downloadResource", async (p, ct) =>
        {
            var prog = new Progress<TransferProgress>(tp => Services.Emit("task.progress", tp));
            var item = await Services.Vault.DownloadModrinthToVaultAsync(
                GetStr(p, "projectId") ?? "",
                GetStr(p, "channel") ?? "mod",
                GetStr(p, "title"),
                GetStr(p, "mcVersion"),
                GetStr(p, "loader"),
                prog,
                ct);
            Services.Emit("vault.changed", Services.Vault.Summary());
            return item;
        });

        Register("vault.installToInstance", async (p, ct) =>
        {
            var instanceId = GetStr(p, "instanceId") ?? throw new ArgumentException("缺少目标实例 ID。");
            var refs = new List<VaultDeployRef>();
            if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in arr.EnumerateArray())
                {
                    var k = el.TryGetProperty("kind", out var ke) ? ke.GetString() ?? "" : "";
                    var n = el.TryGetProperty("fileName", out var ne) ? ne.GetString() ?? "" : "";
                    if (!string.IsNullOrWhiteSpace(k) && !string.IsNullOrWhiteSpace(n))
                        refs.Add(new VaultDeployRef(k, n));
                }
            }
            return await Services.Vault.InstallToInstanceAsync(instanceId, refs, ct);
        });

        Register("vault.installModpack", async (p, ct) =>
        {
            var fileName = GetStr(p, "fileName") ?? throw new ArgumentException("缺少整合包文件名。");
            var customName = GetStr(p, "customName");
            var prog = new Progress<TransferProgress>(tp => Services.Emit("task.progress", tp));
            return await Services.Vault.ImportModpackFromVaultAsync(fileName, customName, prog, ct);
        });

        Register("vault.delete", (p, _) =>
        {
            var freed = Services.Vault.Delete(GetStr(p, "kind") ?? "", GetStr(p, "fileName") ?? "");
            Services.Emit("vault.changed", Services.Vault.Summary());
            return Task.FromResult<object?>(new { deleted = true, freedBytes = freed });
        });

        Register("vault.openFolder", (p, _) =>
        {
            var dir = Services.Vault.OpenFolder(GetStr(p, "kind"));
            return Task.FromResult<object?>(new { opened = dir });
        });
    }
}

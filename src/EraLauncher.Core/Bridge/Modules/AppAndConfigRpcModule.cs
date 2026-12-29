using System.Diagnostics;
using System.Text.Json;
using EraLauncher.Core.Composition;
using EraLauncher.Core.Config;
using EraLauncher.Core.Updates;
using EraLauncher.Core.Launch;

namespace EraLauncher.Core.Bridge.Modules;

internal sealed class AppAndConfigRpcModule : RpcModule
{
    internal AppAndConfigRpcModule(EraServices services) : base(services)
    {
        Sync("app.info", p =>
        {
            return new
            {
                name = "StarEra Launcher",
                displayName = "浮星启动器",
                version = UpdateService.ResolveRunningVersion(),
                isPortable = Services.Paths.IsPortable,
                dataRoot = Services.Paths.DataRoot
            };
        });
        Register("update.check", async (p, ct) =>
        {
            var cfg = await Services.Config.LoadAsync(ct);
            var repo = GetStr(p, "repository") ?? cfg.UpdateRepository;
            return await Services.Updater.CheckForUpdatesAsync(
                UpdateService.ResolveRunningVersion(),
                Services.Paths.IsPortable,
                cfg.MirrorSource,
                repo,
                ct);
        });
        Register("update.apply", async (p, ct) =>
        {
            var cfg = await Services.Config.LoadAsync(ct);
            var updateObj = JsonSerializer.Deserialize<UpdateCheckResult>(p.GetRawText(), EraJson.Web)
                ?? throw new ArgumentException("无效的更新元数据。");
            var prog = new Progress<TransferProgress>(tp => Services.Emit("task.progress", tp));
            var script = await Services.Updater.DownloadAndLaunchUpdaterAsync(
                updateObj,
                cfg.MirrorSource,
                prog,
                () => Services.Dialogs.WindowCommand?.Invoke("force-close"),
                ct);
            return new { launched = true, script };
        });
        Sync("app.openDataDir", p =>
        {
            Services.Paths.EnsureDirectories();
            Process.Start(new ProcessStartInfo("explorer.exe", Services.Paths.DataRoot) { UseShellExecute = true });
            return new { opened = Services.Paths.DataRoot };
        });
        Sync("app.getSystemMemory", p =>
        {
            var totalMb = (int)(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024 * 1024));
            var recommendedMb = Math.Clamp(((int)(totalMb * 0.42) / 512) * 512, 2048, 8192);
            return new { totalMb, recommendedMb };
        });
        Sync("app.clearCache", p =>
        {
            var res = Services.StorageMaintenance.Cleanup("cache", []);
            return new { freedMb = Math.Round(res.FreedBytes / 1048576.0, 2) };
        });
        Register("app.storageOverview", async (p, ct) =>
        {
            var list = await Services.Instances.ListAsync(ct);
            return Services.StorageMaintenance.Inspect(list);
        });
        Register("app.storageCleanup", async (p, ct) =>
        {
            var list = await Services.Instances.ListAsync(ct);
            return Services.StorageMaintenance.Cleanup(GetStr(p, "target") ?? "cache", list);
        });
        Register("app.getCustomHeroUrl", async (p, ct) =>
        {
            var cfg = await Services.Config.LoadAsync(ct);
            if (!string.IsNullOrWhiteSpace(cfg.CustomHeroBackgroundPath) && File.Exists(cfg.CustomHeroBackgroundPath))
            {
                var bytes = await File.ReadAllBytesAsync(cfg.CustomHeroBackgroundPath, ct);
                var ext = Path.GetExtension(cfg.CustomHeroBackgroundPath).ToLowerInvariant();
                var mime = ext == ".png" ? "image/png" : ext == ".webp" ? "image/webp" : "image/jpeg";
                return new { dataUrl = $"data:{mime};base64,{Convert.ToBase64String(bytes)}" };
            }
            return new { dataUrl = (string?)null };
        });
        Register("app.setCustomHero", async (p, ct) =>
        {
            var srcPath = GetStr(p, "path") ?? "";
            if (string.IsNullOrWhiteSpace(srcPath) || !File.Exists(srcPath))
                throw new FileNotFoundException("找不到所选背景图片。");
            if (new FileInfo(srcPath).Length > 15 * 1024 * 1024)
                throw new InvalidOperationException("背景图片大小不能超过 15 MB。");
            var ext = Path.GetExtension(srcPath).ToLowerInvariant();
            if (ext is not (".png" or ".jpg" or ".jpeg" or ".webp"))
                throw new InvalidOperationException("仅支持 PNG / JPG / WebP 图片格式。");

            var brandDir = Path.Combine(Services.Paths.DataRoot, "brand");
            Directory.CreateDirectory(brandDir);
            var dest = Path.Combine(brandDir, "custom-hero" + ext);
            File.Copy(srcPath, dest, overwrite: true);

            var cfg = await Services.Config.LoadAsync(ct);
            await Services.Config.SaveAsync(cfg with { CustomHeroBackgroundPath = dest }, ct);
            var bytes = await File.ReadAllBytesAsync(dest, ct);
            var mime = ext == ".png" ? "image/png" : ext == ".webp" ? "image/webp" : "image/jpeg";
            return new { savedPath = dest, dataUrl = $"data:{mime};base64,{Convert.ToBase64String(bytes)}" };
        });
        Register("app.clearCustomHero", async (p, ct) =>
        {
            var cfg = await Services.Config.LoadAsync(ct);
            await Services.Config.SaveAsync(cfg with { CustomHeroBackgroundPath = null }, ct);
            return new { cleared = true };
        });
        Sync("app.window", p =>
        {
            Services.Dialogs.WindowCommand?.Invoke(GetStr(p, "action") ?? "");
            return new { done = true };
        });
        Sync("app.openExternalUrl", p =>
        {
            var url = GetStr(p, "url") ?? "";
            var external = GetBool(p, "external") == true;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                throw new ArgumentException("出于安全限制，仅允许打开标准 HTTPS 网页链接。");
            var forceExternal = external
                || uri.Host.Equals("microsoft.com", StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith(".microsoft.com", StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith(".live.com", StringComparison.OrdinalIgnoreCase);
            if (!forceExternal && Services.Dialogs.BrowserCommand is { } openInApp)
            {
                openInApp("open", uri.AbsoluteUri);
                return new { opened = uri.AbsoluteUri };
            }
            if (!Services.OpenExternalUrl(uri.AbsoluteUri))
                throw new InvalidOperationException("无法调用系统浏览器打开链接。");
            return new { opened = uri.AbsoluteUri };
        });
        Sync("app.browser", p =>
        {
            var action = (GetStr(p, "action") ?? "").Trim().ToLowerInvariant();
            var url = GetStr(p, "url");
            if (action is "open" or "external")
            {
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                    throw new ArgumentException("仅允许打开标准 HTTPS 网页链接。");
                if (action == "external")
                {
                    Services.OpenExternalUrl(uri.AbsoluteUri);
                    return new { done = true };
                }
                url = uri.AbsoluteUri;
            }
            Services.Dialogs.BrowserCommand?.Invoke(action, url);
            return new { done = true };
        });
        Register("config.get", async (p, ct) =>
        {
            return await Services.Config.LoadAsync(ct);
        });
        Register("config.save", async (p, ct) =>
        {
            var cfg = JsonSerializer.Deserialize<LauncherConfig>(p.GetRawText(), EraJson.Web) ?? new LauncherConfig();
            await Services.Config.SaveAsync(cfg, ct);
            return cfg;
        });
        string Local(string cn, string tw, string en) => Services.UiLanguage switch
        {
            "zh-TW" => tw, "en-US" => en, _ => cn
        };

        Register("dialog.pickFile", async (p, ct) =>
        {
            if (Services.Dialogs.PickFileAsync is null) return new { path = (string?)null };
            return new { path = await Services.Dialogs.PickFileAsync(
                GetStr(p, "title") ?? Local("选择文件", "選擇檔案", "Choose a file"),
                GetStr(p, "filter") ?? Local("所有文件|*.*", "所有檔案|*.*", "All files|*.*")) };
        });
        Register("dialog.pickFolder", async (p, ct) =>
        {
            if (Services.Dialogs.PickFolderAsync is null) return new { path = (string?)null };
            return new { path = await Services.Dialogs.PickFolderAsync(
                GetStr(p, "title") ?? Local("选择目录", "選擇資料夾", "Choose a folder")) };
        });
        Register("dialog.saveFile", async (p, ct) =>
        {
            if (Services.Dialogs.SaveFileAsync is null) return new { path = (string?)null };
            return new { path = await Services.Dialogs.SaveFileAsync(
                GetStr(p, "title") ?? Local("保存文件", "儲存檔案", "Save a file"),
                GetStr(p, "defaultName") ?? "export.zip",
                GetStr(p, "filter") ?? Local("ZIP 压缩包|*.zip", "ZIP 壓縮檔|*.zip", "ZIP archive|*.zip")) };
        });
    }
}

using System.Text.Json;
using EraLauncher.Core.Composition;
using EraLauncher.Core.Modpacks;
using EraLauncher.Core.Launch;

namespace EraLauncher.Core.Bridge.Modules;

internal sealed class ModpacksAndDiagnosticsRpcModule : RpcModule
{
    internal ModpacksAndDiagnosticsRpcModule(EraServices services) : base(services)
    {
        Register("crash.analyze", async (p, ct) =>
        {
            var inst = await Services.Instances.GetAsync(GetStr(p, "instanceId") ?? "", ct)
                ?? throw new KeyNotFoundException("未找到目标游戏实例。");
            return Services.CrashAnalyzer.AnalyzeInstance(inst, GetInt(p, "exitCode"));
        });
        Register("crash.exportZip", async (p, ct) =>
        {
            var inst = await Services.Instances.GetAsync(GetStr(p, "instanceId") ?? "", ct)
                ?? throw new KeyNotFoundException("未找到目标游戏实例。");
            var outPath = GetStr(p, "outputPath") ?? throw new ArgumentException("缺少导出路径。");
            var saved = await Services.CrashAnalyzer.ExportCrashReportZipAsync(inst, outPath, GetInt(p, "exitCode"), ct);
            return new { savedPath = saved };
        });
        Register("modpacks.inspect", async (p, ct) =>
        {
            return await ModpackFormatSniffer.InspectAsync(GetStr(p, "path") ?? "", ct);
        });
        Register("modpacks.import", async (p, ct) =>
        {
            var path = GetStr(p, "path") ?? "";
            var opts = new ImportOptions
            {
                CustomInstanceName = GetStr(p, "customName"),
                OverrideMemoryMb = GetInt(p, "memoryMb")
            };
            var prog = new Progress<TransferProgress>(tp => Services.Emit("task.progress", tp));
            return await Services.Importer.ImportAsync(path, opts, prog, ct);
        });
        Register("modpacks.export", async (p, ct) =>
        {
            var instId = GetStr(p, "instanceId") ?? "";
            var inst = await Services.Instances.GetAsync(instId, ct) ?? throw new KeyNotFoundException("未找到目标实例。");
            var opts = JsonSerializer.Deserialize<ExportOptions>(p.GetRawText(), EraJson.Web)
                ?? throw new ArgumentException("无效的导出配置。");
            var prog = new Progress<TransferProgress>(tp => Services.Emit("task.progress", tp));
            return await Services.Exporter.ExportAsync(inst, opts, prog, ct);
        });
    }
}

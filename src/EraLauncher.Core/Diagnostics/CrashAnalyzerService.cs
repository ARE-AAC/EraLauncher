using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using EraLauncher.Core.Instances;

namespace EraLauncher.Core.Diagnostics;

public sealed record CrashCauseItem(string Title, string Detail, string Suggestion, string Severity);

public sealed record CrashAnalysisReport
{
    public required string InstanceId { get; init; }
    public required string InstanceName { get; init; }
    public int? ExitCode { get; init; }
    public DateTimeOffset AnalyzedUtc { get; init; } = DateTimeOffset.UtcNow;
    public string Summary { get; init; } = "";
    public List<CrashCauseItem> Causes { get; init; } = new();
    public List<string> SuspectedMods { get; init; } = new();
    public string? CrashReportFile { get; init; }
    public string? LatestLogFile { get; init; }
    public string? HsErrFile { get; init; }
    public string Excerpt { get; init; } = "";
}

public sealed class CrashAnalyzerService
{
    private static readonly Regex TokenRedactRegex = new(
        @"(--accessToken\s+\S+|""accessToken""\s*:\s*""[^""]+""|Session ID is token:[^\s\)]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1822", Justification = "Preserve the existing public API for callers.")]
    public CrashAnalysisReport AnalyzeInstance(EraInstance instance, int? exitCode = null, IReadOnlyList<string>? liveLogLines = null)
    {
        var crashDir = Path.Combine(instance.GameDir, "crash-reports");
        var latestCrash = Directory.Exists(crashDir)
            ? Directory.EnumerateFiles(crashDir, "crash-*.txt").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null;

        var latestLog = Path.Combine(instance.GameDir, "logs", "latest.log");
        if (!File.Exists(latestLog)) latestLog = null;

        var hsErr = Directory.Exists(instance.GameDir)
            ? Directory.EnumerateFiles(instance.GameDir, "hs_err_pid*.log").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null;

        var sb = new StringBuilder();
        if (latestCrash is not null) sb.AppendLine(ReadTailSafe(latestCrash, 64 * 1024));
        if (latestLog is not null) sb.AppendLine(ReadTailSafe(latestLog, 64 * 1024));
        if (hsErr is not null) sb.AppendLine(ReadTailSafe(hsErr, 16 * 1024));
        if (liveLogLines is not null && liveLogLines.Count > 0)
            sb.AppendLine(string.Join("\n", liveLogLines.TakeLast(120)));

        var text = sb.ToString();
        return AnalyzeRawText(instance.Id, instance.Name, text, exitCode, latestCrash, latestLog, hsErr);
    }

    public static CrashAnalysisReport AnalyzeRawText(
        string instanceId,
        string instanceName,
        string combinedLog,
        int? exitCode = null,
        string? crashReportFile = null,
        string? latestLogFile = null,
        string? hsErrFile = null)
    {
        var causes = new List<CrashCauseItem>();
        var suspectedMods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. OutOfMemoryError
        if (combinedLog.Contains("java.lang.OutOfMemoryError", StringComparison.OrdinalIgnoreCase) ||
            combinedLog.Contains("Java heap space", StringComparison.OrdinalIgnoreCase) ||
            combinedLog.Contains("GC overhead limit exceeded", StringComparison.OrdinalIgnoreCase))
        {
            causes.Add(new CrashCauseItem(
                "游戏分配内存不足 (OutOfMemoryError)",
                "Minecraft 堆内存或物理可用内存耗尽导致 JVM 崩溃。",
                "建议在实例设置中适当调整最大内存（大型整合包建议 5120–6144 MB），同时关闭浏览器等占用大量内存的后台程序。",
                "critical"));
        }

        // 2. Java version mismatch
        var classVer = Regex.Match(combinedLog, @"UnsupportedClassVersionError.*class file version (\d+)\.0", RegexOptions.IgnoreCase);
        if (classVer.Success || combinedLog.Contains("UnsupportedClassVersionError", StringComparison.OrdinalIgnoreCase))
        {
            var requiredJava = classVer.Success && int.TryParse(classVer.Groups[1].Value, out var cv) ? (cv - 44) : 21;
            causes.Add(new CrashCauseItem(
                $"Java 版本不兼容（需要 Java {requiredJava}）",
                "当前选用的 Java 运行时版本过低，无法加载新版 Minecraft 或 Mod 字节码。",
                $"请在「设置 → 游戏与 Java」中一键下载并切换至 Java {requiredJava}（MC 1.20.5+ 必须 Java 21，1.17-1.20.4 需 Java 17）。",
                "critical"));
        }

        // 3. Missing mandatory dependency / ModLoadingException
        foreach (Match m in Regex.Matches(combinedLog, @"Mod\s+([a-z0-9_\-]+)\s+requires\s+([a-z0-9_\-]+)\s+([^\r\n]+)", RegexOptions.IgnoreCase))
        {
            var mod = m.Groups[1].Value;
            var dep = m.Groups[2].Value;
            var ver = m.Groups[3].Value.Trim();
            suspectedMods.Add(mod);
            causes.Add(new CrashCauseItem(
                $"缺少前置模组：{dep}",
                $"模组「{mod}」需要前置「{dep}」（{ver}），但当前实例未安装或版本不符。",
                $"前往「下载 → Mod」搜索安装「{dep}」，启动器会自动匹配当前版本并校验前置。",
                "critical"));
        }

        // 4. Mixin failure
        foreach (Match m in Regex.Matches(combinedLog, @"Mixin\s+apply\s+for\s+mod\s+([a-z0-9_\-]+)\s+failed|from\s+mod\s+([a-z0-9_\-]+).*?Mixin", RegexOptions.IgnoreCase))
        {
            var mod = !string.IsNullOrEmpty(m.Groups[1].Value) ? m.Groups[1].Value : m.Groups[2].Value;
            if (!string.IsNullOrWhiteSpace(mod)) suspectedMods.Add(mod);
        }
        if (combinedLog.Contains("MixinApplyError", StringComparison.OrdinalIgnoreCase) ||
            combinedLog.Contains("MixinTransformerError", StringComparison.OrdinalIgnoreCase))
        {
            causes.Add(new CrashCauseItem(
                "模组 Mixin 注入冲突",
                suspectedMods.Count > 0
                    ? $"检测到以下模组在启动期修改游戏底层类时发生冲突：{string.Join("、", suspectedMods)}。"
                    : "存在两个或多个模组同时修改同一游戏逻辑导致注入失败。",
                "尝试更新冲突模组至最新兼容版，或暂时移除最近新增的模组逐一排查。",
                "critical"));
        }

        // 5. GPU driver / OpenGL / GLFW
        if (combinedLog.Contains("nvoglv64.dll", StringComparison.OrdinalIgnoreCase) ||
            combinedLog.Contains("atio6axx.dll", StringComparison.OrdinalIgnoreCase) ||
            combinedLog.Contains("ig75icd64.dll", StringComparison.OrdinalIgnoreCase) ||
            combinedLog.Contains("GLFW error 65542", StringComparison.OrdinalIgnoreCase) ||
            combinedLog.Contains("WGL: The driver does not appear to support OpenGL", StringComparison.OrdinalIgnoreCase))
        {
            causes.Add(new CrashCauseItem(
                "显卡驱动或 OpenGL 渲染上下文异常",
                "检测到显卡 OpenGL 驱动模块崩溃（常见于过旧驱动或光影不兼容）。",
                "请更新 NVIDIA / AMD / Intel 核显驱动，或尝试临时关闭光影包后再启动。",
                "critical"));
        }

        // 6. Ticking Entity / BlockEntity
        var tickEntity = Regex.Match(combinedLog, @"Entity Type:\s*([^\r\n]+)");
        if (combinedLog.Contains("Ticking entity", StringComparison.OrdinalIgnoreCase))
        {
            causes.Add(new CrashCauseItem(
                "存档实体异常崩溃 (Ticking Entity)",
                tickEntity.Success ? $"实体「{tickEntity.Groups[1].Value.Trim()}」在更新逻辑时抛出异常。" : "某个游戏内实体在 Tick 更新时发生异常。",
                "可先备份存档，检查相关生物/NPC 模组更新，或开启模组配置中的自动移除异常实体选项。",
                "warning"));
        }

        // 7. Generic suspected .jar extraction from stacktrace
        foreach (Match m in Regex.Matches(combinedLog, @"([A-Za-z0-9_\-\.]+\.jar)", RegexOptions.IgnoreCase))
        {
            var jar = m.Groups[1].Value;
            if (!jar.StartsWith("minecraft", StringComparison.OrdinalIgnoreCase) &&
                !jar.StartsWith("neoforge", StringComparison.OrdinalIgnoreCase) &&
                !jar.StartsWith("forge-", StringComparison.OrdinalIgnoreCase) &&
                !jar.StartsWith("lwjgl", StringComparison.OrdinalIgnoreCase) &&
                suspectedMods.Count < 8)
            {
                suspectedMods.Add(jar);
            }
        }

        if (causes.Count == 0)
        {
            causes.Add(new CrashCauseItem(
                exitCode is null or 0 ? "未检测到严重崩溃特征" : $"游戏异常退出（退出码 {exitCode}）",
                "日志中未命中常见已知单一原因，可能为冷门模组空指针、资源损坏或系统强行终止。",
                "建议点击「一键导出错误报告 (.zip)」打包完整脱敏日志，发给整合包作者或社区协助定位。",
                exitCode is null or 0 ? "info" : "warning"));
        }

        var excerptLines = combinedLog
            .Split('\n')
            .Select(l => l.TrimEnd('\r'))
            .Where(l => l.Contains("ERROR", StringComparison.OrdinalIgnoreCase) ||
                        l.Contains("FATAL", StringComparison.OrdinalIgnoreCase) ||
                        l.Contains("Exception", StringComparison.OrdinalIgnoreCase) ||
                        l.Contains("Caused by", StringComparison.OrdinalIgnoreCase))
            .TakeLast(28)
            .Select(RedactSecrets)
            .ToList();

        if (excerptLines.Count == 0)
            excerptLines = combinedLog.Split('\n').TakeLast(20).Select(l => RedactSecrets(l.TrimEnd('\r'))).ToList();

        return new CrashAnalysisReport
        {
            InstanceId = instanceId,
            InstanceName = instanceName,
            ExitCode = exitCode,
            Summary = causes[0].Title,
            Causes = causes,
            SuspectedMods = suspectedMods.ToList(),
            CrashReportFile = crashReportFile,
            LatestLogFile = latestLogFile,
            HsErrFile = hsErrFile,
            Excerpt = string.Join("\n", excerptLines)
        };
    }

    public async Task<string> ExportCrashReportZipAsync(EraInstance instance, string outputZipPath, int? exitCode = null, CancellationToken ct = default)
    {
        var report = AnalyzeInstance(instance, exitCode);
        var outDir = Path.GetDirectoryName(outputZipPath);
        if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

        var tmp = outputZipPath + "." + Guid.NewGuid().ToString("N")[..6] + ".tmp";
        try
        {
            using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                var diag = new StringBuilder();
                diag.AppendLine("=== Era Launcher 崩溃诊断报告 ===");
                diag.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"生成时间：{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
                diag.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"实例名称：{instance.Name}");
                diag.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"游戏版本：{instance.McVersion} ({instance.LoaderType} {instance.LoaderVersion})");
                diag.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"分配内存：{instance.MemoryMb} MB");
                diag.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"退出码：{exitCode?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "未知"}");
                diag.AppendLine();
                diag.AppendLine("--- 自动诊断结论 ---");
                foreach (var c in report.Causes)
                {
                    diag.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"[{c.Severity.ToUpperInvariant()}] {c.Title}");
                    diag.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"  说明：{c.Detail}");
                    diag.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"  建议：{c.Suggestion}");
                }
                if (report.SuspectedMods.Count > 0)
                {
                    diag.AppendLine();
                    diag.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"疑似关联模组：{string.Join(", ", report.SuspectedMods)}");
                }

                var modsDir = Path.Combine(instance.GameDir, "mods");
                if (Directory.Exists(modsDir))
                {
                    var jars = Directory.GetFiles(modsDir, "*.jar").Select(Path.GetFileName).OrderBy(x => x).ToList();
                    diag.AppendLine();
                    diag.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"--- 已安装模组列表 ({jars.Count}) ---");
                    foreach (var j in jars) diag.AppendLine("  " + j);
                }

                WriteUtf8Entry(zip, "诊断摘要.txt", diag.ToString());

                if (report.CrashReportFile is not null && File.Exists(report.CrashReportFile))
                    WriteUtf8Entry(zip, "crash-report/" + Path.GetFileName(report.CrashReportFile), RedactSecrets(await File.ReadAllTextAsync(report.CrashReportFile, ct)));

                if (report.LatestLogFile is not null && File.Exists(report.LatestLogFile))
                    WriteUtf8Entry(zip, "logs/latest.log", RedactSecrets(await File.ReadAllTextAsync(report.LatestLogFile, ct)));

                if (report.HsErrFile is not null && File.Exists(report.HsErrFile))
                    WriteUtf8Entry(zip, Path.GetFileName(report.HsErrFile), RedactSecrets(await File.ReadAllTextAsync(report.HsErrFile, ct)));
            }

            File.Move(tmp, outputZipPath, overwrite: true);
            return outputZipPath;
        }
        catch
        {
            if (File.Exists(tmp)) try { File.Delete(tmp); } catch { }
            throw;
        }
    }

    public static string RedactSecrets(string text)
        => TokenRedactRegex.Replace(text, "[REDACTED]");

    private static string ReadTailSafe(string path, int maxBytes)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length > maxBytes) fs.Seek(-maxBytes, SeekOrigin.End);
            using var sr = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return sr.ReadToEnd();
        }
        catch
        {
            return "";
        }
    }

    private static void WriteUtf8Entry(ZipArchive zip, string entryName, string text)
    {
        var e = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
        w.Write(text);
    }
}

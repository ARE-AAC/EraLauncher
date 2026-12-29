using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using EraLauncher.Core.Config;
using EraLauncher.Core.Infrastructure;
using Microsoft.Web.WebView2.Core;

namespace EraLauncher.Host;

internal sealed class BrowserDownloadEntry
{
    public string FileName { get; set; } = "";
    public string FilePath { get; set; } = "";
    public string SourceUrl { get; set; } = "";
    public long ReceivedBytes { get; set; }
    public long? TotalBytes { get; set; }
    public string State { get; set; } = "in_progress"; // in_progress | completed | interrupted | cancelled
    public DateTimeOffset StartedUtc { get; init; } = DateTimeOffset.UtcNow;
    public string? StatusNote { get; set; }
    public bool NoteIsError { get; set; }
    internal CoreWebView2DownloadOperation? Operation { get; set; }
}

internal static class BrowserDownloadStore
{
    private sealed record PersistedDownload(
        string FileName, string FilePath, string SourceUrl,
        long ReceivedBytes, long? TotalBytes, string State, DateTimeOffset StartedUtc);

    internal static List<BrowserDownloadEntry> Load(AppPaths paths)
    {
        var path = HistoryPath(paths);
        if (!File.Exists(path)) return [];
        try
        {
            var saved = JsonSerializer.Deserialize<List<PersistedDownload>>(File.ReadAllText(path), EraJson.Web) ?? [];
            return saved.Take(40).Select(p => new BrowserDownloadEntry
            {
                FileName = p.FileName,
                FilePath = p.FilePath,
                SourceUrl = p.SourceUrl,
                ReceivedBytes = p.ReceivedBytes,
                TotalBytes = p.TotalBytes,
                State = p.State == "in_progress" ? "interrupted" : p.State,
                StartedUtc = p.StartedUtc
            }).ToList();
        }
        catch
        {
            return [];
        }
    }

    internal static void Save(AppPaths paths, IEnumerable<BrowserDownloadEntry> items)
    {
        try
        {
            var payload = items.Where(i => i.State != "in_progress").Take(40)
                .Select(i => new PersistedDownload(i.FileName, i.FilePath, i.SourceUrl, i.ReceivedBytes, i.TotalBytes, i.State, i.StartedUtc))
                .ToList();
            Directory.CreateDirectory(paths.CacheDir);
            var file = HistoryPath(paths);
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(payload, EraJson.File));
            File.Move(tmp, file, overwrite: true);
        }
        catch { }
    }

    internal static string ResolveDestination(string suggestedName)
    {
        var dir = ResolveSystemDownloadsDir();
        Directory.CreateDirectory(dir);
        var clean = Path.GetFileName(suggestedName);
        if (string.IsNullOrWhiteSpace(clean)) clean = "download.bin";
        foreach (var c in Path.GetInvalidFileNameChars()) clean = clean.Replace(c, '_');
        var dest = Path.Combine(dir, clean);
        if (!File.Exists(dest)) return dest;
        var stem = Path.GetFileNameWithoutExtension(clean);
        var ext = Path.GetExtension(clean);
        for (int i = 1; i < 1000; i++)
        {
            var next = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(next)) return next;
        }
        return Path.Combine(dir, $"{stem}-{Guid.NewGuid():N}{ext}");
    }

    internal static void OpenInExplorer(string path)
    {
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); } catch { }
    }

    internal static void OpenFile(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
    }

    internal static long SafeFileSize(string path)
    {
        try { return File.Exists(path) ? new FileInfo(path).Length : 0; } catch { return 0; }
    }

    internal static string FormatProgress(long received, long? total, bool en, bool tw)
    {
        var label = en ? "Downloading" : tw ? "下載中" : "下载中";
        if (total is > 0)
        {
            int pct = (int)Math.Clamp(received * 100 / total.Value, 0, 100);
            return $"{label} {pct}% · {FormatBytes(received)} / {FormatBytes(total.Value)}";
        }
        return $"{label} · {FormatBytes(received)}";
    }

    internal static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024 * 1024):0.00} GB";
        if (bytes >= 1024L * 1024) return $"{bytes / (1024.0 * 1024):0.00} MB";
        if (bytes >= 1024L) return $"{bytes / 1024.0:0.0} KB";
        return $"{bytes} B";
    }

    internal static string KindDisplayName(string kind, bool en, bool tw) => kind switch
    {
        "mod" => en ? "Mod" : tw ? "Mod 模組" : "Mod 模组",
        "shader" => en ? "Shader" : "光影包",
        "resourcepack" => en ? "Resource Pack" : tw ? "資源包" : "资源包",
        "datapack" => en ? "Data Pack" : tw ? "資料包" : "数据包",
        "map" => en ? "Map" : tw ? "地圖存檔" : "地图存档",
        "modpack" => en ? "Modpack" : "整合包",
        _ => kind
    };

    private static string HistoryPath(AppPaths paths) => Path.Combine(paths.CacheDir, "browser-downloads.json");

    private static string ResolveSystemDownloadsDir()
    {
        var folderId = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        if (SHGetKnownFolderPath(ref folderId, 0, IntPtr.Zero, out var ptr) == 0 && ptr != IntPtr.Zero)
        {
            try
            {
                var path = Marshal.PtrToStringUni(ptr);
                if (!string.IsNullOrWhiteSpace(path)) return path;
            }
            finally { Marshal.FreeCoTaskMem(ptr); }
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);
}

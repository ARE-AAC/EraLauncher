using System.Text.Json;
using EraLauncher.Core.PackUpdates;

namespace EraLauncher.Core.Infrastructure;

public sealed record DownloadRecord(string FileName, string FilePath, string SourceUrl,
    long ReceivedBytes, long? TotalBytes, string State, DateTimeOffset StartedUtc);

public static class BrowserDownloads
{
    private static readonly object HistoryLock = new();

    public static bool IsLocal(string root, string path)
    {
        try
        {
            return Path.IsPathFullyQualified(path) &&
                PackIo.At(root, PackIo.Segment(Path.GetFileName(path))).Equals(path, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException)
        { return false; }
    }

    public static bool CanOpen(string root, string path) =>
        IsLocal(root, path) && File.Exists(path) &&
        Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".txt" or ".webp";

    public static string Destination(string root, string suggested, IEnumerable<string> active)
    {
        var name = PackIo.Segment(Path.GetFileName(suggested));
        if (name.Any(c => char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format))
            throw new InvalidDataException("Unexpected filename formatting.");
        var reserved = new HashSet<string>(active, StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < 1000; index++)
        {
            var leaf = index == 0 ? name : $"{Path.GetFileNameWithoutExtension(name)} ({index}){Path.GetExtension(name)}";
            var dest = PackIo.At(root, leaf);
            if (!Path.Exists(dest) && !reserved.Contains(dest)) return dest;
        }
        throw new IOException("No available download name.");
    }

    public static string Origin(string? source) =>
        Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.UserInfo.Length == 0
            ? uri.GetLeftPart(UriPartial.Path) : "";

    public static List<DownloadRecord> Load(string file, string root)
    {
        lock (HistoryLock)
        {
            try
            {
                if (!File.Exists(file)) return [];
                var rows = EraJson.Read<List<DownloadRecord>>(LocalFiles.Read(file));
                return rows.Where(r => r != null && !string.IsNullOrEmpty(r.FilePath) && IsLocal(root, r.FilePath)
                    && r.FileName == Path.GetFileName(r.FilePath) && r.ReceivedBytes >= 0
                    && r.State is "completed" or "interrupted" or "cancelled" or "in_progress")
                    .Select(r => r with { SourceUrl = Origin(r.SourceUrl) }).Take(40).ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            { return []; }
        }
    }

    public static void Save(string file, IEnumerable<DownloadRecord> items)
    {
        lock (HistoryLock)
        {
            var payload = items.Where(i => i.State != "in_progress").Take(40)
                .Select(i => i with { SourceUrl = Origin(i.SourceUrl) });
            LocalFiles.Write(file, JsonSerializer.Serialize(payload, EraJson.File));
        }
    }
}

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using EraLauncher.Core.Config;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Modpacks;

namespace EraLauncher.Core.PackUpdates;

internal static class PackIo
{
    // The ledger, DLC mounts, and shader sync share a game directory namespace.
    // Keying the lock per normalized game directory prevents overlapping writes on the same instance
    // without causing cross-instance or parallel-test threadpool contention.
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(StringComparer.OrdinalIgnoreCase);
    internal static readonly SemaphoreSlim Gate = new(1, 1);
    internal static SemaphoreSlim GateFor(string? gameDir)
    {
        if (string.IsNullOrWhiteSpace(gameDir)) return Gate;
        var key = Path.GetFullPath(gameDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Gates.GetOrAdd(key, static _ => new SemaphoreSlim(1, 1));
    }
    internal static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    internal static readonly JsonSerializerOptions Json = EraJson.File;
    internal static string Encode<T>(T value) => JsonSerializer.Serialize(value, Json);
    internal static T Decode<T>(string text) => JsonSerializer.Deserialize<T>(text, Json)
        ?? throw new InvalidDataException("清单内容为空。");
    internal static T? Read<T>(string file) where T : class =>
        File.Exists(file) ? Decode<T>(LocalFiles.Read(file, 32 << 20)) : null;
    internal static void Write<T>(string file, T value) => LocalFiles.Write(file, Encode(value));
    internal static string Token(string s)
    {
        if (string.IsNullOrEmpty(s) || !Regex.IsMatch(s, @"\A[\p{L}\p{N}_-][\p{L}\p{N}_.+-]{0,99}\z"))
            throw new InvalidDataException("无效的包标识或版本号：" + s);
        return Segment(s);
    }

    internal static string Segment(string s)
    {
        if (string.IsNullOrWhiteSpace(s) || s.Length > 240 || s.Trim() != s || s.EndsWith('.') ||
            s.IndexOfAny(['/', '\\', ':', '<', '>', '"', '|', '?', '*']) >= 0 || s.Any(char.IsControl) ||
            Regex.IsMatch(s, @"^(con|nul|prn|aux|com[0-9]|lpt[0-9])(\.|$)|~\d", RegexOptions.IgnoreCase))
            throw new InvalidDataException("非法或不安全的路径片段：" + s);
        return s;
    }

    internal static string At(string root, string relative)
    {
        var current = Path.GetFullPath(root);
        if (Directory.Exists(current) && File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("根目录是链接：" + current);
        foreach (var part in relative.Split('/'))
        {
            current = LocalFiles.Child(current, Segment(part));
            if (new FileInfo(current).LinkTarget != null) throw new InvalidDataException("拒绝链接路径：" + relative);
        }
        return current;
    }

    internal static string Relative(string raw)
    {
        if (string.IsNullOrEmpty(raw) || raw.Length > 768) throw new InvalidDataException("文件路径为空或过长。");
        return string.Join('/', raw.Replace('\\', '/').Split('/').Select(Segment));
    }

    internal static bool Personal(string path) => Names.Equals(path, "options.txt") || Names.Equals(path, "servers.dat");
    internal static bool Protected(string path)
    {
        var parts = path.Split('/');
        return parts.Any(p => p.StartsWith('.') || p.Equals("saves", StringComparison.OrdinalIgnoreCase)
                || p.Equals("backups", StringComparison.OrdinalIgnoreCase) || p.StartsWith("dlc_", StringComparison.OrdinalIgnoreCase))
            || Names.Equals(path, "era.instance.json")
            || Regex.IsMatch(parts[^1], @"(?:accounts?|credentials?|authlib|access[_-]?token|secrets?|passwords?|session\.lock|optionsof\.txt|optionsshaders\.txt|user_added_mods\.json)", RegexOptions.IgnoreCase)
            || (!Personal(path) && ModpackExporter.ShouldExclude(path, false));
    }

    internal static string Digest(string hash)
    {
        if (hash == null || !Regex.IsMatch(hash, @"\A[0-9a-fA-F]{64}\z")) throw new InvalidDataException("无效 SHA-256。");
        return hash.ToLowerInvariant();
    }

    internal static string Hash(string file)
    {
        using var input = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
    }
    internal static string? Existing(string path) => File.Exists(path) ? Hash(path) : null;

    internal static void Copy(string source, string destination, bool overwrite = true) =>
        LocalFiles.Replace(destination, output => { using var input = File.OpenRead(source); input.CopyTo(output); }, overwrite);

    internal static void Prune(string root, string file)
    {
        var dir = Path.GetDirectoryName(file);
        while (dir != null && !Names.Equals(dir, root) && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
        {
            Directory.Delete(dir);
            dir = Path.GetDirectoryName(dir);
        }
    }

    internal static string Https(string url) => MirrorPolicy.Https(url);

    internal static string Source(string raw)
    {
        raw = raw.Trim();
        if (Regex.IsMatch(raw, @"\A[\w-]+/[\w.-]+\z") && raw.Split('/')[1] is not ("." or ".."))
            return $"https://github.com/{raw}/releases/latest/download/pack-manifest.json";
        return Https(raw);
    }
}

// The SHA-1 CAS is a local storage detail only. Both cached and network bytes are
// verified against the manifest's SHA-256 before they can enter the game directory.
internal sealed class PackTransport(AppPaths paths, ConfigStore config, HttpClient http)
{
    private readonly CasAssetStore _cas = new(paths.StoreDir);

    private string Index(string digest) => PackIo.At(paths.CacheDir, "pack-sha256/" + PackIo.Digest(digest));

    internal string? Cached(string digest, long size)
    {
        var sha1 = LocalFiles.Read(Index(digest), 128);
        if (!Regex.IsMatch(sha1, @"\A[a-f0-9]{40}\z")) return null;
        var path = _cas.GetObjectPath(sha1);
        return File.Exists(path) && new FileInfo(path).Length == size && PackIo.Hash(path) == digest ? path : null;
    }

    internal async Task<T> Document<T>(string url, Func<T, T> validate, CancellationToken ct)
    {
        var cfg = await config.LoadAsync(ct);
        return await new ResilientDownloadClient(http, cfg.DownloadTimeoutSec).DocumentAsync(
            MirrorPolicy.Sources(url, cfg.MirrorSource), text => validate(EraJson.Read<T>(text)), ct);
    }

    internal async Task<int> FileConcurrencyAsync(CancellationToken ct)
    {
        var cfg = await config.LoadAsync(ct);
        return Math.Clamp(cfg.DownloadConcurrency / 2, 2, 6);
    }

    internal async Task<string> Acquire(PackFile file, string temp, Action<long>? progress, CancellationToken ct)
    {
        var hash = PackIo.Digest(file.Sha256);
        if (Cached(hash, file.SizeBytes) is { } cached)
        {
            progress?.Invoke(file.SizeBytes);
            return cached;
        }
        Directory.CreateDirectory(temp);
        var dest = PackIo.At(temp, hash);
        var cfg = await config.LoadAsync(ct);
        var urls = MirrorPolicy.Sources(file.Url, cfg.MirrorSource, file.MirrorUrls);
        var sources = urls.Select(url => (MirrorPolicy.NodeLabel(url, file.Url), url)).ToArray();
        int chunkConcurrency = file.SizeBytes >= (4L << 20) ? Math.Clamp(cfg.DownloadConcurrency / 2, 2, 6) : 1;
        await new ResilientDownloadClient(http, cfg.DownloadTimeoutSec).DownloadAsync(
            sources, hash, dest, file.SizeBytes, chunkConcurrency, (_, _) => { }, ct, file.SizeBytes, progress);
        var sha1 = await _cas.PutFileAsync(dest, ct);
        var path = _cas.GetObjectPath(sha1);
        if (PackIo.Hash(path) != hash) return dest;
        LocalFiles.Write(Index(hash), sha1);
        return path;
    }
}

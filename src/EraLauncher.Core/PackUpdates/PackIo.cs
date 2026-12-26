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
    // The ledger and DLC mounts share a namespace. Their commits must never overlap.
    internal static readonly SemaphoreSlim Gate = new(1, 1);
    internal static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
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
            || Names.Equals(path, "resourcepacks/EraAutoChinese.zip")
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

    internal static string Https(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrWhiteSpace(uri.Host) || uri.UserInfo.Length > 0)
            throw new InvalidDataException("下载地址必须为 HTTPS，且不得包含账户信息。");
        return uri.AbsoluteUri;
    }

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

    private async Task<T> Fetch<T>(string url, string[]? mirrors, Func<HttpResponseMessage, CancellationToken, Task<T>> read,
        CancellationToken ct)
    {
        var cfg = await config.LoadAsync(ct);
        var primary = PackIo.Https(url);
        var candidates = new List<string>();
        if (cfg.MirrorSource != "official")
        {
            if (new Uri(primary).Host is "github.com" or "raw.githubusercontent.com")
                candidates.Add("https://gh-proxy.com/" + primary);
            candidates.AddRange((mirrors ?? []).Select(PackIo.Https));
        }
        candidates.Add(primary);
        Exception? last = null;
        foreach (var candidate in candidates.Distinct())
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(cfg.DownloadTimeoutSec, 5, 300)));
                using var request = new HttpRequestMessage(HttpMethod.Get, candidate);
                request.Headers.UserAgent.ParseAdd("EraLauncher/0.5");
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                response.EnsureSuccessStatusCode();
                PackIo.Https(response.RequestMessage?.RequestUri?.AbsoluteUri ?? candidate);
                timeout.CancelAfter(Timeout.Infinite);
                return await read(response, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or IOException
                or InvalidDataException or JsonException or OperationCanceledException) { last = ex; }
        }
        throw new InvalidDataException("下载或校验失败：" + last?.Message, last);
    }

    internal Task<T> Document<T>(string url, Func<T, T> validate, CancellationToken ct) =>
        Fetch(url, null, async (r, token) =>
        {
            using var bytes = new MemoryStream();
            await Transfer(r, bytes, 16 << 20, null, token);
            bytes.Position = 0;
            return validate(JsonSerializer.Deserialize<T>(bytes, PackIo.Json) ?? throw new InvalidDataException("清单为空。"));
        }, ct);

    private static async Task Transfer(HttpResponseMessage response, Stream output, long limit, Action<long>? progress, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("下载文件超出声明大小。");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
        var buffer = new byte[131072];
        long size = 0;
        while (await input.ReadAsync(buffer, timeout.Token) is int n && n > 0)
        {
            if ((size += n) > limit) throw new InvalidDataException("下载文件超出声明大小。");
            timeout.CancelAfter(TimeSpan.FromSeconds(90));
            await output.WriteAsync(buffer.AsMemory(0, n), ct);
            progress?.Invoke(size);
        }
    }

    internal async Task<string> Acquire(PackFile file, string temp, Action<long>? progress, CancellationToken ct)
    {
        var hash = PackIo.Digest(file.Sha256);
        if (Cached(hash, file.SizeBytes) is { } cached) return cached;
        Directory.CreateDirectory(temp);
        var dest = PackIo.At(temp, hash);
        await Fetch(file.Url, file.MirrorUrls, async (response, token) =>
        {
            await using (var stream = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 131072, true))
                await Transfer(response, stream, file.SizeBytes, progress, token);
            if (new FileInfo(dest).Length != file.SizeBytes || PackIo.Hash(dest) != hash)
                throw new InvalidDataException("文件大小或 SHA-256 不匹配：" + file.Path);
            return true;
        }, ct);
        var sha1 = await _cas.PutFileAsync(dest, ct);
        var path = _cas.GetObjectPath(sha1);
        if (PackIo.Hash(path) != hash) return dest;
        LocalFiles.Write(Index(hash), sha1);
        return path;
    }
}

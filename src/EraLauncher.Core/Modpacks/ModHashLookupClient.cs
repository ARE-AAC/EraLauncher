using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using EraLauncher.Core.Config;
using Microsoft.Data.Sqlite;

namespace EraLauncher.Core.Modpacks;

public sealed record RemoteModMatch
{
    public required string FilePath { get; init; }
    public required string Sha1 { get; init; }
    public required string Sha512 { get; init; }
    public long FileSize { get; init; }
    public required string DownloadUrl { get; init; }
    public string? ProjectId { get; init; }
    public string? VersionId { get; init; }
}

public interface IModHashLookup
{
    Task<IReadOnlyDictionary<string, RemoteModMatch>> ResolveBatchAsync(IEnumerable<string> modJarPaths, CancellationToken ct = default);
}

public sealed class ModHashLookupClient : IModHashLookup
{
    private readonly AppPaths _paths;
    private readonly HttpClient _http;
    private readonly object _dbInitLock = new();
    private bool _dbReady;

    public ModHashLookupClient(AppPaths paths, HttpClient http)
    {
        _paths = paths;
        _http = http;
    }

    public async Task<IReadOnlyDictionary<string, RemoteModMatch>> ResolveBatchAsync(IEnumerable<string> modJarPaths, CancellationToken ct = default)
    {
        EnsureCacheDb();
        var paths = modJarPaths.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var result = new Dictionary<string, RemoteModMatch>(StringComparer.OrdinalIgnoreCase);
        if (paths.Count == 0) return result;

        var fileHashes = new List<(string Path, string Sha1, string Sha512, long Size)>(paths.Count);
        foreach (var p in paths)
        {
            ct.ThrowIfCancellationRequested();
            var bytes = await File.ReadAllBytesAsync(p, ct);
#pragma warning disable CA5350 // Existing Mojang/Modrinth checksum or cache identifier; not a trust boundary
            var sha1 = Convert.ToHexString(SHA1.HashData(bytes)).ToLowerInvariant();
#pragma warning restore CA5350
            var sha512 = Convert.ToHexString(SHA512.HashData(bytes)).ToLowerInvariant();
            fileHashes.Add((p, sha1, sha512, bytes.LongLength));
        }

        var uncached = new List<(string Path, string Sha1, string Sha512, long Size)>();
        foreach (var item in fileHashes)
        {
            var cached = TryReadCache(item.Sha1);
            if (cached is not null)
            {
                if (!string.IsNullOrWhiteSpace(cached.DownloadUrl))
                {
                    result[item.Path] = cached with { FilePath = item.Path, Sha512 = item.Sha512, FileSize = item.Size };
                }
            }
            else
            {
                uncached.Add(item);
            }
        }

        // Batch query Modrinth /v2/version_files (max 100 hashes per call)
        foreach (var chunk in uncached.Chunk(100))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var payload = new
                {
                    hashes = chunk.Select(c => c.Sha1).ToArray(),
                    algorithm = "sha1"
                };

                using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.modrinth.com/v2/version_files")
                {
                    Content = JsonContent.Create(payload)
                };
                req.Headers.UserAgent.ParseAdd("EraLauncher/0.1.0 (https://github.com/era-launcher)");

                using var resp = await _http.SendAsync(req, ct);
                if (!resp.IsSuccessStatusCode) continue;

                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
                foreach (var item in chunk)
                {
                    if (doc.RootElement.TryGetProperty(item.Sha1, out var verObj) && verObj.ValueKind == JsonValueKind.Object)
                    {
                        var projectId = verObj.TryGetProperty("project_id", out var pid) ? pid.GetString() : null;
                        var versionId = verObj.TryGetProperty("id", out var vid) ? vid.GetString() : null;
                        string? dlUrl = null;

                        if (verObj.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var f in files.EnumerateArray())
                            {
                                if (f.TryGetProperty("hashes", out var h) &&
                                    h.TryGetProperty("sha1", out var fs1) &&
                                    string.Equals(fs1.GetString(), item.Sha1, StringComparison.OrdinalIgnoreCase))
                                {
                                    dlUrl = f.TryGetProperty("url", out var u) ? u.GetString() : null;
                                    break;
                                }
                            }
                        }

                        if (!string.IsNullOrWhiteSpace(dlUrl))
                        {
                            var match = new RemoteModMatch
                            {
                                FilePath = item.Path,
                                Sha1 = item.Sha1,
                                Sha512 = item.Sha512,
                                FileSize = item.Size,
                                DownloadUrl = dlUrl,
                                ProjectId = projectId,
                                VersionId = versionId
                            };
                            result[item.Path] = match;
                            WriteCache(item.Sha1, dlUrl, projectId, versionId);
                            continue;
                        }
                    }

                    // Cache miss sentinel so repeated exports don't re-hit network for custom mods
                    WriteCache(item.Sha1, "", null, null);
                }
            }
            catch
            {
                // Offline or API error: gracefully fall back to bundling mods inside overrides/
            }
        }

        return result;
    }

    private void EnsureCacheDb()
    {
        if (_dbReady) return;
        lock (_dbInitLock)
        {
            if (_dbReady) return;
            _paths.EnsureDirectories();
            using var conn = new SqliteConnection($"Data Source={_paths.HashCacheDb}");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS mod_hash_cache (
                    sha1 TEXT PRIMARY KEY,
                    download_url TEXT NOT NULL,
                    project_id TEXT,
                    version_id TEXT,
                    updated_utc TEXT NOT NULL
                );
                """;
            cmd.ExecuteNonQuery();
            _dbReady = true;
        }
    }

    private RemoteModMatch? TryReadCache(string sha1)
    {
        try
        {
            using var conn = new SqliteConnection($"Data Source={_paths.HashCacheDb}");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT download_url, project_id, version_id, updated_utc FROM mod_hash_cache WHERE sha1 = $sha1;";
            cmd.Parameters.AddWithValue("$sha1", sha1);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;

            var url = reader.GetString(0);
            var updatedRaw = reader.GetString(3);
            if (DateTimeOffset.TryParse(updatedRaw, out var updatedUtc))
            {
                var ttl = string.IsNullOrWhiteSpace(url) ? TimeSpan.FromHours(24) : TimeSpan.FromDays(30);
                if (DateTimeOffset.UtcNow - updatedUtc > ttl)
                    return null;
            }

            return new RemoteModMatch
            {
                FilePath = "",
                Sha1 = sha1,
                Sha512 = "",
                DownloadUrl = url,
                ProjectId = reader.IsDBNull(1) ? null : reader.GetString(1),
                VersionId = reader.IsDBNull(2) ? null : reader.GetString(2)
            };
        }
        catch
        {
            return null;
        }
    }

    private void WriteCache(string sha1, string downloadUrl, string? projectId, string? versionId)
    {
        try
        {
            using var conn = new SqliteConnection($"Data Source={_paths.HashCacheDb}");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO mod_hash_cache (sha1, download_url, project_id, version_id, updated_utc)
                VALUES ($sha1, $url, $pid, $vid, $ts)
                ON CONFLICT(sha1) DO UPDATE SET download_url=$url, project_id=$pid, version_id=$vid, updated_utc=$ts;
                """;
            cmd.Parameters.AddWithValue("$sha1", sha1);
            cmd.Parameters.AddWithValue("$url", downloadUrl);
            cmd.Parameters.AddWithValue("$pid", (object?)projectId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$vid", (object?)versionId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
        }
        catch { }
    }
}

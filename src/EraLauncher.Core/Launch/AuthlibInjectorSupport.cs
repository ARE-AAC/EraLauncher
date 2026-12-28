using System.Security.Cryptography;
using System.Text.Json;
using EraLauncher.Core.Config;

namespace EraLauncher.Core.Launch;

internal static class AuthlibInjectorSupport
{
    internal static async Task<string> EnsureJarAsync(
        AppPaths paths,
        HttpClient downloadHttp,
        bool preferOfficial,
        CancellationToken ct)
    {
        var dir = Path.Combine(paths.RuntimeDir, "authlib");
        Directory.CreateDirectory(dir);
        var jarPath = Path.Combine(dir, "authlib-injector.jar");
        if (File.Exists(jarPath) && new FileInfo(jarPath).Length > 100_000)
        {
            return jarPath;
        }

        var endpoints = MirrorPolicy.Sources(
            "https://authlib-injector.yushi.moe/artifact/latest.json",
            preferOfficial ? "official" : "balanced",
            officialFallback: true);

        foreach (var metaUrl in endpoints)
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(30));
                var metaJson = await downloadHttp.GetStringAsync(metaUrl, cts.Token);
                using var doc = JsonDocument.Parse(metaJson);
                var dlUrl = doc.RootElement.GetProperty("download_url").GetString();
                if (string.IsNullOrWhiteSpace(dlUrl) || !dlUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var tmp = jarPath + ".tmp";
                using var resp = await downloadHttp.GetAsync(dlUrl, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                resp.EnsureSuccessStatusCode();
                await using (var src = await resp.Content.ReadAsStreamAsync(cts.Token))
                await using (var dst = File.Create(tmp))
                {
                    await src.CopyToAsync(dst, cts.Token);
                }

                if (doc.RootElement.TryGetProperty("checksums", out var cs) &&
                    cs.TryGetProperty("sha256", out var sha256El) &&
                    sha256El.GetString() is string expectedSha256 &&
                    !string.IsNullOrWhiteSpace(expectedSha256))
                {
                    await using var verifyStream = File.OpenRead(tmp);
                    var actual = Convert.ToHexString(await SHA256.HashDataAsync(verifyStream, cts.Token));
                    if (!actual.Equals(expectedSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Delete(tmp);
                        continue;
                    }
                }

                File.Move(tmp, jarPath, overwrite: true);
                return jarPath;
            }
            catch
            {
            }
        }

        throw new InvalidOperationException("无法下载 authlib-injector.jar，请检查网络或手动放入 runtime/authlib/authlib-injector.jar。");
    }
}

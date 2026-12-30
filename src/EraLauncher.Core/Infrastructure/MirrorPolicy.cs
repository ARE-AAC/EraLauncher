namespace EraLauncher.Core.Infrastructure;

internal static class MirrorPolicy
{
    private static readonly string[] GitHubProxies =
    [
        "https://edgeone.gh-proxy.org/",
        "https://cdn.gh-proxy.org/",
        "https://hk.gh-proxy.org/",
        "https://gh-proxy.org/",
        "https://gh-proxy.com/"
    ];

    private const string Bmcl = "https://bmclapi2.bangbang93.com";

    internal static string Https(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrWhiteSpace(uri.Host) || uri.UserInfo.Length > 0)
            throw new InvalidDataException("下载地址必须为 HTTPS，且不得包含账户信息。");
        return uri.AbsoluteUri;
    }

    private static bool IsHex(string s, int len)
        => s.Length == len && s.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'));

    private static string[] TryGitHubRawCdn(Uri uri)
    {
        if (!uri.Host.Equals("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase)) return [];
        var parts = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 4 || parts[2].Equals("refs", StringComparison.OrdinalIgnoreCase)) return [];
        bool pinnedCommit = IsHex(parts[2], 40);
        bool immutableBlob = parts.Length == 5
            && parts[3].Equals("blobs", StringComparison.OrdinalIgnoreCase)
            && parts[4].EndsWith(".bin", StringComparison.OrdinalIgnoreCase)
            && IsHex(parts[4][..^4], 64);
        if (!pinnedCommit && !immutableBlob) return [];
        var rel = string.Join('/', parts[3..]);
        var ghPath = $"{parts[0]}/{parts[1]}@{parts[2]}/{rel}";
        return [$"https://cdn.jsdelivr.net/gh/{ghPath}", $"https://fastly.jsdelivr.net/gh/{ghPath}"];
    }

    internal static string[] Sources(string url, string mode, string[]? mirrors = null, bool officialFallback = false)
    {
        string primary = Https(url);
        var uri = new Uri(primary);
        string[] fast = uri.Host switch
        {
            "raw.githubusercontent.com" => [.. TryGitHubRawCdn(uri), .. GitHubProxies.Select(p => p + primary)],
            "github.com" or "api.github.com" => GitHubProxies.Select(p => p + primary).ToArray(),
            "piston-meta.mojang.com" or "launchermeta.mojang.com" => [Bmcl + uri.PathAndQuery],
            "authlib-injector.yushi.moe" => [Bmcl + "/mirrors/authlib-injector" + uri.PathAndQuery],
            _ => []
        };
        if (string.Equals(mode, "official", StringComparison.OrdinalIgnoreCase))
            return officialFallback && fast.Length > 0 ? [primary, .. fast] : [primary];
        var candidates = new List<string>(fast.Length + (mirrors?.Length ?? 0) + 1);
        candidates.AddRange(fast);
        candidates.AddRange((mirrors ?? []).Select(Https));
        candidates.Add(primary);
        return candidates.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static readonly string[] DomesticExtraHosts =
    [
        "bmclapi2.bangbang93.com",
        "littleskin.cn",
        "mod.mcimirror.top",
        "cdn.jsdelivr.net",
        "fastly.jsdelivr.net"
    ];

    internal static bool IsDomesticDirectHost(Uri? uri)
    {
        if (uri is null) return false;
        var host = uri.Host;
        if (DomesticExtraHosts.Any(h => host.Equals(h, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase)))
            return true;
        foreach (var proxy in GitHubProxies)
        {
            if (Uri.TryCreate(proxy, UriKind.Absolute, out var pUri) && host.Equals(pUri.Host, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    internal static string NodeLabel(string candidateUrl, string directUrl)
    {
        if (string.Equals(candidateUrl, directUrl, StringComparison.Ordinal)) return "官方节点";
        if (Uri.TryCreate(candidateUrl, UriKind.Absolute, out var uri))
        {
            return uri.Host.ToLowerInvariant() switch
            {
                "cdn.jsdelivr.net" => "jsDelivr CDN",
                "fastly.jsdelivr.net" => "Fastly jsDelivr",
                "edgeone.gh-proxy.org" => "EdgeOne 加速节点",
                "cdn.gh-proxy.org" => "CDN 加速节点",
                "hk.gh-proxy.org" => "香港加速节点",
                "gh-proxy.org" => "gh-proxy 节点",
                "bmclapi2.bangbang93.com" => "BMCLAPI 镜像",
                _ => "加速镜像"
            };
        }
        return "加速镜像";
    }
}

namespace EraLauncher.Core.Infrastructure;

internal static class MirrorPolicy
{
    private const string Proxy = "https://gh-proxy.com/";
    private const string Bmcl = "https://bmclapi2.bangbang93.com";

    internal static string Https(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrWhiteSpace(uri.Host) || uri.UserInfo.Length > 0)
            throw new InvalidDataException("下载地址必须为 HTTPS，且不得包含账户信息。");
        return uri.AbsoluteUri;
    }

    internal static string[] Sources(string url, string mode, string[]? mirrors = null, bool officialFallback = false)
    {
        string primary = Https(url);
        var uri = new Uri(primary);
        var fast = uri.Host switch
        {
            "github.com" or "api.github.com" or "raw.githubusercontent.com" => Proxy + primary,
            "piston-meta.mojang.com" or "launchermeta.mojang.com" => Bmcl + uri.PathAndQuery,
            "authlib-injector.yushi.moe" => Bmcl + "/mirrors/authlib-injector" + uri.PathAndQuery,
            _ => null
        };
        if (string.Equals(mode, "official", StringComparison.OrdinalIgnoreCase))
            return officialFallback && fast != null ? [primary, fast] : [primary];
        var candidates = new List<string>();
        if (fast != null) candidates.Add(fast);
        candidates.AddRange((mirrors ?? []).Select(Https));
        candidates.Add(primary);
        return candidates.Distinct(StringComparer.Ordinal).ToArray();
    }
}

using System.Net;
using System.Net.Sockets;

namespace EraLauncher.Core.Infrastructure;

/// <summary>Only an automatic, refused loopback proxy is eligible for direct fallback.</summary>
internal static class EraHttp
{
    internal static string UserAgent => $"StarEraLauncher/{Updates.UpdateService.ResolveRunningVersion()} (https://github.com/ARE-AAC/EraLauncher)";

    internal static HttpClient Create(TimeSpan timeout, Func<string?>? proxy = null)
        => new(new AutoDirectFallbackHandler(Handler(true), Handler(false), proxy)) { Timeout = timeout };

    internal static HttpClient PublicSubscriptions { get; } = CustomFeeds();

    private static HttpClient CustomFeeds()
    {
        var handler = Handler(false);
        handler.AllowAutoRedirect = false;
        handler.UseCookies = false;
        handler.ConnectCallback = PublicFeed.Connect;
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
    }

    private static SocketsHttpHandler Handler(bool useProxy) => new()
    {
        UseProxy = useProxy,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectTimeout = TimeSpan.FromSeconds(10)
    };

    internal static bool IsDomesticDirectHost(Uri? uri) => MirrorPolicy.IsDomesticDirectHost(uri);

    internal static Uri? ExplicitProxy(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri) || uri.Host.Length == 0 ||
            uri.Scheme is not ("http" or "https" or "socks4" or "socks4a" or "socks5") ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.AbsolutePath is not ("" or "/") ||
            uri.Port == 0 || uri.UserInfo.Length > 0)
            throw new ArgumentException("代理地址须为不含账号、路径的 HTTP、HTTPS 或 SOCKS 地址。");
        return uri;
    }

    internal sealed class AutoDirectFallbackHandler : HttpMessageHandler
    {
        private readonly HttpMessageInvoker _system;
        private readonly HttpMessageInvoker _direct;
        private readonly IWebProxy? _proxy;
        private readonly Func<string?>? _configured;
        private readonly object _gate = new();
        private Uri? _address;
        private HttpMessageInvoker? _explicit;
        private bool _disposed;

        internal AutoDirectFallbackHandler(SocketsHttpHandler proxyHandler, SocketsHttpHandler directHandler,
            Func<string?>? configured = null)
        {
            _proxy = proxyHandler.UseProxy ? proxyHandler.Proxy ?? HttpClient.DefaultProxy : null;
            _system = new HttpMessageInvoker(proxyHandler);
            _direct = new HttpMessageInvoker(directHandler);
            _configured = configured;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (ExplicitProxy(_configured?.Invoke()) is { } proxy)
                return await ViaExplicitAsync(request, proxy, ct).ConfigureAwait(false);

            if (CanReplay(request) && IsDomesticDirectHost(request.RequestUri))
            {
                try { return await _direct.SendAsync(request, ct).ConfigureAwait(false); }
                catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException)
                {
                    using var retry = CloneRequest(request);
                    return await _system.SendAsync(retry, ct).ConfigureAwait(false);
                }
            }

            // Decide the route before handing ownership of a body to the transport.
            // Never buffer or resend credentials, hash POSTs or non-seekable streams.
            var local = LoopbackProxy(request.RequestUri!);
            if (!CanReplay(request) && local != null && await RefusedAsync(local, ct).ConfigureAwait(false))
                return await _direct.SendAsync(request, ct).ConfigureAwait(false);
            try { return await _system.SendAsync(request, ct).ConfigureAwait(false); }
            // Windows can surface a connect timeout before the loopback refusal arrives.
            // A timeout alone is not permission to bypass a proxy: require the separate refusal below.
            catch (Exception ex) when (local != null && CanReplay(request) && !ct.IsCancellationRequested &&
                ex is HttpRequestException { InnerException: SocketException { SocketErrorCode: SocketError.ConnectionRefused } }
                    or TaskCanceledException { InnerException: TimeoutException })
            {
                if (!await RefusedAsync(local, ct).ConfigureAwait(false)) throw;
                using var retry = CloneRequest(request);
                return await _direct.SendAsync(retry, ct).ConfigureAwait(false);
            }
        }

        private Task<HttpResponseMessage> ViaExplicitAsync(HttpRequestMessage message, Uri uri, CancellationToken ct)
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_explicit == null || _address != uri)
                {
                    var handler = Handler(true);
                    handler.Proxy = new WebProxy(uri);
                    _explicit?.Dispose();
                    _explicit = new HttpMessageInvoker(handler);
                    _address = uri;
                }
                return _explicit.SendAsync(message, ct);
            }
        }

        private Uri? LoopbackProxy(Uri destination)
        {
            if (_proxy == null || _proxy.IsBypassed(destination)) return null;
            var endpoint = _proxy.GetProxy(destination);
            return endpoint is { IsLoopback: true, Port: > 0 } && endpoint != destination ? endpoint : null;
        }

        private static async Task<bool> RefusedAsync(Uri proxy, CancellationToken ct)
        {
            using var socket = new TcpClient();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(4));
            try { await socket.ConnectAsync(proxy.IdnHost, proxy.Port, limit.Token).ConfigureAwait(false); }
            catch (SocketException e) { return e.SocketErrorCode == SocketError.ConnectionRefused; }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return false; }
            return false;
        }

        private static bool CanReplay(HttpRequestMessage r) =>
            r.Content == null && (r.Method == HttpMethod.Get || r.Method == HttpMethod.Head);

        private static HttpRequestMessage CloneRequest(HttpRequestMessage src)
        {
            var clone = new HttpRequestMessage(src.Method, src.RequestUri)
                { Version = src.Version, VersionPolicy = src.VersionPolicy };
            foreach (var h in src.Headers) clone.Headers.TryAddWithoutValidation(h.Key, h.Value);
            foreach (var o in src.Options) clone.Options.Set(new HttpRequestOptionsKey<object?>(o.Key), o.Value);
            return clone;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                lock (_gate)
                {
                    _disposed = true;
                    _explicit?.Dispose();
                }
                _system.Dispose();
                _direct.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

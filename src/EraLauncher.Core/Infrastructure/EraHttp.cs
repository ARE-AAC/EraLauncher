using System.Net;
using System.Net.Sockets;

namespace EraLauncher.Core.Infrastructure;

/// <summary>
/// Shared HttpClient factory with automatic direct fallback when a stale local VPN/system proxy
/// (e.g. 127.0.0.1:7892 after closing Clash/v2ray) actively refuses connections.
/// </summary>
internal static class EraHttp
{
    internal static HttpClient Create(TimeSpan timeout)
        => new(new AutoDirectFallbackHandler(), disposeHandler: true) { Timeout = timeout };

    internal static bool IsDomesticDirectHost(Uri? uri) => MirrorPolicy.IsDomesticDirectHost(uri);

    internal sealed class AutoDirectFallbackHandler : HttpMessageHandler
    {
        private readonly SocketsHttpHandler _systemProxy;
        private readonly SocketsHttpHandler _direct;
        private readonly HttpMessageInvoker _proxyInvoker;
        private readonly HttpMessageInvoker _directInvoker;

        internal AutoDirectFallbackHandler() : this(
            new SocketsHttpHandler
            {
                UseProxy = true,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                ConnectTimeout = TimeSpan.FromSeconds(10)
            },
            new SocketsHttpHandler
            {
                UseProxy = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                ConnectTimeout = TimeSpan.FromSeconds(10)
            })
        { }

        internal AutoDirectFallbackHandler(SocketsHttpHandler proxyHandler, SocketsHttpHandler directHandler)
        {
            _systemProxy = proxyHandler;
            _direct = directHandler;
            _proxyInvoker = new HttpMessageInvoker(_systemProxy, disposeHandler: false);
            _directInvoker = new HttpMessageInvoker(_direct, disposeHandler: false);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var canClone = request.Content is null;

            // Domestic mirrors and China-friendly CDNs work faster and avoid dead VPN proxies via direct connect first.
            if (canClone && IsDomesticDirectHost(request.RequestUri))
            {
                try
                {
                    return await _directInvoker.SendAsync(request, cancellationToken);
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException)
                {
                    using var retry = CloneRequest(request);
                    return await _proxyInvoker.SendAsync(retry, cancellationToken);
                }
            }

            try
            {
                return await _proxyInvoker.SendAsync(request, cancellationToken);
            }
            catch (Exception ex) when (canClone && !cancellationToken.IsCancellationRequested &&
                (ex is TaskCanceledException || (ex is HttpRequestException hre && IsDeadProxyFailure(hre))))
            {
                using var retry = CloneRequest(request);
                return await _directInvoker.SendAsync(retry, cancellationToken);
            }
        }

        private static bool IsDeadProxyFailure(HttpRequestException ex)
        {
            for (Exception? cur = ex; cur != null; cur = cur.InnerException)
            {
                if (cur is SocketException se && se.SocketErrorCode is SocketError.ConnectionRefused
                    or SocketError.HostUnreachable or SocketError.NetworkUnreachable or SocketError.TimedOut)
                    return true;
                if (cur.Message.Contains("127.0.0.1", StringComparison.Ordinal) ||
                    cur.Message.Contains("localhost", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static HttpRequestMessage CloneRequest(HttpRequestMessage src)
        {
            var clone = new HttpRequestMessage(src.Method, src.RequestUri) { Version = src.Version };
            foreach (var h in src.Headers) clone.Headers.TryAddWithoutValidation(h.Key, h.Value);
            return clone;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _proxyInvoker.Dispose();
                _directInvoker.Dispose();
                _systemProxy.Dispose();
                _direct.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

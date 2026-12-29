using System.Net;
using System.Net.Sockets;
using System.Text;
using EraLauncher.Core.Config;
using EraLauncher.Core.Infrastructure;
using EraLauncher.Core.Localization;
using EraLauncher.Core.Maintenance;
using EraLauncher.Core.Multiplayer;
using EraLauncher.Core.News;
using EraLauncher.Core.Tests.M3;

namespace EraLauncher.Core.Tests.M7;

public sealed class NewsTranslationAuditTests : Fixture
{
    [Fact]
    public void OrdinaryProseRetainsNamesWarehouseWordsAndJoiners()
    {
        Assert.False(WebTranslationGlossary.TryTranslate("Licensed drivers only", "zh-CN", out _));
        Assert.Equal("莫德林的库存位置", WebTranslationGlossary.CleanOutput(
            "莫德林的库存位置", "zh-CN", "Warehouse inventory location"));
        Assert.Equal("👩‍💻", WebTranslationGlossary.CleanOutput("👩‍💻", "en-US", "test"));
        Assert.Equal("CurseForge", WebTranslationGlossary.CleanOutput("诅咒锻造", "zh-CN", "CurseForge"));
    }

    [Fact]
    public void ProperNounsLicensesAndFilenamesArePreservedAcrossRealWebPages()
    {
        foreach (var token in new[] { "MIT", "Apache-2.0", "GPL-3.0", "BSD-3-Clause", "Fabric", "Forge", "NeoForge", "Quilt", "latest.json", "corpsegraves.json" })
        {
            Assert.True(WebTranslationGlossary.TryTranslate(token, "zh-CN", out var kept));
            Assert.Equal(token, kept);
        }
        Assert.True(WebTranslationGlossary.TryTranslate("MIT License", "zh-CN", out var cnLic));
        Assert.Equal("MIT 开源协议", cnLic);
        Assert.True(WebTranslationGlossary.TryTranslate("MIT License", "zh-TW", out var twLic));
        Assert.Equal("MIT 授權協議", twLic);
        // Ordinary English sentences starting with those words must still go through neural translation.
        Assert.False(WebTranslationGlossary.TryTranslate("Forge ahead into the dungeon", "zh-CN", out _));
        Assert.False(WebTranslationGlossary.TryTranslate("Fabricate a better shield", "zh-CN", out _));
    }

    [Fact]
    public async Task ControllableSlowSourceTimeoutLeavesZeroHalfWriteOrTempFiles()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var serverStop = new CancellationTokenSource();
        var serverTask = Task.Run(async () =>
        {
            try
            {
                using var tcp = await listener.AcceptTcpClientAsync(serverStop.Token);
                await using var stream = tcp.GetStream();
                var reqBuf = new byte[1024];
                _ = await stream.ReadAsync(reqBuf, serverStop.Token);
                var header = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 65536\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(header, serverStop.Token);
                var chunk = new byte[1024];
                for (int i = 0; i < 64; i++)
                {
                    await stream.WriteAsync(chunk, serverStop.Token);
                    await stream.FlushAsync(serverStop.Token);
                    await Task.Delay(150, serverStop.Token); // ~9.6s total > 5s drain window
                }
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
        });

        var dir = Path.Combine(Paths.CacheDir, "slow-drain-check");
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, "slow-sample.bin");
        using var innerHttp = new HttpClient(new SocketsHttpHandler { UseProxy = false });
        using var http = new HttpClient(new AsyncFake(async (req, ct) =>
        {
            var forward = new HttpRequestMessage(req.Method, $"http://127.0.0.1:{port}{req.RequestUri!.PathAndQuery}");
            var resp = await innerHttp.SendAsync(forward, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.RequestMessage = req;
            return resp;
        }));
        var client = new ResilientDownloadClient(http, 30);
        using var drainTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(1.2));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.DownloadAsync([("SlowLocal", "https://slow.local/slow")], null, dest, 1 << 20, 1, (_, _) => { }, drainTimeout.Token));

        serverStop.Cancel();
        await serverTask;
        Assert.False(File.Exists(dest));
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact]
    public void LocalFilesReplaceLeavesZeroHalfWriteOrTempWhenCancelledMidStream()
    {
        var dir = Path.Combine(Paths.CacheDir, "atomic-cancel");
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, "target.dat");
        Assert.Throws<OperationCanceledException>(() =>
            LocalFiles.Replace(dest, s =>
            {
                s.Write(new byte[4096]);
                throw new OperationCanceledException();
            }));
        Assert.False(File.Exists(dest));
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task RejectedTicketIsRefreshedOnceAndReplacementIsRetained(int status)
    {
        int tickets = 0, posts = 0;
        using var http = new HttpClient(new Fake(req =>
        {
            if (req.RequestUri!.Host != "www.bing.com") return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            if (req.Method == HttpMethod.Get)
                return Ok("params_AbusePreventionHelper = [100,\"token" + ++tickets + "\"]");
            if (++posts == 1) return new HttpResponseMessage((HttpStatusCode)status);
            return Ok("""[{"translations":[{"text":"已翻译"}]}]""");
        }));
        using var provider = new WebOnlineProviders(http);
        foreach (var word in new[] { "after work", "before sunset" })
        {
            var result = await provider.TranslateAllAsync("zh-CN", [word], default);
            Assert.Equal("已翻译", result[word]);
        }
        Assert.Equal(2, tickets);
        Assert.Equal(3, posts);
    }

    [Fact]
    public async Task RateLimitStopsFurtherRequestsAndCallerCancellationWins()
    {
        int calls = 0;
        using var http = new HttpClient(new Fake(req =>
        {
            if (req.RequestUri!.Host == "clients5.google.com") calls++;
            return new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        }));
        using var provider = new WebOnlineProviders(http);
        Assert.Empty(await provider.TranslateAllAsync("zh-CN", ["first page"], default));
        Assert.Empty(await provider.TranslateAllAsync("zh-CN", ["second page"], default));
        Assert.Equal(1, calls);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            provider.TranslateAllAsync("zh-CN", ["third page"], new CancellationToken(true)));
    }

    [Fact]
    public async Task NewsConcurrentColdReadsShareOneFetchAndChangingFeedsInvalidatesIt()
    {
        using var config = new ConfigStore(Paths);
        int calls = 0;
        using var http = new HttpClient(new Fake(req =>
        {
            if (req.RequestUri!.Host != "example.org") return new HttpResponseMessage(HttpStatusCode.NotFound);
            Interlocked.Increment(ref calls);
            return Ok("<rss><channel><item><title>Update</title></item></channel></rss>");
        }));
        var svc = new NewsService(Paths, config, http);
        await config.SaveAsync(new LauncherConfig { CustomNewsRssUrls = ["https://example.org/one"] });
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => svc.FetchFeedAsync("rss")));
        Assert.Equal(1, calls);
        Assert.Single(results.Where(x => !x.FromCache));
        await config.SaveAsync(config.Current with { CustomNewsRssUrls = ["https://example.org/two"] });
        var changed = await svc.FetchFeedAsync("rss");
        Assert.False(changed.FromCache);
        Assert.Equal("https://example.org/two", Assert.Single(changed.Items).Url);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task FeedPolicyRequiresPublicHttpsAndPlainBoundedXml()
    {
        Assert.True(PublicFeed.Allowed(new Uri("https://example.org/articles")));
        Assert.False(PublicFeed.Allowed(new Uri("http://example.org/articles")));
        Assert.False(PublicFeed.PublicAddress(IPAddress.Loopback.MapToIPv6()));
        Assert.False(PublicFeed.PublicAddress(IPAddress.IPv6Loopback));
        Assert.False(PublicFeed.PublicAddress(IPAddress.Any));
        using var http = new HttpClient(new Fake(_ => Ok("<!DOCTYPE rss><rss/>")));
        var warnings = new List<string>();
        await NewsSourceFetchers.FetchFeedXmlAsync(http, "https://example.org/feed", "rss", null, 1, [], warnings, new(), default);
        Assert.Single(warnings);
        using var content = new StringContent("larger than four");
        await Assert.ThrowsAsync<IOException>(() => HttpBody.TextAsync(content, 4, default));
    }

    [Fact]
    public async Task PortHandshakeCleansUpAfterPublicationAndCancellation()
    {
        var path = Path.Combine(Paths.CacheDir, "response.json");
        File.WriteAllText(path, "{\"port\":24680}");
        Assert.Equal(24680, await EraLauncher.Core.Multiplayer.TerracottaHandshake.WaitAsync(path, default));
        Assert.False(File.Exists(path));
        File.WriteAllText(path, "{");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            EraLauncher.Core.Multiplayer.TerracottaHandshake.WaitAsync(path, new CancellationToken(true)));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void RejectOversizeJarIconWithoutLosingDisplayName()
    {
        var path = Path.Combine(Paths.CacheDir, "art.jar");
        Archive(path, ("fabric.mod.json", """{"id":"demo","name":"Demo","icon":"logo.png"}"""),
            ("logo.png", new string('A', 524289)));
        var detail = ModJarInspector.Inspect(path, true);
        Assert.Equal("Demo", detail.DisplayName);
        Assert.Null(detail.IconDataUrl);
    }

    [Fact]
    public void NonObjectJarMetadataDoesNotInterruptInspection()
    {
        var file = Path.Combine(Paths.CacheDir, "bad.jar");
        Archive(file, ("fabric.mod.json", "[]"));
        var result = ModJarInspector.Inspect(file, true);
        Assert.NotNull(result);
    }

    private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(send(request));
    }

    private sealed class AsyncFake(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => send(request, ct);
    }
}

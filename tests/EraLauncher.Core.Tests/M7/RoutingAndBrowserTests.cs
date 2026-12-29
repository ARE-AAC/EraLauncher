using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using EraLauncher.Core.Config;
using EraLauncher.Core.Infrastructure;
using EraLauncher.Core.Localization;
using EraLauncher.Core.Tests.M3;
using EraLauncher.Host;

namespace EraLauncher.Core.Tests.M7;

public sealed class RoutingAndBrowserTests : Fixture
{
    [Theory]
    [InlineData("zh-CN", "彻底退出")]
    [InlineData("zh-TW", "完全結束")]
    [InlineData("en-US", "Quit")]
    public async Task TrayLabelsAndChangeSignalsFollowCommittedSettings(string language, string quit)
    {
        using var config = new ConfigStore(Paths);
        var updates = new List<string>();
        config.Changed += () => updates.Add(TrayLabels.For(config.Current.UiLanguage).Exit);
        await config.SaveAsync(new LauncherConfig { CloseToTray = true, UiLanguage = language });
        await config.SaveAsync(config.Current with { ThemeMode = "dark" });
        Assert.Equal(quit, Assert.Single(updates));
        using var reopened = new ConfigStore(Paths);
        Assert.Equal(quit, TrayLabels.For((await reopened.LoadAsync()).UiLanguage).Exit);
    }

    [Theory]
    [InlineData("ftp://proxy.example")]
    [InlineData("http://localhost:8080/auth")]
    [InlineData("http://a:b@localhost:1234")]
    [InlineData("not a proxy")]
    public async Task InvalidProxyNeverReplacesLastWorkingConfiguration(string invalid)
    {
        using var config = new ConfigStore(Paths);
        var first = new LauncherConfig { ProxyUrl = "http://127.0.0.1:7890" };
        await config.SaveAsync(first);
        await Assert.ThrowsAsync<ArgumentException>(() => config.SaveAsync(first with { ProxyUrl = invalid }));
        Assert.Equal(first.ProxyUrl, (await config.LoadAsync()).ProxyUrl);
    }

    [Fact]
    public async Task BodyIsSentOnceWhenAutomaticProxyRefusesAndNeverBypassesExplicitProxy()
    {
        using var abort = new CancellationTokenSource(TimeSpan.FromSeconds(18));
        using var dead = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        dead.Bind(new IPEndPoint(IPAddress.Loopback, 0)); // reserve port without listening
        var proxy = "http://" + dead.LocalEndPoint;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string destination = "http://" + listener.LocalEndpoint + "/query";
        string? explicitProxy = null;
        using var http = new HttpClient(new EraHttp.AutoDirectFallbackHandler(
            new SocketsHttpHandler { Proxy = new WebProxy(proxy) },
            new SocketsHttpHandler { UseProxy = false }, () => explicitProxy));
        var received = RespondAsync(listener, abort.Token);
        using var requestBody = new StreamContent(new MemoryStream("query-data"u8.ToArray()));
        using var response = await http.PostAsync(destination, requestBody, abort.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("query-data", await received);
        explicitProxy = proxy;
        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetStringAsync(destination, abort.Token));
        Assert.False(listener.Pending());
    }

    private static async Task<string> RespondAsync(TcpListener listener, CancellationToken ct)
    {
        using var tcp = await listener.AcceptTcpClientAsync(ct);
        var stream = tcp.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII);
        while (await reader.ReadLineAsync(ct) is { Length: > 0 }) { }
        var buffer = new char[10];
        int n = await reader.ReadBlockAsync(buffer, ct);
        await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), ct);
        return new string(buffer, 0, n);
    }

    [Theory]
    [InlineData("first [ERA1]\nsecond [ERA0]")]
    [InlineData("first [ERA0]second [ERA1]")]
    [InlineData("first [ERA0]\nextra\u2028second [ERA1]")]
    [InlineData("first [ERA0]\n [ERA1]")]
    [InlineData("first\nsecond")]
    public void TranslationRefusesShiftedOrAmbiguousResponses(string text)
    {
        Assert.False(WebTranslationLines.TryAlign(text, 2, out _));
        Assert.True(WebTranslationLines.TryAlign("first [ERA0]\r\nsecond [ERA1]", 2, out var valid));
        Assert.Collection(valid, row => Assert.Equal("first", row), row => Assert.Equal("second", row));
        Assert.True(WebTranslationLines.TryAlign("第一行 [ERA 0]\n第二行【ERA1】。", 2, out var normalized));
        Assert.Collection(normalized, row => Assert.Equal("第一行", row), row => Assert.Equal("第二行。", row));
    }

    [Fact]
    public async Task MisalignedBatchRetriesSinglesAndNeverSendsVersionsOrTruncatedText()
    {
        using var cfg = new ConfigStore(Paths);
        using var fake = new TranslationHandler();
        using var http = new HttpClient(fake);
        using var tr = new WebPageTranslator(Paths, cfg, new ModelManager(Paths, http), http);
        string longText = new('a', 481);
        string[] src = ["Water birds", "Flying fish", "v1.21.1", longText, "Flying fish"];
        string[] expected = ["水鸟", "飞鱼", "v1.21.1", longText, "飞鱼"];
        Assert.Equal(expected, await tr.TranslateBatchAsync("zh-CN", src));
        Assert.Equal(3, fake.Calls);
        Assert.Equal(expected, await tr.TranslateBatchAsync("zh-CN", src));
        Assert.Equal(3, fake.Calls);
    }

    private sealed class TranslationHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            var query = Uri.UnescapeDataString(request.RequestUri!.Query);
            string value = query.Contains("[ERA0]", StringComparison.Ordinal) ? "飞鱼 [ERA1]\n水鸟 [ERA0]"
                : query.Contains("Water birds", StringComparison.Ordinal) ? "水鸟" : "飞鱼";
            var json = JsonSerializer.Serialize(new { responseData = new { translatedText = value } });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }
}

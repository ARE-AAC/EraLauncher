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

    [Fact]
    public async Task LongMultiSentenceParagraphTranslatesViaSentenceChunksWithoutTruncation()
    {
        using var cfg = new ConfigStore(Paths);
        using var fake = new ChunkTranslationHandler();
        using var http = new HttpClient(fake);
        using var tr = new WebPageTranslator(Paths, cfg, new ModelManager(Paths, http), http);
        var s1 = "AuthCore provides full server-side authentication for Fabric, Forge, NeoForge, and Velocity proxies with Redis single sign-on support and zero client installation needed. ";
        var s2 = "Every join path passes through a seven-layer detection stack with risk-score captchas, brute-force lockouts, honeypots, CIDR rules, and bounded memory caches. ";
        var s3 = "Administrators can also dry-run configuration integrity checks with /authcore validate and monitor activity from an optional local web dashboard. ";
        var s4 = "Each released jar works as both a server mod and a proxy plugin while keeping memory flat under join storms.";
        var longParagraph = s1 + s2 + s3 + s4;
        Assert.True(Encoding.UTF8.GetByteCount(longParagraph) > 480);

        var translated = await tr.TranslateBatchAsync("zh-CN", [longParagraph]);
        Assert.Single(translated);
        Assert.StartsWith("中文段1", translated[0], StringComparison.Ordinal);
        Assert.Contains("中文段2", translated[0], StringComparison.Ordinal);
        Assert.True(fake.Calls >= 2);
    }

    [Fact]
    public void ModJarInspector_ReadsNeoForgeAndFabricMetadataIconDepsAndZhLang()
    {
        var neoJar = Path.Combine(Paths.DataRoot, "bohemia-sample-1.2.3.jar");
        Archive(neoJar,
            ("META-INF/MANIFEST.MF", "Manifest-Version: 1.0\r\nImplementation-Version: 1.2.3\r\n"),
            ("META-INF/neoforge.mods.toml", """
                license="MIT"
                issueTrackerURL="https://github.com/ARE-AAC/EraLauncher/issues"
                [[mods]]
                modId="bohemia_core"
                version="${file.jarVersion}"
                displayName="Bohemia Chronicles Core"
                displayURL="https://modrinth.com/mod/bohemia"
                logoFile="icon.png"
                authors="ARE-AAC"
                description='''
                Medieval Bohemia realism mod.
                Supports NPC workshops.
                '''
                [[dependencies.bohemia_core]]
                modId="neoforge"
                type="required"
                versionRange="[21.1,)"
                [[dependencies.bohemia_core]]
                modId="jei"
                type="optional"
                versionRange="*"
                """),
            ("assets/bohemia_core/lang/zh_cn.json", """{"item.bohemia.sword":"波西米亚长剑","item.bohemia.shield":"盾牌"}"""));

        // Inject valid PNG icon into the NeoForge JAR
        using (var zip = System.IO.Compression.ZipFile.Open(neoJar, System.IO.Compression.ZipArchiveMode.Update))
        {
            var iconEntry = zip.CreateEntry("icon.png");
            using var s = iconEntry.Open();
            var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 0, 0, 0, 1, 0, 0, 0, 1 };
            s.Write(png, 0, png.Length);
        }

        var neo = EraLauncher.Core.Maintenance.ModJarInspector.Inspect(neoJar, enabled: true);
        Assert.Equal("NeoForge", neo.Loader);
        Assert.Equal("bohemia_core", neo.ModId);
        Assert.Equal("Bohemia Chronicles Core", neo.DisplayName);
        Assert.Equal("1.2.3", neo.Version);
        Assert.Equal("ARE-AAC", neo.Authors);
        Assert.Equal("MIT", neo.License);
        Assert.Contains("Medieval Bohemia realism mod.", neo.Description);
        Assert.Equal("https://modrinth.com/mod/bohemia", neo.HomepageUrl);
        Assert.StartsWith("data:image/png;base64,", neo.IconDataUrl, StringComparison.Ordinal);
        Assert.True(neo.HasChineseLang);
        Assert.Equal(2, neo.LangKeyCount);
        Assert.Contains(neo.Dependencies, d => d.ModId == "neoforge" && d.Mandatory);
        Assert.Contains(neo.Dependencies, d => d.ModId == "jei" && !d.Mandatory);

        var fabJar = Path.Combine(Paths.DataRoot, "fabric-demo.jar.disabled");
        Archive(fabJar, ("fabric.mod.json", """
            {
              "id": "demo_fab",
              "name": "Demo Fabric Mod",
              "version": "2.0.0",
              "description": "Fabric test description",
              "license": "Apache-2.0",
              "authors": ["Alice", {"name": "Bob"}],
              "contact": {"homepage": "https://example.org/demo"},
              "depends": {"fabricloader": ">=0.15.0"}
            }
            """));

        var fab = EraLauncher.Core.Maintenance.ModJarInspector.Inspect(fabJar, enabled: false);
        Assert.Equal("Fabric", fab.Loader);
        Assert.False(fab.Enabled);
        Assert.Equal("demo_fab", fab.ModId);
        Assert.Equal("Demo Fabric Mod", fab.DisplayName);
        Assert.Equal("2.0.0", fab.Version);
        Assert.Equal("Alice, Bob", fab.Authors);
        Assert.False(fab.HasChineseLang);
        Assert.Contains(fab.Dependencies, d => d.ModId == "fabricloader" && d.Mandatory);

        // Modrinth datapack-to-NeoForge inline table TOML + safe handling of unknown backslash escapes
        var inlineJar = Path.Combine(Paths.DataRoot, "tidal-towns-2.0.jar");
        Archive(inlineJar, ("META-INF/neoforge.mods.toml", """
            license = 'All-Rights-Reserved'
            mods = [
                { modId = 'mr_tidal_towns', version = '2.0', displayName = "Tidal \xTowns", description = 'Floating villages.', authors = 'joshieman', displayURL = 'https://modrinth.com/datapack/tidal-towns' },
            ]
            """));
        var inline = EraLauncher.Core.Maintenance.ModJarInspector.Inspect(inlineJar, enabled: true);
        Assert.Equal("NeoForge", inline.Loader);
        Assert.Equal("mr_tidal_towns", inline.ModId);
        Assert.Equal("2.0", inline.Version);
        Assert.Equal(@"Tidal \xTowns", inline.DisplayName);
        Assert.Equal("joshieman", inline.Authors);
        Assert.Equal("Floating villages.", inline.Description);
    }

    [Fact]
    public async Task WebTranslatorHandlesSidebarMetadataPatternsCleaningAndBingFallback()
    {
        using var cfg = new ConfigStore(Paths);
        using var handler = new BingFallbackStub();
        using var http = new HttpClient(handler);
        using var tr = new WebPageTranslator(Paths, cfg, new ModelManager(Paths, http), http);

        // Instant glossary & metadata patterns require 0 network calls
        var instant = await tr.TranslateBatchAsync("zh-CN", [
            "Licensed MIT",
            "Published 8 months ago",
            "Updated 5 minutes ago",
            "Member",
            "Creators"
        ]);
        Assert.Equal(["开源协议：MIT", "发布于 8 个月前", "更新于 5 分钟前", "成员", "创作者"], instant);
        Assert.Equal(0, handler.BingCalls);

        // When Google clients5 fails (e.g. China direct no-VPN), Bing neural MT translates cleanly + strips zero-width chars
        var live = await tr.TranslateBatchAsync("zh-CN", [
            "the time left until it despawns on Modrinth",
            "restore all items to their original inventory slots"
        ]);
        Assert.Equal("在 Modrinth 上距离消失的剩余时间", live[0]);
        Assert.Equal("将所有物品恢复到原有物品栏槽位", live[1]);
        Assert.True(handler.BingCalls >= 1);
    }

    private sealed class BingFallbackStub : HttpMessageHandler
    {
        public int BingCalls { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!.AbsoluteUri;
            if (uri.Contains("clients5.google.com", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            if (uri.Equals("https://www.bing.com/translator", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""<script>var params_AbusePreventionHelper = [123456,"tok-abc",3600000];IG:"IG999"</script>""")
                };
            }
            if (uri.Contains("bing.com/ttranslatev3", StringComparison.Ordinal))
            {
                BingCalls++;
                var body = await request.Content!.ReadAsStringAsync(ct);
                var text = body.Contains("ERA0", StringComparison.Ordinal)
                    ? "在 莫德林 上距离消失的剩余时间\u200B [ERA0]\n将所有物品恢复到原始库存位置 [ERA1]"
                    : "在 莫德林 上距离消失的剩余时间";
                var json = JsonSerializer.Serialize(new[] { new { translations = new[] { new { text } } } });
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public async Task NewsService_AggregatesJavaPatchNotesLoadersAndVisualChannels()
    {
        using var cfg = new ConfigStore(Paths);
        using var handler = new MultiSourceNewsStub();
        using var http = new HttpClient(handler);
        var svc = new EraLauncher.Core.News.NewsService(Paths, cfg, http);

        // Legacy cache JSON without cacheVersion must never be treated as current
        File.WriteAllText(Paths.NewsCacheFile, """{"items":[{"id":"stale","title":"Old 2024","summary":"","category":"official","sourceName":"Old","url":"https://example.com","publishedUtc":"2024-01-01T00:00:00Z"}],"fetchedUtc":"2099-01-01T00:00:00Z"}""");

        var all = await svc.FetchFeedAsync("all", forceRefresh: false);
        Assert.False(all.FromCache);
        Assert.DoesNotContain(all.Items, i => i.Id == "stale");
        Assert.Contains(all.Items, i => i.Category == "changelog" && i.Title.Contains("26.4.1"));
        Assert.Contains(all.Items, i => i.Category == "loader" && i.SourceName == "NeoForge 官方");
        Assert.Contains(all.Items, i => i.Category == "loader" && i.SourceName == "Fabric 官方");
        Assert.Contains(all.Items, i => i.Category == "visuals" && i.Title.Contains("Photon"));
        Assert.Equal(3, all.CacheVersion);

        var onlyLoaders = await svc.FetchFeedAsync("loader", forceRefresh: false);
        Assert.True(onlyLoaders.FromCache);
        Assert.Equal(2, onlyLoaders.Items.Count);
    }

    private sealed class MultiSourceNewsStub : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var u = request.RequestUri!.AbsoluteUri;
            string body;
            if (u.Contains("javaPatchNotes.json", StringComparison.Ordinal))
            {
                body = """{"entries":[{"id":"26-4-1","title":"Minecraft: Java Edition 26.4.1","version":"26.4.1","type":"release","date":"2026-12-17T14:36:40Z","shortText":"Bug fixes.","image":{"url":"/v2/images/a.jpg"}}]}""";
            }
            else if (u.Contains("neoforged.net", StringComparison.Ordinal))
            {
                body = """<rss><channel><item><title>NeoForge 21.1 Update</title><link>https://neoforged.net/news/1</link><description>Release notes</description><pubDate>Mon, 15 Dec 2026 00:00:00 GMT</pubDate></item></channel></rss>""";
            }
            else if (u.Contains("fabricmc.net", StringComparison.Ordinal))
            {
                body = """<feed xmlns="http://www.w3.org/2005/Atom"><entry><title>Fabric Installer 2.0</title><link href="https://fabricmc.net/2026/12/17/installer.html"/><summary>New UI</summary><updated>2026-12-17T00:00:00Z</updated></entry></feed>""";
            }
            else if (u.Contains("project_type%3Ashader", StringComparison.OrdinalIgnoreCase) || u.Contains("project_type:shader", StringComparison.OrdinalIgnoreCase))
            {
                body = """{"hits":[{"slug":"photon-shader","project_type":"shader","title":"Photon Shaders","description":"Atmospheric lighting","date_modified":"2026-12-20T00:00:00Z"}]}""";
            }
            else
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8) });
        }
    }

    private sealed class ChunkTranslationHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.Host.Equals("api.mymemory.translated.net", StringComparison.OrdinalIgnoreCase) != true)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            var n = ++Calls;
            var json = JsonSerializer.Serialize(new { responseData = new { translatedText = $"中文段{n}。" } });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }

    private sealed class TranslationHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.Host.Equals("api.mymemory.translated.net", StringComparison.OrdinalIgnoreCase) != true)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            Calls++;
            var query = Uri.UnescapeDataString(request.RequestUri!.Query);
            string value = query.Contains("[ERA0]", StringComparison.Ordinal) ? "飞鱼 [ERA1]\n水鸟 [ERA0]"
                : query.Contains("Water birds", StringComparison.Ordinal) ? "水鸟" : "飞鱼";
            var json = JsonSerializer.Serialize(new { responseData = new { translatedText = value } });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }
}

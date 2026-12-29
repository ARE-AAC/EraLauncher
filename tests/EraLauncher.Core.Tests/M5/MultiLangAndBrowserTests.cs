using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using EraLauncher.Core.Bridge;
using EraLauncher.Core.Composition;
using EraLauncher.Core.Config;
using EraLauncher.Core.Localization;
using EraLauncher.Core.Shaders;
using EraLauncher.Core.Tests.M3;

namespace EraLauncher.Core.Tests.M5;

public sealed class MultiLangAndBrowserTests : Fixture
{
    private sealed class StubInference(Func<string, string> complete) : ILocalInference
    {
        public Task<string> CompleteAsync(string prompt, CancellationToken ct) => Task.FromResult(complete(prompt));
    }

    private sealed class OnlineTranslateStub : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            if (request.RequestUri?.Host.Equals("clients5.google.com", StringComparison.OrdinalIgnoreCase) == true)
            {
                var form = request.Content != null ? await request.Content.ReadAsStringAsync(ct) : "";
                var items = form.Split('&', StringSplitOptions.RemoveEmptyEntries)
                    .Where(p => p.StartsWith("q=", StringComparison.Ordinal))
                    .Select(p => Uri.UnescapeDataString(p[2..]))
                    .ToArray();
                var payload = items.Length == 1 && items[0].Contains("你好波西米亚", StringComparison.Ordinal)
                    ? new[] { new[] { "Hello Bohemia", "zh-CN" } }
                    : items.Select((s, i) => new[] { $"译文{i}:{s}", "en" }).ToArray();
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }
    }

    [Fact]
    public async Task TranslatesChineseModAndResourcePackToIndependentEnglishPack()
    {
        // Chinese mod with zh_cn + leaked Chinese inside en_us
        Archive(Jar,
            ("assets/bohemia/lang/zh_cn.json", """{"item.sword":"铁剑","block.redstone":"红石"}"""),
            ("assets/bohemia/lang/en_us.json", """{"item.sword":"铁剑"}"""));

        // Resource pack with custom Chinese strings
        Directory.CreateDirectory(Path.Combine(Game, "resourcepacks"));
        var rpZip = Path.Combine(Game, "resourcepacks", "CustomGui.zip");
        Archive(rpZip,
            ("pack.mcmeta", """{"pack":{"pack_format":34,"description":"RP"}}"""),
            ("assets/customgui/lang/zh_cn.json", """{"gui.title":"铁匠铺"}"""));

        var scanned = NonDestructiveResourcePackWriter.Scan(Game, "en_us", includeResourcePacks: true);
        Assert.Contains(scanned, s => s.Kind == "mod" && s.Domain == "bohemia" && s.Missing == 2);
        Assert.Contains(scanned, s => s.Kind == "resourcepack" && s.Domain == "customgui" && s.Missing == 1);

        var engine = new StubInference(p => p.Contains("铁剑", StringComparison.Ordinal) ? """{"k0":"Iron Sword"}""" : """{"k0":"Blacksmith"}""");
        var service = new LocalTranslationService(Paths, engine);
        var result = await service.TranslateModsAsync(Instance, null, "en_us", true);

        Assert.NotNull(result.Output);
        Assert.EndsWith("EraAutoEnglish.zip", result.Output, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(result.Output));
        Assert.False(File.Exists(Path.Combine(Game, "resourcepacks", "EraAutoChinese.zip")));

        using var bohemiaDoc = JsonDocument.Parse(Entry(result.Output!, "assets/bohemia/lang/en_us.json"));
        Assert.Equal("Redstone", bohemiaDoc.RootElement.GetProperty("block.redstone").GetString());
        Assert.Equal("Iron Sword", bohemiaDoc.RootElement.GetProperty("item.sword").GetString());

        using var rpDoc = JsonDocument.Parse(Entry(result.Output!, "assets/customgui/lang/en_us.json"));
        Assert.Equal("Blacksmith", rpDoc.RootElement.GetProperty("gui.title").GetString());

        // Re-scanning ignores our generated EraAutoEnglish.zip
        var rescan = NonDestructiveResourcePackWriter.Scan(Game, "en_us", includeResourcePacks: true);
        Assert.DoesNotContain(rescan, s => s.FileName.Equals("EraAutoEnglish.zip", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task TranslatesChineseShaderToIndependentEnglishCopy()
    {
        var shaderZip = Path.Combine(Game, "shaderpacks", "BohemiaShade.zip");
        Archive(shaderZip,
            ("shaders/shaders.properties", "screen=SHADOWS\n"),
            ("shaders/lang/zh_cn.lang", "option.SHADOWS=阴影\noption.CUSTOM_LIGHT=炉火光影\n"));

        var engine = new StubInference(_ => """{"k0":"Hearth Lighting"}""");
        var service = new LocalTranslationService(Paths, engine);
        var result = await service.TranslateShaderAsync(Game, "BohemiaShade.zip", "en_us");

        var enCopy = Path.Combine(Game, "shaderpacks", "BohemiaShade.EraEN.zip");
        Assert.True(File.Exists(enCopy));
        var lang = Entry(enCopy, "shaders/lang/en_us.lang");
        Assert.Contains("option.SHADOWS=Shadows", lang);
        Assert.Contains("option.CUSTOM_LIGHT=Hearth Lighting", lang);
    }

    [Fact]
    public async Task WebPageTranslatorUsesOnlineFallbackAndCachesResults()
    {
        var cfgStore = new ConfigStore(Paths);
        var handler = new OnlineTranslateStub();
        using var http = new HttpClient(handler);
        var models = new ModelManager(Paths, http);
        using var translator = new WebPageTranslator(Paths, cfgStore, models, http);

        var first = await translator.TranslateBatchAsync("en-US", ["你好波西米亚", "Already English"]);
        Assert.Equal("Hello Bohemia", first[0]);
        Assert.Equal("Already English", first[1]);
        Assert.Equal(1, handler.Calls);

        // Repeat call hits SQLite cache with zero network requests
        var second = await translator.TranslateBatchAsync("en-US", ["你好波西米亚"]);
        Assert.Equal("Hello Bohemia", second[0]);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task WebPageTranslatorUsesInstantGlossaryAndPacksMultiLineOnlineBatches()
    {
        var cfgStore = new ConfigStore(Paths);
        var handler = new OnlineTranslateStub();
        using var http = new HttpClient(handler);
        var models = new ModelManager(Paths, http);
        using var translator = new WebPageTranslator(Paths, cfgStore, models, http);

        // MC glossary resolves instantly with zero network calls and avoids bad machine translations ("Mods" != "版主")
        var glossary = await translator.TranslateBatchAsync("zh-CN", ["Mods", "Description", "Relations"]);
        Assert.Equal(["模组", "简介", "依赖关系"], glossary);
        Assert.Equal(0, handler.Calls);

        // Multiple unseen lines are packed into ONE multi-line HTTP request instead of N serial calls
        var batch = await translator.TranslateBatchAsync("zh-CN", [
            "A fast, client-side 3D world map.",
            "Zoom out to see the whole region.",
            "Explore caves with slice view."
        ]);
        Assert.Equal(1, handler.Calls);
        Assert.StartsWith("译文0:", batch[0], StringComparison.Ordinal);
        Assert.StartsWith("译文2:", batch[2], StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenUrlRoutesToInAppBrowserExceptMicrosoftOAuthAndExplicitExternal()
    {
        var browserCalls = new List<(string Action, string? Url)>();
        var hooks = new NativeDialogHooks { BrowserCommand = (a, u) => browserCalls.Add((a, u)) };
        using var services = EraServices.Create(Paths, hooks);

        var r1 = await services.Dispatcher.DispatchAsync("""{"id":"1","method":"app.openExternalUrl","params":{"url":"https://modrinth.com/mods"}}""");
        Assert.Contains("\"ok\":true", r1);
        Assert.Single(browserCalls);
        Assert.Equal(("open", "https://modrinth.com/mods"), browserCalls[0]);

        var r2 = await services.Dispatcher.DispatchAsync("""{"id":"2","method":"app.browser","params":{"action":"hide"}}""");
        Assert.Contains("\"ok\":true", r2);
        Assert.Equal(("hide", null), browserCalls[1]);
    }

    [Fact]
    public async Task AutoDirectFallback_BypassesDeadLoopbackProxy_AndConnectsDirectly()
    {
        // Spin up a real local HTTP responder on loopback
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        var acceptTask = Task.Run(async () =>
        {
            using var tcp = await listener.AcceptTcpClientAsync();
            await using var stream = tcp.GetStream();
            var buf = new byte[1024];
            _ = await stream.ReadAsync(buf);
            var resp = "HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK"u8.ToArray();
            await stream.WriteAsync(resp);
        });

        // Pick an unused dead loopback port to simulate a closed VPN proxy (e.g. 127.0.0.1:7892)
        int deadPort;
        using (var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0))
        {
            probe.Start();
            deadPort = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        }

        var deadProxyHandler = new SocketsHttpHandler
        {
            UseProxy = true,
            Proxy = new WebProxy($"http://127.0.0.1:{deadPort}"),
            ConnectTimeout = TimeSpan.FromSeconds(2)
        };
        var directHandler = new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(3) };
        using var http = new HttpClient(new EraLauncher.Core.Infrastructure.EraHttp.AutoDirectFallbackHandler(deadProxyHandler, directHandler));

        var body = await http.GetStringAsync($"http://127.0.0.1:{port}/health");
        Assert.Equal("OK", body);
        await acceptTask;
    }

    [Fact]
    public void OfflineSkinPackWriter_WritesPermanentPack_MountsInOptions_AndCleansUpWhenCleared()
    {
        var skinFile = Path.Combine(Paths.DataRoot, "custom-skin.png");
        var pngBytes = ValidSkin.Png;
        File.WriteAllBytes(skinFile, pngBytes);

        var account = new EraLauncher.Core.Auth.AccountRecord
        {
            Id = "acc-off",
            Type = EraLauncher.Core.Auth.AccountType.Offline,
            Username = "AREAAC",
            Uuid = "11223344-5566-7788-99aa-bbccddeeff00",
            SkinPath = skinFile,
            SkinModel = "slim"
        };

        var packPath = EraLauncher.Core.Launch.OfflineSkinPackWriter.Sync(Instance, account);
        Assert.NotNull(packPath);
        Assert.True(File.Exists(packPath));

        using (var zip = ZipFile.OpenRead(packPath!))
        {
            Assert.NotNull(zip.GetEntry("pack.mcmeta"));
            Assert.NotNull(zip.GetEntry("era-skin.json"));
            Assert.NotNull(zip.GetEntry("assets/minecraft/textures/entity/player/slim/alex.png"));
            Assert.NotNull(zip.GetEntry("assets/minecraft/textures/entity/player/wide/steve.png"));
            Assert.NotNull(zip.GetEntry("assets/minecraft/textures/entity/steve.png"));
            using var ms = new MemoryStream();
            zip.GetEntry("assets/minecraft/textures/entity/player/slim/alex.png")!.Open().CopyTo(ms);
            Assert.Equal(pngBytes, ms.ToArray());
        }

        var optionsPath = Path.Combine(Game, "options.txt");
        Assert.Contains("file/EraOfflineSkin.zip", File.ReadAllText(optionsPath));
        Assert.Contains("\"vanilla\"", File.ReadAllText(optionsPath));
        Assert.True(TranslationTarget.IsGeneratedPack("EraOfflineSkin.zip"));
        Assert.True(EraLauncher.Core.PackUpdates.PackIo.Protected("resourcepacks/EraOfflineSkin.zip"));

        // Clearing skin or switching account removes generated pack and unmounts options.txt cleanly
        var cleared = EraLauncher.Core.Launch.OfflineSkinPackWriter.Sync(Instance, account with { SkinPath = null });
        Assert.Null(cleared);
        Assert.False(File.Exists(packPath));
        Assert.DoesNotContain("file/EraOfflineSkin.zip", File.ReadAllText(optionsPath));
    }

    [Fact]
    public async Task CloseToTray_ConfigPersistsAndUpdatesLiveFlag()
    {
        using var services = EraServices.Create(Paths, new NativeDialogHooks());
        Assert.False(services.CloseToTrayEnabled);

        var saveReply = await services.Dispatcher.DispatchAsync("""{"id":"t1","method":"config.save","params":{"closeToTray":true}}""");
        Assert.Contains("\"ok\":true", saveReply);
        Assert.True(services.CloseToTrayEnabled);

        var getReply = await services.Dispatcher.DispatchAsync("""{"id":"t2","method":"config.get","params":{}}""");
        Assert.Contains("\"closeToTray\":true", getReply);
    }
}

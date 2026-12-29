using System.Net;
using System.Text.Json;
using EraLauncher.Core.Config;
using EraLauncher.Core.Localization;
using EraLauncher.Core.Shaders;
using Writer = EraLauncher.Core.Localization.NonDestructiveResourcePackWriter;

namespace EraLauncher.Core.Tests.M3;

public class PlaceholderShieldTests
{
    [Theory]
    [InlineData(@"%s %d %.2f %1$s {0} §a §r \n {player} key.jump <keybind:key.sneak> [key.use]", 12)]
    [InlineData("§K%s§r\n\t%2$04d %%", 7)]
    [InlineData(@"\\n\r\t", 3)]
    public void RoundTripsInOrder(string input, int count)
    {
        var shield = new PlaceholderShield(input);
        Assert.Equal(count, shield.Masked.Count(c => c == 'P'));
        Assert.Equal("中文" + input, shield.Restore("中文" + shield.Masked));
    }

    [Theory]
    [InlineData("甲[[P1]][[P0]]")]
    [InlineData("甲[[P0]]")]
    [InlineData("甲[[P0]][[P1]]%s")]
    [InlineData("甲[[P0]][[P1]][[P1]]")]
    [InlineData("甲[[P0]][[P01]]")]
    [InlineData("甲[[P0]][[P9]]")]
    public void RejectsChangedFormat(string output)
    {
        var shield = new PlaceholderShield("test %s %d");
        Assert.Equal("test %s %d", shield.Restore(output));
    }
}

public sealed class NonDestructiveResourcePackWriterTests : Fixture
{
    private string Options => Path.Combine(Game, "options.txt");
    private readonly Dictionary<string, Dictionary<string, string>> _values = new() { ["demo"] = new() { ["x"] = "中文" } };

    [Fact]
    public void MountsLastWithoutDuplicatesOrDroppingPacks()
    {
        File.WriteAllText(Options, "lang:zh_cn\r\nresourcePacks:[\"vanilla\",\"file/EraAutoChinese.zip\",\"file/pack A.zip\"]\r\nmusic:1");
        var path = Writer.Write(Instance, _values)!;
        var before = Hash(Options);
        Writer.Write(Instance, new() { ["second"] = new() { ["other"] = "第二个" } });
        Assert.Equal(before, Hash(Options));
        Assert.Equal("lang:zh_cn\r\nresourcePacks:[\"vanilla\",\"file/pack A.zip\",\"file/EraAutoChinese.zip\"]\r\nmusic:1", File.ReadAllText(Options));
        Assert.Contains("15", Entry(path, "pack.mcmeta"));
        Assert.Contains("CFPAOrg", Entry(path, "credits.json"));
        Assert.Equal("中文", JsonDocument.Parse(Entry(path, "assets/demo/lang/zh_cn.json")).RootElement.GetProperty("x").GetString());
        Assert.Contains("other", Entry(path, "assets/second/lang/zh_cn.json"));
    }

    [Fact]
    public void InvalidOptionsAbortPublication()
    {
        File.WriteAllText(Options, "resourcePacks:invalid");
        Assert.Throws<JsonException>(() => Writer.Write(Instance, _values));
        Assert.False(File.Exists(Path.Combine(Game, "resourcepacks", Writer.Name)));
        Assert.Equal("resourcePacks:invalid", File.ReadAllText(Options));
    }

    [Fact]
    public void RejectsInvalidNamespace()
        => Assert.Throws<InvalidDataException>(() => Writer.Write(Instance, new() { ["../x"] = new() }));

    [Theory]
    [InlineData("1.16.5", 6)]
    [InlineData("1.19.4", 13)]
    [InlineData("1.20.4", 22)]
    [InlineData("1.21.1", 34)]
    [InlineData("1.21.8", 64)]
    [InlineData("1.21.10", 69)]
    [InlineData("1.21.11", 75)]
    [InlineData("26.1", 84)]
    public void WritesVersionedMetadata(string version, int expected)
    {
        var path = Writer.Write(Instance with { McVersion = version }, _values)!;
        using var doc = JsonDocument.Parse(Entry(path, "pack.mcmeta"));
        var pack = doc.RootElement.GetProperty("pack");
        Assert.Equal(expected, pack.GetProperty(expected >= 65 ? "min_format" : "pack_format").GetInt32());
        if (expected >= 65) Assert.Equal(expected, pack.GetProperty("max_format").GetInt32());
    }

    [Fact]
    public void ScansPerNamespaceSkipsBadJars()
    {
        Archive(Jar, ("assets/a/lang/en_us.json", """{"k":"Item","b":"Block"}"""),
            ("assets/a/lang/zh_cn.json", """{"k":"自定义"}"""), ("assets/b/lang/en_us.json", """{"k":"Item"}"""));
        File.WriteAllText(Path.Combine(Game, "mods", "error.jar"), "bad");
        var scan = Writer.Scan(Game);
        Assert.Equal(3, scan.Length);
        Assert.Equal(2, scan[0].Total);
        Assert.Equal(1, scan[0].Missing);
        Assert.Equal("b", scan[1].Domain);
        Assert.NotNull(scan[2].Warning);
    }
}

public sealed class LocalTranslationServiceTests : Fixture
{
    private sealed class Model(Func<string, string> infer) : ILocalInference
    {
        public int Calls { get; private set; }
        public Task<string> CompleteAsync(string prompt, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(infer(prompt));
        }
    }

    [Fact]
    public async Task MergesOnlyMissingPreservesNativeAndOriginal()
    {
        Archive(Jar, ("assets/demo/lang/en_us.json", """{"a":"Redstone","b":"Chunk","c":"§aBloom§r","d":"Unknown","e":"Energy"}"""),
            ("assets/demo/lang/zh_cn.json", """{"e":"能量值"}"""));
        var initial = Hash(Jar);
        var result = await new LocalTranslationService(Paths).TranslateModsAsync(Instance);
        Assert.Equal(3, result.Counts.Tier1);
        Assert.Equal(1, result.Counts.Missing);
        var values = JsonSerializer.Deserialize<Dictionary<string, string>>(Entry(result.Output!, "assets/demo/lang/zh_cn.json"))!;
        Assert.Equal("红石", values["a"]);
        Assert.Equal("区块", values["b"]);
        Assert.Equal("§a泛光§r", values["c"]);
        Assert.False(values.ContainsKey("e"));
        Assert.False(values.ContainsKey("d"));
        Assert.Equal(initial, Hash(Jar));
    }

    [Fact]
    public async Task InjectsGlossaryShieldsDeduplicatesAndReusesAcrossSessions()
    {
        Archive(Jar, ("assets/demo/lang/en_us.json", """{"a":"Redstone power %d","b":"Redstone power %d"}"""));
        var model = new Model(prompt =>
        {
            Assert.Contains("红石", prompt);
            Assert.Contains("[[P0]]", prompt);
            Assert.DoesNotContain("%d", prompt);
            return """{"k0":"红石信号 [[P0]]"}""";
        });
        var result = await new LocalTranslationService(Paths, model).TranslateModsAsync(Instance, "demo.jar");
        Assert.Equal(2, result.Counts.Tier2);
        Assert.Contains("%d", Entry(result.Output!, "assets/demo/lang/zh_cn.json"));
        var next = await new LocalTranslationService(Paths, model).TranslateModsAsync(Instance);
        Assert.Equal(2, next.Counts.Cached);
        Assert.Equal(1, model.Calls);
        Assert.Empty(new TranslationCacheStore(Paths).Lookup("different", ["Redstone power %d"]));
    }

    [Theory]
    [InlineData("""{"k0":"损坏"}""")]
    [InlineData("""{"k0":"中文[[P0]]","k0":"坏[[P0]]"}""")]
    [InlineData("""{"k0":"中文[[P0]]","bad":"额外"}""")]
    [InlineData("not json")]
    [InlineData("""{"k0":1}""")]
    public async Task InvalidModelOutputRetriesAndOmitsInsteadOfBreakingEnglish(string bad)
    {
        Archive(Jar, ("assets/demo/lang/en_us.json", """{"s":"Score %d"}"""));
        var model = new Model(_ => bad);
        var result = await new LocalTranslationService(Paths, model).TranslateModsAsync(Instance);
        Assert.Equal(2, model.Calls);
        Assert.Equal(1, result.Counts.Missing);
        Assert.Null(result.Output);
        Assert.False(File.Exists(Path.Combine(Game, "options.txt")));
    }

    [Fact]
    public async Task ChunksTwentyAndReports()
    {
        var en = Enumerable.Range(0, 40).ToDictionary(i => "key" + i, i => "Tool " + i);
        Archive(Jar, ("assets/demo/lang/en_us.json", JsonSerializer.Serialize(en)));
        var model = new Model(_ => JsonSerializer.Serialize(Enumerable.Range(0, 20).ToDictionary(i => "k" + i, i => "工具" + i)));
        List<TranslationProgress> progress = [];
        var result = await new LocalTranslationService(Paths, model).TranslateModsAsync(Instance, report: progress.Add);
        Assert.Equal(2, model.Calls);
        Assert.Equal(40, result.Counts.Tier2);
        Assert.Contains(progress, p => p.Tier2 == 20);
    }

    [Fact]
    public async Task PromptUsesCompactJsonAndPreservesPartialValidBatch()
    {
        Archive(Jar, ("assets/demo/lang/en_us.json", """{"a":"Visual Style","b":"Camera Settings"}"""));
        var prompts = new List<string>();
        var model = new Model(prompt =>
        {
            prompts.Add(prompt);
            // First call returns only k0 (partial); second retries only the remaining k0 ("Camera Settings")
            return prompts.Count == 1 ? """{"k0":"视觉风格"}""" : """{"k0":"相机设置"}""";
        });
        var result = await new LocalTranslationService(Paths, model).TranslateModsAsync(Instance);
        Assert.Equal(2, result.Counts.Tier2);
        Assert.Equal(2, model.Calls);
        // Must send compact single-line JSON (indented JSON makes HY-MT1.5-1.8B emit empty `{  }`)
        Assert.Contains("""{"k0":"Visual Style","k1":"Camera Settings"}""", prompts[0]);
        Assert.DoesNotContain("\n  \"k0\"", prompts[0]);
    }

    [Fact]
    public async Task ShaderCacheIsContentAddressedWithoutOverwritingPack()
    {
        Archive(Shader, ("shaders/main.glsl", "#define VOLUMETRIC_CLOUDS\n#define shadowDistance"),
            ("shaders/lang/en_US.lang", "option.shadowDistance=Shadow Distance\noption.shadowDistance.comment=Ambient Occlusion"),
            ("shaders/lang/zh_CN.lang", "option.shadowDistance=自带译名"));
        var hash = Hash(Shader);
        var result = await new LocalTranslationService(Paths).TranslateShaderAsync(Game, "Demo.zip");
        Assert.Equal(Path.Combine(Paths.CacheDir, "shader-lang", hash.ToLowerInvariant() + ".zh_cn.json"), result.Output);
        var labels = new ShaderConfigService(Paths).Inspect(Game, "Demo.zip").Pack.Chinese;
        Assert.Equal("自带译名", labels["option.shadowDistance"]);
        Assert.Equal("环境光遮蔽", labels["option.shadowDistance.comment"]);
        Assert.Equal("体积云", labels["option.VOLUMETRIC_CLOUDS"]);
        Assert.Equal(hash, Hash(Shader));
    }

    [Fact]
    public async Task CancellationLeavesNoPack()
    {
        Archive(Jar, ("assets/demo/lang/en_us.json", """{"a":"Redstone"}"""));
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new LocalTranslationService(Paths)
            .TranslateModsAsync(Instance, report: _ => cancel.Cancel(), ct: cancel.Token));
        Assert.False(File.Exists(Path.Combine(Game, "options.txt")));
    }

    private sealed class HttpStub(Func<Uri, string> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(reply(request.RequestUri!)) });
    }

    [Fact]
    public async Task CommunityHitIsVersionedAndBadFormatRejected()
    {
        Archive(Jar, ("assets/demo/lang/en_us.json", """{"a":"Redstone","b":"Score %s"}"""));
        using var http = new HttpClient(new HttpStub(uri =>
        {
            Assert.Equal("edgeone.gh-proxy.org", uri.Host);
            return uri.AbsolutePath.EndsWith("zh_cn.json", StringComparison.Ordinal) ? """{"a":"社区红石","b":"丢失格式"}""" :
                """{"tree":[{"path":"projects/assets/other/1.20/demo/lang/zh_cn.json"}]}""";
        }));
        var catalog = new CommunityCatalog(Paths, http);
        Assert.Equal(1, await catalog.SyncAsync("1.20.1", ["demo"], "bmclapi", (_, _) => { }, default));
        Assert.Empty(catalog.Lookup("1.21.1", "demo"));
        var r = await new LocalTranslationService(Paths, community: catalog).TranslateModsAsync(Instance);
        Assert.Equal(1, r.Counts.Missing);
        using var d = JsonDocument.Parse(Entry(r.Output!, "assets/demo/lang/zh_cn.json"));
        Assert.Equal("社区红石", d.RootElement.GetProperty("a").GetString());
    }

    [Fact]
    public async Task DownloadUsesMirrorThenOfficialAndRejectsBadHash()
    {
        var hosts = new List<string>();
        using var http = new HttpClient(new HttpStub(uri => { hosts.Add(uri.Host); return "bad"; }));
        var server = Path.Combine(Game, "llama-server.exe");
        File.WriteAllText(server, "");
        var manager = new ModelManager(Paths, http);
        var cfg = new LauncherConfig { TranslationServerPath = server };
        await Assert.ThrowsAsync<InvalidDataException>(() => manager.InstallAsync(cfg, (_, _) => { }, default));
        Assert.Equal(["www.modelscope.cn", "hf-mirror.com", "huggingface.co"], hosts.Distinct().ToArray());
        Assert.False(manager.Status(cfg).HasModel);
        Assert.Empty(Directory.EnumerateFiles(Paths.DataRoot, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ParallelRangeDownloadReassemblesAndVerifiesSha256()
    {
        var payload = new byte[17 * 1024 * 1024];
        new Random(42).NextBytes(payload);
        var expectedHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)).ToLowerInvariant();
        int rangeCalls = 0;
        var details = new List<string>();
        using var http = new HttpClient(new RangeHttpStub(payload, () => Interlocked.Increment(ref rangeCalls)));
        var manager = new ModelManager(Paths, http);
        var dest = Path.Combine(Paths.DataRoot, "range-test.gguf");
        await manager.FetchAsync([("魔搭 ModelScope", "https://www.modelscope.cn/test.gguf")],
            expectedHash, dest, payload.Length + 1024, 4, (_, detail) => { if (detail != null) details.Add(detail); }, default);
        Assert.True(File.Exists(dest));
        Assert.Equal(payload.Length, new FileInfo(dest).Length);
        Assert.True(rangeCalls >= 5); // 1 probe + 4 parallel chunks
        Assert.Contains(details, d => d.Contains("4 线程") && d.Contains("MB/s"));
    }

    private sealed class RangeHttpStub(byte[] data, Action onRange) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Headers.Range?.Ranges.FirstOrDefault() is { From: long from, To: long to })
            {
                onRange();
                int len = (int)(to - from + 1);
                var slice = new byte[len];
                Buffer.BlockCopy(data, (int)from, slice, 0, len);
                var res = new HttpResponseMessage(System.Net.HttpStatusCode.PartialContent)
                {
                    Content = new ByteArrayContent(slice)
                };
                res.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(from, to, data.Length);
                return Task.FromResult(res);
            }
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
        }
    }
}

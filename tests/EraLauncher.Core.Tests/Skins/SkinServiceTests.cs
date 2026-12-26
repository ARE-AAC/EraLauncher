using System.Buffers.Binary;
using System.Net;
using System.Text;
using EraLauncher.Core.Auth;
using EraLauncher.Core.Config;
using EraLauncher.Core.News;
using EraLauncher.Core.Skins;

namespace EraLauncher.Core.Tests.Skins;

public sealed class SkinServiceTests : IDisposable
{
    private readonly string _tempDir;

    public SkinServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "EraSkinNewsTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }

    private static byte[] BuildMinimalPngHeader(int width, int height)
    {
        // Valid PNG signature + IHDR (13 bytes) + minimal IDAT + IEND chunks
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        void WriteChunk(string type, byte[] data)
        {
            var lenBuf = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(lenBuf, data.Length);
            ms.Write(lenBuf);
            ms.Write(Encoding.ASCII.GetBytes(type));
            ms.Write(data);
            ms.Write([0, 0, 0, 0]); // dummy CRC
        }

        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        WriteChunk("IHDR", ihdr);
        WriteChunk("IDAT", [0x78, 0x9C, 0x63, 0x00, 0x00, 0x00, 0x02, 0x00, 0x01]);
        WriteChunk("IEND", []);
        return ms.ToArray();
    }

    [Fact]
    public async Task ImportLocalSkin_AcceptsValid64x64Png_AndRejectsInvalidSizeOrCorruptBytes()
    {
        File.WriteAllText(Path.Combine(_tempDir, "portable.flag"), "1");
        var paths = AppPaths.Resolve(_tempDir, _tempDir, false);
        var accStore = new AccountStore(paths);
        var acc = new AccountRecord
        {
            Id = "offline-test",
            Type = AccountType.Offline,
            Username = "Bohemia",
            Uuid = "5627dd98-e6be-3c21-b8a8-e92344183641"
        };
        await accStore.UpsertAsync(acc);

        using var http = new HttpClient();
        var skinSvc = new SkinService(paths, accStore, http);

        var validPng = Path.Combine(_tempDir, "valid64.png");
        await File.WriteAllBytesAsync(validPng, BuildMinimalPngHeader(64, 64));

        var badSizePng = Path.Combine(_tempDir, "bad128.png");
        await File.WriteAllBytesAsync(badSizePng, BuildMinimalPngHeader(128, 128));

        var corruptFile = Path.Combine(_tempDir, "corrupt.png");
        await File.WriteAllBytesAsync(corruptFile, "not-a-png"u8.ToArray());

        var ok = await skinSvc.ImportLocalSkinAsync(acc.Id, validPng, SkinArmModel.Slim);
        Assert.True(ok.IsSuccess);
        Assert.StartsWith("data:image/png;base64,", ok.DataUrl);
        Assert.Equal("slim", ok.Model);

        var failSize = await skinSvc.ImportLocalSkinAsync(acc.Id, badSizePng, SkinArmModel.Classic);
        Assert.False(failSize.IsSuccess);
        Assert.Contains("64x64", failSize.ErrorMessage ?? "");

        var failCorrupt = await skinSvc.ImportLocalSkinAsync(acc.Id, corruptFile, SkinArmModel.Classic);
        Assert.False(failCorrupt.IsSuccess);
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri?.ToString() ?? "";
            if (url.Contains("launchercontent.mojang.com"))
            {
                var json = """
                {
                  "entries": [
                    {
                      "id": "n1",
                      "title": "Minecraft 1.21.5 Snapshot",
                      "category": "Minecraft: Java Edition",
                      "date": "2026-12-25",
                      "text": "Official update notes.",
                      "readMoreLink": "https://www.minecraft.net/en-us/article/test",
                      "newsPageImage": { "url": "/images/test.jpg" }
                    }
                  ]
                }
                """;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
            }
            if (url.Contains("api.modrinth.com"))
            {
                throw new HttpRequestException("Simulated timeout");
            }
            if (url.Contains("example.com/rss"))
            {
                var rss = """
                <rss version="2.0"><channel><title>MC RSS</title>
                  <item>
                    <title>波西米亚纪年 Phase 34 发布</title>
                    <link>https://example.com/phase34</link>
                    <description>四脉加冕正式上线</description>
                    <pubDate>Sat, 26 Dec 2026 06:00:00 GMT</pubDate>
                  </item>
                </channel></rss>
                """;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(rss, Encoding.UTF8, "application/xml") });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    [Fact]
    public async Task NewsService_ParsesMojangNewsAndRss_WithPartialSourceFailureTolerance()
    {
        File.WriteAllText(Path.Combine(_tempDir, "portable.flag"), "1");
        var paths = AppPaths.Resolve(_tempDir, _tempDir, false);
        var cfgStore = new ConfigStore(paths);
        await cfgStore.SaveAsync(new LauncherConfig { CustomNewsRssUrls = new() { "https://example.com/rss" } });

        using var http = new HttpClient(new StubHttpHandler());
        var newsSvc = new NewsService(paths, cfgStore, http);

        var feed = await newsSvc.FetchFeedAsync(category: null, forceRefresh: true);

        Assert.Equal(2, feed.Items.Count);
        Assert.Equal("波西米亚纪年 Phase 34 发布", feed.Items[0].Title); // Newer date first
        Assert.Contains(feed.Items, i => i.Category == "official" && i.Title.Contains("1.21.5"));
        Assert.NotEmpty(feed.SourceWarnings); // Modrinth timeout captured softly
    }
}

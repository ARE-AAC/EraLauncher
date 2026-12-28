using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EraLauncher.Core.Auth;
using EraLauncher.Core.Launch;
using Xunit;

namespace EraLauncher.Core.Tests.Launch;

public sealed class LocalSkinServerTests : IDisposable
{
    private readonly string _tempDir;

    public LocalSkinServerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "EraSkinTest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public async Task ServesSignedYggdrasilProfileAndExactPngBytesForAccountAndOfflineUuid()
    {
        var pngPath = Path.Combine(_tempDir, "saber.png");
        var pngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6, 7, 8 };
        await File.WriteAllBytesAsync(pngPath, pngBytes);

        var account = new AccountRecord
        {
            Id = "acc-1",
            Type = AccountType.Offline,
            Username = "AREAAC",
            Uuid = "11223344-5566-7788-99aa-bbccddeeff00",
            SkinPath = pngPath,
            SkinModel = "slim"
        };

        using var server = LocalSkinServer.TryStart(account);
        Assert.NotNull(server);

        using var http = new HttpClient();

        // 1. Metadata endpoint & RSA public key
        var metaResp = await http.GetAsync(server.BaseUrl + "/");
        Assert.Equal(HttpStatusCode.OK, metaResp.StatusCode);
        var metaText = await metaResp.Content.ReadAsStringAsync();
        Assert.Equal(metaText, Encoding.UTF8.GetString(Convert.FromBase64String(server.PrefetchedMetadataBase64)));

        using var metaDoc = JsonDocument.Parse(metaText);
        var pem = metaDoc.RootElement.GetProperty("signaturePublickey").GetString();
        Assert.False(string.IsNullOrWhiteSpace(pem));
        using var publicRsa = RSA.Create();
        publicRsa.ImportFromPem(pem);

        // 2. Signed profile lookup by both configured UUID and Minecraft OfflinePlayer UUIDv3
        var offlineUuid = LocalSkinServer.ComputeOfflinePlayerUuid("AREAAC");
        foreach (var targetUuid in new[] { "112233445566778899aabbccddeeff00", offlineUuid })
        {
            var profJson = await http.GetStringAsync($"{server.BaseUrl}/sessionserver/session/minecraft/profile/{targetUuid}?unsigned=false");
            using var profDoc = JsonDocument.Parse(profJson);
            Assert.Equal(targetUuid, profDoc.RootElement.GetProperty("id").GetString());
            Assert.Equal("AREAAC", profDoc.RootElement.GetProperty("name").GetString());

            var prop = profDoc.RootElement.GetProperty("properties")[0];
            var valueB64 = prop.GetProperty("value").GetString()!;
            var sigB64 = prop.GetProperty("signature").GetString()!;

            Assert.True(publicRsa.VerifyData(
                Encoding.UTF8.GetBytes(valueB64),
                Convert.FromBase64String(sigB64),
                HashAlgorithmName.SHA1,
                RSASignaturePadding.Pkcs1));

            using var texDoc = JsonDocument.Parse(Convert.FromBase64String(valueB64));
            var skinNode = texDoc.RootElement.GetProperty("textures").GetProperty("SKIN");
            Assert.Equal("slim", skinNode.GetProperty("metadata").GetProperty("model").GetString());
            var textureUrl = skinNode.GetProperty("url").GetString()!;

            var fetchedBytes = await http.GetByteArrayAsync(textureUrl);
            Assert.Equal(pngBytes, fetchedBytes);
        }

        // 3. POST /api/profiles/minecraft and 204 for unknown UUIDs
        using var postContent = new StringContent("""["AREAAC","OtherPlayer"]""", Encoding.UTF8, "application/json");
        var postResp = await http.PostAsync($"{server.BaseUrl}/api/profiles/minecraft", postContent);
        Assert.Equal(HttpStatusCode.OK, postResp.StatusCode);
        Assert.Contains("112233445566778899aabbccddeeff00", await postResp.Content.ReadAsStringAsync());

        var unknownResp = await http.GetAsync($"{server.BaseUrl}/sessionserver/session/minecraft/profile/ffffffffffffffffffffffffffffffff");
        Assert.Equal(HttpStatusCode.NoContent, unknownResp.StatusCode);
    }

    [Fact]
    public async Task ClassicSkinModelOmitsSlimMetadata()
    {
        var pngPath = Path.Combine(_tempDir, "classic.png");
        await File.WriteAllBytesAsync(pngPath, new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4 });

        var account = new AccountRecord
        {
            Id = "acc-2",
            Type = AccountType.Offline,
            Username = "Knight",
            Uuid = "abcdef0123456789abcdef0123456789",
            SkinPath = pngPath,
            SkinModel = "classic"
        };

        using var server = LocalSkinServer.TryStart(account);
        Assert.NotNull(server);

        using var http = new HttpClient();
        var profJson = await http.GetStringAsync($"{server.BaseUrl}/sessionserver/session/minecraft/profile/{account.Uuid}");
        using var profDoc = JsonDocument.Parse(profJson);
        var valueB64 = profDoc.RootElement.GetProperty("properties")[0].GetProperty("value").GetString()!;
        using var texDoc = JsonDocument.Parse(Convert.FromBase64String(valueB64));
        var skinNode = texDoc.RootElement.GetProperty("textures").GetProperty("SKIN");
        Assert.False(skinNode.TryGetProperty("metadata", out _));
    }

    [Fact]
    public void TryStartReturnsNullWhenNoLocalSkinExistsOrNotOffline()
    {
        var noSkin = new AccountRecord { Id = "a", Type = AccountType.Offline, Username = "U", Uuid = "1" };
        Assert.Null(LocalSkinServer.TryStart(noSkin));

        var ygg = new AccountRecord { Id = "b", Type = AccountType.AuthlibInjector, Username = "U", Uuid = "1", SkinPath = _tempDir };
        Assert.Null(LocalSkinServer.TryStart(ygg));
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, true); } catch { }
    }
}

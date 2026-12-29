using System.Text;
using System.Text.Json;
using EraLauncher.Core.Auth;
using EraLauncher.Core.Launch;
using EraLauncher.Core.Localization;
using EraLauncher.Core.Modpacks;
using EraLauncher.Core.PackUpdates;
using EraLauncher.Core.Tests.M3;

namespace EraLauncher.Core.Tests.M7;

public sealed class PackSafetyTests : Fixture
{
    // Stop synchronously at the very first progress callback. No Java discovery or game process.
    private sealed class BeforeJava(Action check) : IProgress<LaunchProgress>
    {
        public void Report(LaunchProgress value)
        {
            check();
            throw new OperationCanceledException();
        }
    }

    [Fact]
    public async Task ConcurrentStartsRejectAliasesAndReleaseLeaseOnFailure()
    {
        using var http = new HttpClient();
        var launch = new GameLaunchService(Paths, new JavaDiscoveryService(Paths, http), downloadHttp: http);
        var account = CreateAccount();
        var alias = Instance with { Id = "alias", GameDir = Path.Combine(Instance.GameDir, ".") };
        Task? other = null;
        var first = new BeforeJava(() =>
        {
            Assert.True(launch.IsRunning(Instance.Id));
            other = launch.LaunchAsync(alias, account, progress: new BeforeJava(() => Assert.Fail("overlapping directory")));
        });
        await Assert.ThrowsAsync<OperationCanceledException>(() => launch.LaunchAsync(Instance, account, progress: first));
        await Assert.ThrowsAsync<InvalidOperationException>(() => other!);
        Assert.False(launch.IsRunning(Instance.Id));
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            launch.LaunchAsync(alias, account, progress: new BeforeJava(() => Assert.True(launch.IsRunning(alias.Id)))));
        Assert.False(launch.IsRunning(alias.Id));
    }

    [Fact]
    public async Task LateSkinResponseCannotReviveRemovedAccount()
    {
        using var accounts = new AccountStore(Paths);
        var player = CreateAccount();
        await accounts.UpsertAsync(player);
        await accounts.RemoveAsync(player.Id);
        var result = await accounts.UpdateSkinAsync(player.Id, _ => throw new InvalidOperationException(), default);
        Assert.Null(result);
        Assert.Empty(await accounts.LoadAllAsync());
    }

    private const string Skin = "file/EraOfflineSkin.zip";
    private string Options => Path.Combine(Game, "options.txt");
    private string Pack => Path.Combine(Game, "resourcepacks", OfflineSkinPackWriter.PackName);

    private AccountRecord CreateAccount()
    {
        string path = Path.Combine(Game, "custom.png");
        File.WriteAllBytes(path, ValidSkin.Png);
        return new AccountRecord
        {
            Id = "fixture", Type = AccountType.Offline, Username = "player",
            Uuid = "11223344-5566-7788-99aa-bbccddeeff00", SkinPath = path
        };
    }

    [Fact]
    public void OptionsRespectBomMixedEndingsAndOtherPriorities()
    {
        Assert.Equal("resourcePacks:[\"vanilla\",\"" + Skin + "\"]", ResourcePackOptions.Edit("", Skin, true));
        const string raw = "\uFEFFa:1\r\nresourcePacks:[\"file/a\",\"file/EraOfflineSkin.zip\",\"file/b\",\"file/EraOfflineSkin.zip\"]\nb:2";
        string mounted = ResourcePackOptions.Edit(raw, Skin, true);
        Assert.Equal("\uFEFFa:1\r\nresourcePacks:[\"file/a\",\"file/b\",\"file/EraOfflineSkin.zip\"]\nb:2", mounted);
        Assert.Equal(mounted, ResourcePackOptions.Edit(mounted, Skin, true));
        Assert.Equal("\uFEFFa:1\r\nresourcePacks:[\"file/a\",\"file/b\"]\nb:2", ResourcePackOptions.Edit(mounted, Skin, false));
        Assert.Equal("", ResourcePackOptions.Edit("", Skin, false));
    }

    [Theory]
    [InlineData("resourcePacks:[]\nresourcePacks:[]")]
    [InlineData("resourcePacks:null")]
    [InlineData("resourcePacks:[null]")]
    [InlineData("resourcePacks:[")]
    [InlineData("resourcePacks:[42]")]
    public void InvalidListsNeverChangeEitherFile(string raw)
    {
        var account = CreateAccount();
        OfflineSkinPackWriter.Sync(Instance, account);
        string old = Hash(Pack);
        File.WriteAllText(Options, raw);
        var error = Record.Exception(() => OfflineSkinPackWriter.Sync(Instance, account with { Username = "someone" }));
        Assert.True(error is InvalidDataException or JsonException);
        Assert.Equal(raw, File.ReadAllText(Options));
        Assert.Equal(old, Hash(Pack));
    }

    [Theory]
    [InlineData("EraAutoChinese.zip")]
    [InlineData("ERAautoTraditional.ZIP")]
    [InlineData("EraAutoEnglish.zip")]
    [InlineData("EraOfflineSkin.zip")]
    public void PersonalGeneratedPacksNeverShip(string name)
    {
        Assert.True(PackIo.Protected("resourcepacks/" + name));
        Assert.True(ModpackExporter.ShouldExclude(@"resourcepacks\" + name, true));
        Assert.False(PackIo.Protected("resourcepacks/Player.zip"));
    }

    [Fact]
    public void ForgedPngRejectedByBothLayersAndOldSkinUnmounted()
    {
        var account = CreateAccount();
        OfflineSkinPackWriter.Sync(Instance, account);
        File.WriteAllBytes(account.SkinPath!, ValidSkin.Png[..16]);
        Assert.Null(LocalSkinServer.TryStart(account));
        Assert.Throws<InvalidDataException>(() => OfflineSkinPackWriter.Sync(Instance, account));
        Assert.False(File.Exists(Pack));
        Assert.DoesNotContain(Skin, File.ReadAllText(Options));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CorruptOrUnownedZipIsRetainedEvenOnAccountSwitch(bool corrupt)
    {
        var account = CreateAccount();
        Directory.CreateDirectory(Path.GetDirectoryName(Pack)!);
        if (corrupt) File.WriteAllText(Pack, "not zip");
        else Archive(Pack, ("era-skin.json", """{"generator":"not-StarEraLauncher"}"""));
        string old = Hash(Pack);
        Assert.Throws<InvalidDataException>(() => OfflineSkinPackWriter.Sync(Instance, account));
        Assert.Null(OfflineSkinPackWriter.Sync(Instance, account with { SkinPath = null }));
        Assert.Equal(old, Hash(Pack));
        Assert.False(File.Exists(Options));
    }

    [Fact]
    public void ExternalEditAndReadonlyOptionsAreNotClobbered()
    {
        var pending = new ResourcePackOptions(Options, Skin, true);
        File.WriteAllText(Options, "a:1");
        Assert.Throws<IOException>(pending.Apply);
        var account = CreateAccount();
        File.SetAttributes(Options, FileAttributes.ReadOnly);
        try { Assert.Throws<IOException>(() => OfflineSkinPackWriter.Sync(Instance, account)); }
        finally { File.SetAttributes(Options, FileAttributes.Normal); }
        Assert.Equal("a:1", File.ReadAllText(Options));
        Assert.False(File.Exists(Pack));
    }

    [Fact]
    public void FailedZipRenameRestoresOptions()
    {
        File.WriteAllText(Options, "a:1\r\n");
        var pending = new ResourcePackOptions(Options, Skin, true);
        var destination = Directory.CreateDirectory(Path.Combine(Game, "collision")).FullName;
        var error = Record.Exception(() => pending.Publish(destination, s => s.WriteByte(1)));
        Assert.True(error is IOException or UnauthorizedAccessException);
        Assert.Equal("a:1\r\n", File.ReadAllText(Options));
    }

    [Fact]
    public async Task ConcurrentTranslationAndSkinSyncKeepBothEntriesAndBom()
    {
        var account = CreateAccount();
        await File.WriteAllTextAsync(Options, "resourcePacks:[]\r\nlang:zh_cn", new UTF8Encoding(true));
        await Task.WhenAll(
            Task.Run(() => OfflineSkinPackWriter.Sync(Instance, account)),
            Task.Run(() => NonDestructiveResourcePackWriter.Write(Instance, new() { ["demo"] = new() { ["a"] = "中文" } })));
        var text = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(Options));
        Assert.StartsWith("\uFEFFresourcePacks:", text);
        Assert.EndsWith("\r\nlang:zh_cn", text);
        var values = JsonSerializer.Deserialize<string[]>(text.Split('\r')[0].Split(':')[1]);
        Assert.Equal(3, values!.Length);
        Assert.Contains(Skin, values);
        Assert.Contains("file/EraAutoChinese.zip", values);
        Assert.Contains("vanilla", values);
    }
}

using System.IO.Compression;
using System.Text;
using EraLauncher.Core.Localization;
using EraLauncher.Core.Shaders;
using EraLauncher.Core.Tests.M3;

namespace EraLauncher.Core.Tests.M5;

public sealed class ShaderSyncTests : Fixture
{
    private const string Source = "Demo.zip", Target = "Demo.EraZH.zip";
    private string Chinese => Path.Combine(Game, "shaderpacks", Target);
    private string Iris => Path.Combine(Game, "config", "iris.properties");
    private readonly ShaderConfigService _service;

    public ShaderSyncTests()
    {
        _service = new(Paths);
        Archive(Shader, ("pack/shaders/", ""), ("pack/shaders/a.fsh", "#define BLOOM"),
            ("pack/shaders/lang/en_US.lang", "#profiles\nprofile.P=§aPotato\noption.BLOOM=§eBloom§r\nvalue.A=§cUltra\nx=Shadow"),
            ("pack/shaders/lang/zh_CN.lang", "# native\nx=§d作者原文\nkey\\:two: \\u4F60\\\n 好\nempty=\n"));
        File.WriteAllText(Shader + ".txt", "# custom\r\nBLOOM=false\r\nOTHER=1\r\n");
        ShaderConfigService.SetActive(Game, Source);
    }

    [Fact]
    public async Task ActiveTranslationInstallsSingleUtf8LanguageAndKeepsOriginal()
    {
        var old = Hash(Shader);
        await new LocalTranslationService(Paths).TranslateShaderAsync(Game, Source);
        Assert.Equal(old, Hash(Shader));
        Assert.Equal(Target, ShaderConfigService.Active(Game));
        Assert.Equal(Hash(Shader + ".txt"), Hash(Chinese + ".txt"));
        Assert.Equal([Source], _service.List(Game).Packs);
        Assert.Equal("泛光", new ShaderPackParser().Parse(Game, Target).Chinese["option.BLOOM"]);
        using var zip = ZipFile.OpenRead(Chinese);
        var lang = Assert.Single(zip.Entries.Where(x => x.Name.Equals("zh_cn.lang", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal("pack/shaders/lang/zh_cn.lang", lang.FullName);
        Assert.NotNull(zip.GetEntry("pack/shaders/"));
        var bytes = new MemoryStream();
        using var stream = lang.Open();
        stream.CopyTo(bytes);
        var text = new UTF8Encoding(false, true).GetString(bytes.ToArray());
        Assert.False(text.StartsWith('\uFEFF'));
        var fields = ShaderPackParser.Properties(text);
        Assert.Equal("§d作者原文", fields["x"]);
        Assert.Equal("你好", fields["key:two"]);
        Assert.Equal("", fields["empty"]);
        Assert.Equal("§a土豆", fields["profile.P"]);
        Assert.Equal("§e泛光§r", fields["option.BLOOM"]);
        Assert.Equal("§c极致", fields["value.A"]);
    }

    [Fact]
    public async Task RefreshPreservesEditsAndRestoreReturnsLatestOverrides()
    {
        var old = Hash(Shader);
        var prior = _service.Inspect(Game, Source);
        await new LocalTranslationService(Paths).TranslateShaderAsync(Game, Source);
        Assert.Throws<IOException>(() => _service.Save(Game, Source, revision: prior.Revision));
        _service.Save(Game, Source, new() { ["BLOOM"] = "true" });
        Assert.DoesNotContain("BLOOM", File.ReadAllText(Chinese + ".txt"));
        Assert.Contains("BLOOM", File.ReadAllText(Shader + ".txt"));
        _service.Sync(Game, Source);
        Assert.DoesNotContain("BLOOM", File.ReadAllText(Chinese + ".txt"));
        var restored = _service.Restore(Game, Source);
        Assert.False(restored.Synced);
        Assert.Equal(Source, ShaderConfigService.Active(Game));
        Assert.False(File.Exists(Chinese));
        Assert.False(File.Exists(Chinese + ".txt"));
        Assert.Equal("# custom\r\nOTHER=1\r\n", File.ReadAllText(Shader + ".txt"));
        Assert.Equal(old, Hash(Shader));
        Assert.Empty(Directory.EnumerateFiles(Game, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task DisabledPackStaysDisabledUntilExplicitSyncAndResetPersists()
    {
        ShaderConfigService.SetActive(Game, "");
        await new LocalTranslationService(Paths).TranslateShaderAsync(Game, Source);
        Assert.Empty(ShaderConfigService.Active(Game));
        _service.Sync(Game, Source);
        Assert.Equal(Target, ShaderConfigService.Active(Game));
        _service.Reset(Game, Source);
        _service.Restore(Game, Source);
        Assert.False(File.Exists(Shader + ".txt"));
    }

    [Fact]
    public async Task OwnershipAndExternalChangesAreCheckedBeforeCleanup()
    {
        await new LocalTranslationService(Paths).TranslateShaderAsync(Game, Source);
        File.AppendAllText(Chinese, "external");
        var digest = Hash(Chinese);
        Assert.Throws<InvalidDataException>(() => _service.Restore(Game, Source));
        Assert.Throws<InvalidDataException>(() => _service.Sync(Game, Source));
        Assert.Equal(digest, Hash(Chinese));
        Assert.Equal(Target, ShaderConfigService.Active(Game));
    }

    [Fact]
    public void UnownedNeighborIsNeverOverwritten()
    {
        File.WriteAllText(Chinese, "personal");
        Assert.Throws<InvalidDataException>(() => _service.Sync(Game, Source));
        Assert.Throws<InvalidDataException>(() => _service.Restore(Game, Source));
        Assert.Equal("personal", File.ReadAllText(Chinese));
        Assert.Equal(Source, ShaderConfigService.Active(Game));
    }

    [Fact]
    public void ManagedDirectoryAndManagedDestinationFailClosed()
    {
        var book = Directory.CreateDirectory(Path.Combine(Game, ".era-pack"));
        var ledger = Path.Combine(book.FullName, "ledger.json");
        File.WriteAllText(ledger, """{"managed":{"shaderpacks/Demo.EraZH.zip":"a","shaderpacks/folder/shaders/x.fsh":"b"}}""");
        Directory.CreateDirectory(Path.Combine(Game,"shaderpacks","folder","shaders"));
        File.WriteAllText(Path.Combine(Game,"shaderpacks","folder","shaders","x.fsh"),"#define BLOOM");
        var digest = Hash(ledger);
        Assert.Throws<InvalidDataException>(() => _service.Sync(Game, Source));
        Assert.Throws<InvalidDataException>(() => _service.Sync(Game, "folder"));
        Assert.Equal(digest, Hash(ledger));
        Assert.False(File.Exists(Chinese));
    }

    [Fact]
    public async Task UnmanagedFolderUsesIndependentCopy()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Game,"shaderpacks","folder","shaders"));
        File.WriteAllText(Path.Combine(dir.FullName,"x.fsh"),"#define BLOOM");
        await new LocalTranslationService(Paths).TranslateShaderAsync(Game,"folder");
        _service.Sync(Game,"folder");
        Assert.Equal("folder.EraZH.zip",ShaderConfigService.Active(Game));
        Assert.False(Directory.Exists(Path.Combine(dir.FullName,"lang")));
        _service.Restore(Game,"folder");
        Assert.Equal("folder",ShaderConfigService.Active(Game));
        Assert.Single(Directory.GetFiles(dir.FullName));
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("a/../../escape")]
    [InlineData("/absolute")]
    [InlineData("c:/root")]
    [InlineData("shaders/./data")]
    [InlineData("shaders\\..\\a")]
    [InlineData("shaders/con.txt")]
    [InlineData("shaders/lang/zh_CN.lang")]
    public void RejectsUnsafeOrDuplicateEntries(string bad)
    {
        Archive(Shader, ("shaders/lang/zh_cn.lang", "native=原生"), ("shaders/a.fsh", "#define BLOOM"), (bad,"x"));
        Assert.Throws<InvalidDataException>(() => _service.Sync(Game,Source));
        Assert.False(File.Exists(Chinese));
        Assert.Equal(Source,ShaderConfigService.Active(Game));
    }

    [Fact]
    public void SymlinkAndRatioBombAreRejectedWithoutExtraction()
    {
        using (var zip = ZipFile.Open(Shader, ZipArchiveMode.Update))
            zip.GetEntry("pack/shaders/a.fsh")!.ExternalAttributes = unchecked((int)0xA1FF0000);
        Assert.Throws<InvalidDataException>(() => _service.Sync(Game,Source));
        Archive(Shader, ("shaders/a.fsh", "#define BLOOM"), ("asset.bin",new string('a',2<<20)));
        Assert.Throws<InvalidDataException>(() => _service.Sync(Game,Source));
        Assert.False(File.Exists(Chinese));
    }

    [Fact]
    public async Task RunningGuardCoversPublishAndEveryMutation()
    {
        var old = Hash(Iris);
        var service = new ShaderConfigService(Paths, _ => throw new InvalidOperationException("running"));
        Assert.Throws<InvalidOperationException>(() => service.Sync(Game,Source));
        Assert.Throws<InvalidOperationException>(() => service.Restore(Game,Source));
        Assert.Throws<InvalidOperationException>(() => service.Save(Game,Source));
        Assert.Throws<InvalidOperationException>(() => service.Reset(Game,Source));
        Assert.Throws<InvalidOperationException>(() => service.Activate(Game,Source));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new LocalTranslationService(Paths, shaders: service).TranslateShaderAsync(Game,Source));
        Assert.Equal(old, Hash(Iris));
        Assert.False(File.Exists(Chinese));
    }

    [Fact]
    public void ExternallyRemovedCopyNeverDeletesOriginalSettings()
    {
        var hash = Hash(Shader + ".txt");
        _service.Sync(Game, Source);
        File.Delete(Chinese);
        File.Delete(Chinese + ".txt");
        var stale = _service.Inspect(Game, Source);
        Assert.True(stale.HasCopy);
        Assert.False(stale.Synced);
        Assert.Equal(0, stale.LanguageKeys);
        _service.Restore(Game, Source);
        Assert.Equal(hash, Hash(Shader + ".txt"));
        Assert.Equal(Source, ShaderConfigService.Active(Game));
    }

    [Fact]
    public async Task RefreshWhileAnotherPackIsActiveDoesNotStealSelection()
    {
        var second = "Other.zip";
        File.Copy(Shader, Path.Combine(Game, "shaderpacks", second));
        ShaderConfigService.SetActive(Game, second);
        await new LocalTranslationService(Paths).TranslateShaderAsync(Game, Source);
        var state = _service.Inspect(Game, Source);
        Assert.False(state.InUse);
        Assert.True(state.Synced);
        Assert.Equal(6, state.LanguageKeys);
        Assert.Equal(second, ShaderConfigService.Active(Game));
        _service.Restore(Game, Source);
        Assert.Equal(second, ShaderConfigService.Active(Game));
    }

    [Fact]
    public void ManagedOriginalIsReadOnlyAndConflictingEditsAreNotLost()
    {
        var book = Directory.CreateDirectory(Path.Combine(Game, ".era-pack"));
        var ledger = Path.Combine(book.FullName, "ledger.json");
        var old = Hash(Shader);
        File.WriteAllText(ledger, "{\"managed\":{\"shaderpacks/Demo.zip\":\"" + old + "\"}}");
        var digest = Hash(ledger);
        _service.Sync(Game, Source);
        File.AppendAllText(Shader + ".txt", "a=1\n");
        File.AppendAllText(Chinese + ".txt", "a=2\n");
        Assert.Throws<IOException>(() => _service.Restore(Game, Source));
        Assert.Throws<IOException>(() => _service.Sync(Game, Source));
        Assert.EndsWith("a=1\n", File.ReadAllText(Shader + ".txt"));
        Assert.EndsWith("a=2\n", File.ReadAllText(Chinese + ".txt"));
        Assert.Equal(old, Hash(Shader));
        Assert.Equal(digest, Hash(ledger));
    }

    [Fact]
    public void LateFailureRollsBackSidecarAndCopy()
    {
        var old = Hash(Shader + ".txt");
        File.WriteAllText(Iris, "shaderPack=Demo.zip\nunrelated=broken\\");
        Assert.Throws<InvalidDataException>(() => _service.Sync(Game, Source));
        Assert.False(File.Exists(Chinese));
        Assert.False(File.Exists(Chinese + ".txt"));
        Assert.Equal(old, Hash(Shader + ".txt"));
        Assert.Empty(Directory.GetFiles(Game, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void IrisUsesEscapedUnicodeAndOnlyReplacesCompleteEntries()
    {
        File.WriteAllText(Iris, "# personal\nitem=value\\\nshaderPack=other\nshaderPack: long\\\n name\n");
        var name = "昼 夜.zip";
        File.Copy(Shader, Path.Combine(Game, "shaderpacks", name));
        _service.Sync(Game, name);
        var raw = File.ReadAllText(Iris);
        Assert.Contains("item=value\\\nshaderPack=other", raw);
        Assert.DoesNotContain(" name", raw);
        Assert.Contains(@"shaderPack=\u663C \u591C.EraZH.zip", raw);
        Assert.Equal("昼 夜.EraZH.zip", ShaderConfigService.Active(Game));
    }

    [Fact]
    public void DirectoryAssetsParticipateInStalenessCheck()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Game, "shaderpacks", "other", "shaders"));
        File.WriteAllText(Path.Combine(dir.FullName, "a.fsh"), "#define TAA");
        _service.Sync(Game, "other");
        File.WriteAllText(Path.Combine(dir.FullName, "texture.png"), "changed");
        Assert.False(_service.Inspect(Game, "other").Synced);
        Assert.Throws<InvalidDataException>(() => _service.Activate(Game, "other"));
    }

    [Fact]
    public void ColorRestorationDoesNotRelaxStrongTokens()
    {
        Assert.Equal("§e高 (默认)§r", ShaderLabels.Restore("§eHigh (Default)§r", "高 (默认)"));
        Assert.Equal("甲 §e[*]§r 乙", ShaderLabels.Restore("A §e[*]§r B","甲 [*] 乙"));
        Assert.Equal("§e[*]§r 乙", ShaderLabels.Restore("§e[*]§r B", "[*] 乙"));
        Assert.Equal("§4§k-§r§l四§r§k-", ShaderLabels.Restore("§4§k-§r§lFour§r§k-", "-四-"));
        Assert.Null(ShaderLabels.Restore("A §eRed§r B","甲 红 乙"));
        Assert.Null(ShaderLabels.Restore("§a%s %1$s %d {0}", "句子 %s %d %1$s {0}"));
        Assert.Null(ShaderLabels.Restore("§a%s", "甲 %d"));
        Assert.Null(ShaderLabels.Restore("§a{0}", "甲"));
    }

    [Fact]
    public async Task SubscribedPackWithManagedIrisPreferencesAllowsSyncSaveAndRestore()
    {
        var book = Directory.CreateDirectory(Path.Combine(Game, ".era-pack"));
        var ledger = Path.Combine(book.FullName, "ledger.json");
        var oldShader = Hash(Shader);
        File.WriteAllText(ledger, $$"""
            {
              "managed": {
                "config/iris.properties": "{{Hash(Iris)}}",
                "shaderpacks/{{Source}}": "{{oldShader}}",
                "shaderpacks/{{Source}}.txt": "{{Hash(Shader + ".txt")}}"
              }
            }
            """);
        var oldLedger = Hash(ledger);

        _service.Save(Game, Source, new() { ["BLOOM"] = "true" });
        await new LocalTranslationService(Paths).TranslateShaderAsync(Game, Source);
        Assert.Equal(Target, ShaderConfigService.Active(Game));
        _service.Save(Game, Source, new() { ["BLOOM"] = "false" });
        _service.Restore(Game, Source);
        Assert.Equal(Source, ShaderConfigService.Active(Game));
        Assert.Equal(oldShader, Hash(Shader));
        Assert.Equal(oldLedger, Hash(ledger));

        var pending = Path.Combine(book.FullName, "pending.json");
        File.WriteAllText(pending, "{}");
        Assert.Throws<InvalidDataException>(() => _service.Sync(Game, Source));
        Assert.Throws<InvalidDataException>(() => _service.Activate(Game, ""));
        Assert.Throws<InvalidDataException>(() => _service.Save(Game, Source, new() { ["BLOOM"] = "true" }));
    }
}

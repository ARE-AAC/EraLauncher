using EraLauncher.Core.Shaders;

namespace EraLauncher.Core.Tests.M3;

public sealed class ShaderPackParserTests : Fixture
{
    private readonly ShaderPackParser _parser = new();
    public ShaderPackParserTests()
    {
        Archive(Shader,
            ("demo/shaders/shaders.properties", """
                screen=<profile> [sky] <empty> *
                screen.sky=FOG \
                    CLOUDS [detail]
                screen.sky.columns=3
                screen.detail=MODE
                profile.fast=!CLOUDS FOG MODE:0
                profile.high=profile.fast CLOUDS MODE=2
                sliders=MODE
                """),
            ("demo/shaders/lang/zh_CN.lang", """
                option.FOG=§6雾§r
                screen.sky=\u5929空
                value.MODE.0=关闭
                profile.fast=流畅
                """),
            ("demo/shaders/lang/en_US.lang", "option.MODE.comment=§lShadow Distance§r"),
            ("demo/shaders/lib/a.glsl", "#define FOG\n// #define CLOUDS"),
            ("demo/shaders/x.fsh", "#define MODE 1 // [0 1 2]"),
            ("demo/shaders/x.gsh", "const bool AO = true;"),
            ("demo/shaders/x.vsh", "const float shadowDistance = 4.0; // [2.0 4.0]"),
            ("demo/shaders/x.csh", "const int RATE = 3; // [1 2 3]"));
    }

    [Fact]
    public void ParsesShaderStagesAndTypes()
    {
        var p = _parser.Parse(Game, "Demo.zip");
        Assert.Null(p.Warning);
        Assert.Equal(6, p.Options.Length);
        var opts = p.Options.ToDictionary(x => x.Key);
        Assert.Equal("false", opts["CLOUDS"].DefaultValue);
        Assert.Equal("true", opts["FOG"].DefaultValue);
        Assert.Equal("toggle", opts["AO"].Kind);
        Assert.Equal("slider", opts["MODE"].Kind);
        Assert.Equal("enum", opts["RATE"].Kind);
        Assert.Equal("高", opts["shadowDistance"].Impact);
        Assert.Equal(["2.0", "4.0"], opts["shadowDistance"].Values);
    }

    [Fact]
    public void PreservesMenuAndLanguageKeys()
    {
        var p = _parser.Parse(Game, "Demo.zip");
        Assert.Equal(["<profile>", "[sky]", "<empty>", "*"], p.Screens[0].Items);
        Assert.Equal(["FOG", "CLOUDS", "[detail]"], p.Screens[1].Items);
        Assert.Equal(3, p.Screens[1].Columns);
        Assert.Equal("雾", p.Chinese["option.FOG"]);
        Assert.Equal("天空", p.Chinese["screen.sky"]);
        Assert.Equal("关闭", p.Chinese["value.MODE.0"]);
        Assert.Equal("流畅", p.Chinese["profile.fast"]);
        Assert.Equal("Shadow Distance", p.English["option.MODE.comment"]);
    }

    [Fact]
    public void InheritanceOverridesWithoutMutatingParent()
    {
        var profiles = _parser.Parse(Game, "Demo.zip").Profiles;
        Assert.Equal("false", profiles["fast"]["CLOUDS"]);
        Assert.Equal("true", profiles["high"]["CLOUDS"]);
        Assert.Equal("true", profiles["high"]["FOG"]);
        Assert.Equal("2", profiles["high"]["MODE"]);
    }

    [Fact]
    public void CyclesDoNotPoisonValidProfiles()
    {
        Archive(Shader, ("shaders/shaders.properties", "profile.a=profile.b\nprofile.b=profile.a\nprofile.ok=X"),
            ("shaders/main.glsl", "#define X"));
        var p = _parser.Parse(Game, "Demo.zip");
        Assert.Contains("循环", p.Warning);
        Assert.Single(p.Profiles);
        Assert.Equal("true", p.Profiles["ok"]["X"]);
    }

    [Fact]
    public void DirectoryHashTracksContentAndListIgnoresSidecars()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Game, "shaderpacks", "folder", "shaders"));
        var src = Path.Combine(dir.FullName, "a.glsl");
        File.WriteAllText(Shader + ".txt", "a=b");
        File.WriteAllText(src, "#define A");
        Assert.Equal(["Demo.zip", "folder"], ShaderPackParser.List(Game));
        var first = _parser.Parse(Game, "folder");
        Assert.Single(first.Options);
        File.WriteAllText(src, "//#define A");
        Assert.NotEqual(first.Hash, _parser.Parse(Game, "folder").Hash);
    }

    [Fact]
    public void EmptyPackHasWarning()
    {
        Archive(Shader);
        Assert.NotNull(_parser.Parse(Game, "Demo.zip").Warning);
    }
}

public sealed class ShaderConfigServiceTests : Fixture
{
    private readonly ShaderConfigService _service;
    public ShaderConfigServiceTests()
    {
        _service = new(Paths);
        Archive(Shader, ("shaders/a.glsl", "#define X\n#define R 1 // [1 2]"),
            ("shaders/shaders.properties", "profile.low=!X R:2"));
        File.WriteAllText(Shader + ".txt", "# original\r\nCUSTOM=a=b\r\nR=2\r\nR=2\r\n");
    }

    [Fact]
    public void SavesOnlyDifferencesAndResetsOnlySidecar()
    {
        var hash = Hash(Shader);
        var state = _service.Save(Game, "Demo.zip", new() { ["R"] = "1" }, "low");
        Assert.Equal("false", state.Overrides["X"]);
        Assert.Equal("a=b", state.Overrides["CUSTOM"]);
        Assert.DoesNotContain("R", state.Overrides.Keys);
        Assert.StartsWith("# original\r\n", File.ReadAllText(Shader + ".txt"));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(Shader)!, "*.tmp"));
        _service.Reset(Game, "Demo.zip");
        Assert.False(File.Exists(Shader + ".txt"));
        Assert.Equal(hash, Hash(Shader));
    }

    [Theory]
    [InlineData("../Demo.zip")]
    [InlineData("..")]
    [InlineData("Demo.zip.txt")]
    [InlineData("Demo.zip:other")]
    public void RejectsBadNames(string name)
        => Assert.ThrowsAny<Exception>(() => _service.Reset(Game, name));

    [Theory]
    [InlineData("R", "3")]
    [InlineData("R", "1\nX=true")]
    [InlineData("UNKNOWN", "123")]
    public void InvalidValuesLeaveConfigIntact(string key, string val)
    {
        var hash = Hash(Shader + ".txt");
        Assert.Throws<ArgumentException>(() => _service.Save(Game, "Demo.zip", new() { [key] = val }));
        Assert.Equal(hash, Hash(Shader + ".txt"));
    }

    [Fact]
    public void ExternalChangesPreventStaleSave()
    {
        var old = _service.Inspect(Game, "Demo.zip");
        File.AppendAllText(Shader + ".txt", "X=false");
        Assert.Throws<IOException>(() => _service.Save(Game, "Demo.zip", revision: old.Revision));
    }

    [Fact]
    public void CorruptZipStillShowsRawValues()
    {
        File.WriteAllText(Shader, "bad");
        var state = _service.Inspect(Game, "Demo.zip");
        Assert.NotNull(state.Pack.Warning);
        Assert.Equal("2", state.Overrides["R"]);
    }

    [Fact]
    public void ActivationPreservesUnrelatedProperties()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Game, "config"));
        var f = Path.Combine(dir.FullName, "iris.properties");
        File.WriteAllText(f, "#Iris\nother=3\nshaderPack=old.zip\nenableShaders=false");
        Assert.Equal("Demo.zip", ShaderConfigService.SetActive(Game, "Demo.zip"));
        Assert.Contains("other=3", File.ReadAllText(f));
        Assert.Equal("", ShaderConfigService.SetActive(Game, ""));
        Assert.Contains("enableShaders=false", File.ReadAllText(f));
    }
}

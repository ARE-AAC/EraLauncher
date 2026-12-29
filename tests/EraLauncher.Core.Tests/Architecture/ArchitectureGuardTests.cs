using System.Text.RegularExpressions;
using EraLauncher.Core.Composition;
using EraLauncher.Core.Config;
using EraLauncher.Core.Bridge;

namespace EraLauncher.Core.Tests.Architecture;

public sealed class ArchitectureGuardTests
{
    private static readonly string Root = FindRoot();
    private static readonly string Core = Path.Combine(Root, "src", "EraLauncher.Core");
    private static readonly string Web = Path.Combine(Root, "src", "EraLauncher.Web", "src");

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "EraLauncher.sln"))) return dir.FullName;
        throw new DirectoryNotFoundException("Run architecture tests inside the source checkout.");
    }

    private static IEnumerable<string> Files(string root, string glob) =>
        Directory.EnumerateFiles(root, glob, SearchOption.AllDirectories)
            .Where(p => !Path.GetRelativePath(root, p).Split(Path.DirectorySeparatorChar).Any(n => n is "bin" or "obj"));

    [Fact]
    public void CoreIsHeadless()
    {
        var assembly = typeof(EraServices).Assembly;
        Assert.DoesNotContain(assembly.GetReferencedAssemblies(), x => x.Name is
            "EraLauncher.Host" or "PresentationCore" or "PresentationFramework" or "WindowsBase" or "System.Xaml");
        Assert.DoesNotMatch(@"(?i)EraLauncher\.Host|<UseWPF>\s*true", File.ReadAllText(Path.Combine(Core, "EraLauncher.Core.csproj")));
    }

    [Theory]
    [InlineData("Maps")]
    [InlineData("Maintenance")]
    [InlineData("Shaders")]
    [InlineData("Dlc")]
    [InlineData("News")]
    [InlineData("Skins")]
    public void DomainDoesNotDependOnTransport(string slice)
    {
        var files = Files(Path.Combine(Core, slice), "*.cs").ToArray();
        Assert.NotEmpty(files);
        Assert.All(files, f => Assert.DoesNotMatch(@"\b(?:Bridge|RpcDispatcher|IRpcModule|EraServices)\b", File.ReadAllText(f)));
    }

    [Fact]
    public void DispatcherIsProtocolOnly()
    {
        var lines = File.ReadAllLines(Path.Combine(Core, "Bridge", "RpcDispatcher.cs"));
        Assert.InRange(lines.Length, 1, 150);
        Assert.DoesNotContain(lines, line => line.Contains("switch (method)", StringComparison.Ordinal));
        Assert.All(Files(Path.Combine(Core, "Bridge", "Modules"), "*.cs"), f =>
            Assert.DoesNotMatch(@"\bnew\s+\w+Service\s*\(", File.ReadAllText(f)));
    }

    [Fact]
    public void NoOversizedBusinessServices()
    {
        Assert.All(Files(Path.Combine(Root, "src", "EraLauncher.Host"), "*.cs")
            .Concat(Files(Web, "*.vue")).Concat(Files(Web, "*.ts")),
            f => Assert.True(File.ReadLines(f).Count() <= 450, f));
        Assert.All(Files(Core, "*.cs"), f => Assert.True(File.ReadLines(f).Count() <= 450, f));
        Assert.InRange(File.ReadLines(Path.Combine(Root, "src", "EraLauncher.Host", "MainWindow.xaml.cs")).Count(), 1, 200);
    }

    [Fact]
    public void WindowInitializesWebViewOnlyOnce()
    {
        var window = File.ReadAllText(Path.Combine(Root, "src", "EraLauncher.Host", "MainWindow.xaml.cs"));
        var appXaml = File.ReadAllText(Path.Combine(Root, "src", "EraLauncher.Host", "App.xaml"));
        Assert.Contains("ShutdownMode=\"OnMainWindowClose\"", appXaml, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(window, @"\bLoaded\s*\+=\s*OnLoaded\b"));
        Assert.Single(Regex.Matches(window, @"\bEraServices\.Create\("));
        Assert.DoesNotContain("new RpcDispatcher(", window);
    }

    [Fact]
    public void MirrorHasOneAuthority()
    {
        var source = Path.Combine(Root, "src");
        var matches = Files(source, "*.cs").Concat(Files(Web, "*.ts")).Concat(Files(Web, "*.vue"))
            .Where(f => File.ReadAllText(f).Contains("gh-proxy.com", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(Path.Combine(Core, "Infrastructure", "MirrorPolicy.cs"), Assert.Single(matches));
    }

    [Fact]
    public void ViewsUseOnlyTypedEndpoints()
    {
        foreach (var file in Files(Web, "*.vue").Concat(Files(Web, "*.ts")))
        {
            if (file == Path.Combine(Web, "api", "bridge.ts")) continue;
            var source = File.ReadAllText(file);
            Assert.DoesNotMatch(@"\bbridge\s*\.\s*call\b", source);
            Assert.DoesNotMatch(@"\bany\b|<\s*(?:select|datalist)\b", source);
        }
    }

    [Fact]
    public void FrontendShellsRemainThin()
    {
        Assert.InRange(File.ReadLines(Path.Combine(Web, "views", "DiscoverView.vue")).Count(), 1, 180);
        Assert.InRange(File.ReadLines(Path.Combine(Web, "views", "SettingsView.vue")).Count(), 1, 150);
        Assert.All(Files(Path.Combine(Web, "stores"), "*.ts"), file => Assert.True(File.ReadLines(file).Count() <= 220, file));
    }

    [Fact]
    public void RouteContractMatchesCompositionRoot()
    {
        var dir = Directory.CreateTempSubdirectory("era-contract-");
        try
        {
            using var graph = EraServices.Create(AppPaths.Resolve(dir.FullName), new NativeDialogHooks());
            var routes = graph.Dispatcher.RouteNames.Order(StringComparer.Ordinal).ToArray();
            var text = File.ReadAllText(Path.Combine(Web, "api", "contracts.ts"));
            var contract = Regex.Matches(text, @"'([\w.]+)': Rpc<").Select(m => m.Groups[1].Value);
            Assert.Equal(contract.Order(StringComparer.Ordinal), routes);
            var endpoints = Files(Path.Combine(Web, "api"), "*.ts")
                .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"endpoint\('([\w.]+)'\)").Select(m => m.Groups[1].Value));
            Assert.Equal(endpoints.Order(StringComparer.Ordinal), routes);
            Assert.True(routes.Length >= 90);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void LocaleDictionariesAreCompleteAndConsistent()
    {
        var localeDir = Path.Combine(Web, "i18n", "locales");
        var expectedFiles = new[] { "zh-CN.json", "zh-TW.json", "en-US.json" };
        var dicts = new Dictionary<string, Dictionary<string, string>>();
        foreach (var name in expectedFiles)
        {
            var path = Path.Combine(localeDir, name);
            Assert.True(File.Exists(path), $"Missing locale file: {path}");
            var parsed = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
            Assert.NotNull(parsed);
            Assert.NotEmpty(parsed!);
            Assert.All(parsed!, kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), $"Empty value for {name}:{kv.Key}"));
            dicts[name] = parsed!;
        }

        var baseline = dicts["zh-CN.json"];
        var about = File.ReadAllText(Path.Combine(Web, "components", "settings", "SystemAboutSettings.vue"));
        Assert.DoesNotMatch(@"[\u3400-\u9fff]", about);
        var keys = Regex.Matches(about, @"\bt\('([^']+)'");
        Assert.NotEmpty(keys);
        Assert.All(keys, m => Assert.True(baseline.ContainsKey(m.Groups[1].Value), m.Value));
        var baselineKeys = baseline.Keys.Order(StringComparer.Ordinal).ToArray();
        foreach (var (name, dict) in dicts)
        {
            Assert.Equal(baselineKeys, dict.Keys.Order(StringComparer.Ordinal).ToArray());
            foreach (var key in baselineKeys)
            {
                var expectedParams = Regex.Matches(baseline[key], @"\{(\w+)\}").Select(m => m.Groups[1].Value).Order(StringComparer.Ordinal).ToArray();
                var actualParams = Regex.Matches(dict[key], @"\{(\w+)\}").Select(m => m.Groups[1].Value).Order(StringComparer.Ordinal).ToArray();
                Assert.Equal(expectedParams, actualParams);
            }
        }
    }

    [Fact]
    public void GeneratedPacksShareTheOnlyOptionsParser()
    {
        var owners = Files(Core, "*.cs").Where(f => File.ReadAllText(f).Contains("resourcePacks:", StringComparison.Ordinal));
        Assert.Equal(Path.Combine(Core, "ResourcePackOptions.cs"), Assert.Single(owners));
    }

    [Fact]
    public void ReleaseVersionsAreSynchronized()
    {
        var csproj = File.ReadAllText(Path.Combine(Root, "src", "EraLauncher.Host", "EraLauncher.Host.csproj"));
        var buildScript = File.ReadAllText(Path.Combine(Root, "scripts", "build-release.ps1"));
        var iss = File.ReadAllText(Path.Combine(Root, "installer", "EraLauncher.iss"));

        var hostVer = Regex.Match(csproj, @"<Version>([^<]+)</Version>").Groups[1].Value.Trim();
        var scriptVer = Regex.Match(buildScript, @"\$version\s*=\s*""([^""]+)""").Groups[1].Value.Trim();
        var issVer = Regex.Match(iss, @"#define\s+AppVersion\s+""([^""]+)""").Groups[1].Value.Trim();

        Assert.False(string.IsNullOrWhiteSpace(hostVer));
        Assert.Equal(EraLauncher.Core.Updates.UpdateService.CurrentVersion, hostVer);
        Assert.Equal(hostVer, scriptVer);
        Assert.Equal(hostVer, issVer);
    }
}

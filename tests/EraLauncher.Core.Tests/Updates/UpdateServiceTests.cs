using EraLauncher.Core.Updates;
using Xunit;

namespace EraLauncher.Core.Tests.Updates;

public sealed class UpdateServiceTests
{
    [Theory]
    [InlineData("0.4.0", "0.3.7", true)]
    [InlineData("v1.0.0", "0.9.9", true)]
    [InlineData("0.3.7", "0.3.7-m2.7", false)]
    [InlineData("0.3.6", "0.3.7", false)]
    [InlineData("0.3.8", "0.3.7", true)]
    public void IsNewerVersion_ComparesSemVerCorrectly(string latest, string current, bool expected)
    {
        Assert.Equal(expected, UpdateService.IsNewerVersion(latest, current));
    }

    [Fact]
    public void BuildManifestCandidateUrls_RespectsDomesticVsOfficialMirror()
    {
        var domestic = UpdateService.BuildManifestCandidateUrls("ARE-AAC/EraLauncher", "bmclapi");
        Assert.StartsWith("https://edgeone.gh-proxy.org/https://github.com/ARE-AAC/EraLauncher/", domestic[0]);
        Assert.True(domestic.Count >= 6);
        Assert.Contains(domestic, u => u.StartsWith("https://github.com/ARE-AAC/EraLauncher/", StringComparison.Ordinal));

        var official = UpdateService.BuildManifestCandidateUrls("ARE-AAC/EraLauncher", "official");
        Assert.StartsWith("https://github.com/ARE-AAC/EraLauncher/", official[0]);
    }

    [Fact]
    public void BuildDownloadCandidateUrls_AddsJsDelivrCdnOnlyForImmutableGitHubRawBlobs()
    {
        const string sha = "04abd0063b029367042924940abf786597f3e5c0ef87629d8411305ebab0f6c7";
        const string rawBlob = $"https://raw.githubusercontent.com/ARE-AAC/BohemiaChronicles-Pack/main/blobs/{sha}.bin";
        var candidates = UpdateService.BuildDownloadCandidateUrls(rawBlob, "balanced");
        Assert.Equal($"https://cdn.jsdelivr.net/gh/ARE-AAC/BohemiaChronicles-Pack@main/blobs/{sha}.bin", candidates[0]);
        Assert.Equal($"https://fastly.jsdelivr.net/gh/ARE-AAC/BohemiaChronicles-Pack@main/blobs/{sha}.bin", candidates[1]);
        Assert.Contains(candidates, u => u.StartsWith("https://edgeone.gh-proxy.org/", StringComparison.Ordinal));
        Assert.Equal(rawBlob, candidates[^1]);

        const string mutableCatalog = "https://raw.githubusercontent.com/ARE-AAC/EraLauncher/main/catalog/featured-packs.json";
        var catalogCandidates = UpdateService.BuildDownloadCandidateUrls(mutableCatalog, "balanced");
        Assert.StartsWith("https://edgeone.gh-proxy.org/", catalogCandidates[0]);
        Assert.DoesNotContain(catalogCandidates, u => u.Contains("jsdelivr.net", StringComparison.Ordinal));

        var official = UpdateService.BuildDownloadCandidateUrls(rawBlob, "official");
        Assert.Equal(rawBlob, official[0]);
    }

    [Fact]
    public void ParseLatestManifest_SelectsMatchingLiteOrPortableArtifact()
    {
        const string json = """
            {
              "version": "0.4.0",
              "publishedAt": "2026-12-27T00:00:00Z",
              "notes": "新增光影调参台",
              "releaseUrl": "https://github.com/ARE-AAC/EraLauncher/releases/tag/v0.4.0",
              "lite": {
                "url": "https://github.com/ARE-AAC/EraLauncher/releases/download/v0.4.0/EraLauncher-Lite.zip",
                "sha256": "AAAA",
                "sizeBytes": 3500000
              },
              "portable": {
                "url": "https://github.com/ARE-AAC/EraLauncher/releases/download/v0.4.0/EraLauncher-Portable.zip",
                "sha256": "BBBB",
                "sizeBytes": 71000000
              },
              "portablePatch": {
                "url": "https://github.com/ARE-AAC/EraLauncher/releases/download/v0.4.0/EraLauncher-PortablePatch.zip",
                "sha256": "CCCC",
                "sizeBytes": 4200000,
                "runtimeVersion": "8.0.34"
              }
            }
            """;

        var lite = UpdateService.ParseLatestManifest(json, "0.3.7", isPortable: false, "ARE-AAC/EraLauncher", "test");
        Assert.True(lite.HasUpdate);
        Assert.Equal("lite", lite.PackageKind);
        Assert.Equal("AAAA", lite.ExpectedSha256);
        Assert.Contains("Lite.zip", lite.DownloadUrl);

        var portableFull = UpdateService.ParseLatestManifest(json, "0.3.7", isPortable: true, "ARE-AAC/EraLauncher", "test", "8.0.12");
        Assert.True(portableFull.HasUpdate);
        Assert.Equal("portable", portableFull.PackageKind);
        Assert.Equal("BBBB", portableFull.ExpectedSha256);
        Assert.Contains("Portable.zip", portableFull.DownloadUrl);

        var portablePatch = UpdateService.ParseLatestManifest(json, "0.3.7", isPortable: true, "ARE-AAC/EraLauncher", "test", "8.0.34");
        Assert.True(portablePatch.HasUpdate);
        Assert.Equal("portable-patch", portablePatch.PackageKind);
        Assert.Equal("CCCC", portablePatch.ExpectedSha256);
        Assert.Contains("PortablePatch.zip", portablePatch.DownloadUrl);
    }

    [Fact]
    public void TryReadLocalDotNetRuntimeVersion_ExtractsExactRuntimePackVersion()
    {
        var dir = Directory.CreateTempSubdirectory("era-rt-");
        try
        {
            Assert.Null(UpdateService.TryReadLocalDotNetRuntimeVersion(dir.FullName));
            File.WriteAllText(Path.Combine(dir.FullName, "coreclr.dll"), "stub");
            File.WriteAllText(Path.Combine(dir.FullName, "EraLauncher.deps.json"), """
                {
                  "targets": {
                    ".NETCoreApp,Version=v8.0/win-x64": {
                      "runtimepack.Microsoft.NETCore.App.Runtime.win-x64/8.0.34": {}
                    }
                  }
                }
                """);
            Assert.Equal("8.0.34", UpdateService.TryReadLocalDotNetRuntimeVersion(dir.FullName));
        }
        finally { dir.Delete(true); }
    }
}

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
        Assert.StartsWith("https://gh-proxy.com/https://github.com/ARE-AAC/EraLauncher/", domestic[0]);

        var official = UpdateService.BuildManifestCandidateUrls("ARE-AAC/EraLauncher", "official");
        Assert.StartsWith("https://github.com/ARE-AAC/EraLauncher/", official[0]);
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
              }
            }
            """;

        var lite = UpdateService.ParseLatestManifest(json, "0.3.7", isPortable: false, "ARE-AAC/EraLauncher", "test");
        Assert.True(lite.HasUpdate);
        Assert.Equal("lite", lite.PackageKind);
        Assert.Equal("AAAA", lite.ExpectedSha256);
        Assert.Contains("Lite.zip", lite.DownloadUrl);

        var portable = UpdateService.ParseLatestManifest(json, "0.3.7", isPortable: true, "ARE-AAC/EraLauncher", "test");
        Assert.True(portable.HasUpdate);
        Assert.Equal("portable", portable.PackageKind);
        Assert.Equal("BBBB", portable.ExpectedSha256);
        Assert.Contains("Portable.zip", portable.DownloadUrl);
    }
}

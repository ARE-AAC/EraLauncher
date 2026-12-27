using System.IO.Compression;
using EraLauncher.Core.Config;
using EraLauncher.Core.Diagnostics;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Multiplayer;

namespace EraLauncher.Core.Tests.Multiplayer;

public sealed class TerracottaAndCrashTests : IDisposable
{
    private readonly string _tempDir;

    public TerracottaAndCrashTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "EraM2Tests_" + Guid.NewGuid().ToString("N"));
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

    [Fact]
    public void Terracotta_ParsesHostOkGuestOkAndExceptionStates()
    {
        var hostJson = """
        {
          "state": "host-ok",
          "index": 4,
          "room": "U/ABCD-EFGH-1234-5678",
          "profiles": [
            { "machine_id": "m1", "name": "BohemiaKnight", "vendor": "EraLauncher", "kind": "HOST" }
          ]
        }
        """;
        var h = TerracottaService.ParseStateJson(hostJson, 12345, "v0.4.2", "v2.5.0");
        Assert.Equal("host-ok", h.State);
        Assert.Equal("U/ABCD-EFGH-1234-5678", h.RoomCode);
        Assert.Single(h.Profiles);
        Assert.Equal("HOST", h.Profiles[0].Kind);

        var guestJson = """{ "state": "guest-ok", "index": 7, "url": "127.0.0.1:25566", "profiles": [] }""";
        var g = TerracottaService.ParseStateJson(guestJson, 12345, "v0.4.2", "v2.5.0");
        Assert.Equal("guest-ok", g.State);
        Assert.Equal("127.0.0.1:25566", g.GuestJoinUrl);

        var excJson = """{ "state": "exception", "index": 8, "type": 4 }""";
        var e = TerracottaService.ParseStateJson(excJson, 12345, "v0.4.2", "v2.5.0");
        Assert.Equal(4, e.ExceptionType);
        Assert.Contains("房主端", e.ExceptionMessage ?? "");
    }

    [Fact]
    public async Task CrashAnalyzer_DiagnosesMissingDepAndOom_AndExportsRedactedZip()
    {
        File.WriteAllText(Path.Combine(_tempDir, "portable.flag"), "1");
        var paths = AppPaths.Resolve(_tempDir, _tempDir, false);
        var mgr = new InstanceManager(paths);
        var inst = await mgr.CreateAsync(new CreateInstanceRequest { Name = "CrashTest", McVersion = "1.21.1", LoaderType = ModLoaderType.NeoForge });

        Directory.CreateDirectory(Path.Combine(inst.GameDir, "logs"));
        Directory.CreateDirectory(Path.Combine(inst.GameDir, "crash-reports"));
        await File.WriteAllTextAsync(Path.Combine(inst.GameDir, "logs", "latest.log"), """
        [main/INFO]: Starting with --accessToken super_secret_token_xyz
        [main/ERROR]: Mod example_medieval requires moonlight 2.13.0 or above
        [main/FATAL]: java.lang.OutOfMemoryError: Java heap space
        """);

        var svc = new CrashAnalyzerService();
        var report = svc.AnalyzeInstance(inst, exitCode: 1);

        Assert.Contains(report.Causes, c => c.Title.Contains("OutOfMemoryError"));
        Assert.Contains(report.Causes, c => c.Title.Contains("moonlight"));
        Assert.DoesNotContain("super_secret_token_xyz", report.Excerpt);

        var outZip = Path.Combine(_tempDir, "crash_export.zip");
        await svc.ExportCrashReportZipAsync(inst, outZip, exitCode: 1);
        Assert.True(File.Exists(outZip));

        using var zip = ZipFile.OpenRead(outZip);
        var logEntry = zip.GetEntry("logs/latest.log");
        Assert.NotNull(logEntry);
        using var sr = new StreamReader(logEntry!.Open());
        var logText = await sr.ReadToEndAsync();
        Assert.DoesNotContain("super_secret_token_xyz", logText);
        Assert.Contains("[REDACTED]", logText);
        Assert.NotNull(zip.GetEntry("诊断摘要.txt"));
    }

    [Fact]
    public async Task Terracotta_PersistsInDataRootAndMigratesLegacyRuntime()
    {
        File.WriteAllText(Path.Combine(_tempDir, "portable.flag"), "1");
        var paths = AppPaths.Resolve(_tempDir, _tempDir, false);
        var legacyDir = Path.Combine(paths.RuntimeDir, "terracotta");
        Directory.CreateDirectory(legacyDir);
        var legacyExe = Path.Combine(legacyDir, "terracotta-0.4.2-windows-x86_64.exe");
        await File.WriteAllTextAsync(legacyExe, "fake-terracotta-binary");

        using var http = new HttpClient();
        using var svc = new TerracottaService(paths, http);
        Assert.StartsWith(paths.DataRoot, svc.TerracottaDir, StringComparison.OrdinalIgnoreCase);

        var found = svc.FindExecutablePath();
        Assert.NotNull(found);
        Assert.StartsWith(svc.TerracottaDir, found!, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(found));

        var status = await svc.GetStatusAsync();
        Assert.True(status.BinaryInstalled);
    }
}

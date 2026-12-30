using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using EraLauncher.Core.Auth;
using EraLauncher.Core.Instances;
using EraLauncher.Core.Launch;

namespace EraLauncher.Core.Tests.Launch;

public sealed class PeerSkinSyncSupportTests
{
    private static byte[] MakeSyntheticValidPng(int width, int height, int idatBytes)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        void WriteChunk(string type, byte[] data)
        {
            Span<byte> len = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
            ms.Write(len);
            ms.Write(Encoding.ASCII.GetBytes(type));
            ms.Write(data);
            ms.Write(new byte[4]);
        }

        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        WriteChunk("IHDR", ihdr);
        WriteChunk("IDAT", new byte[idatBytes]);
        WriteChunk("IEND", []);
        return ms.ToArray();
    }

    private static EraInstance MakeInstance(string gameDir, string mcVersion = "1.21.1", ModLoaderType loaderType = ModLoaderType.NeoForge) =>
        new()
        {
            Id = "inst-peer-skin",
            Name = "PeerSkinTest",
            McVersion = mcVersion,
            LoaderType = loaderType,
            GameDir = gameDir,
            MinecraftRootDir = gameDir
        };

    [Fact]
    public void BundledCompanionJarIsEmbeddedAndContainsNeoForgeMetadata()
    {
        var bytes = PeerSkinSyncSupport.ReadBundledJarBytes();
        Assert.InRange(bytes.Length, 4096, 256 * 1024);

        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        Assert.NotNull(zip.GetEntry("META-INF/neoforge.mods.toml"));
        Assert.NotNull(zip.GetEntry("era_skin_sync.mixins.json"));
        Assert.NotNull(zip.GetEntry("io/starera/skinsync/EraSkinSyncMod.class"));
    }

    [Fact]
    public void InstallsAtomicallyCleansDisabledCopiesAndReportsStatus()
    {
        var dir = Directory.CreateTempSubdirectory("era-peer-skin-");
        try
        {
            var modsDir = Path.Combine(dir.FullName, "mods");
            Directory.CreateDirectory(modsDir);
            var staleDisabled = Path.Combine(modsDir, "era-skin-sync-1.21.1-neoforge-0.9.0.jar.disabled");
            File.WriteAllText(staleDisabled, "stale");

            var inst = MakeInstance(dir.FullName);
            var before = PeerSkinSyncSupport.GetStatus(inst);
            Assert.True(before.Supported);
            Assert.False(before.Installed);

            var after = PeerSkinSyncSupport.EnsureInstalled(inst);
            Assert.True(after.Supported);
            Assert.True(after.Installed);
            Assert.Equal(PeerSkinSyncSupport.BundledFileName, after.InstalledFileName);
            Assert.True(File.Exists(Path.Combine(modsDir, PeerSkinSyncSupport.BundledFileName)));
            Assert.False(File.Exists(staleDisabled));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void RejectsUnsupportedMinecraftOrLoaderVersions()
    {
        var dir = Directory.CreateTempSubdirectory("era-peer-skin-unsup-");
        try
        {
            var fabric = MakeInstance(dir.FullName, "1.21.1", ModLoaderType.Fabric);
            Assert.False(PeerSkinSyncSupport.GetStatus(fabric).Supported);
            Assert.Throws<InvalidOperationException>(() => PeerSkinSyncSupport.EnsureInstalled(fabric));

            var oldMc = MakeInstance(dir.FullName, "1.20.1", ModLoaderType.NeoForge);
            Assert.False(PeerSkinSyncSupport.GetStatus(oldMc).Supported);
            Assert.Throws<InvalidOperationException>(() => PeerSkinSyncSupport.EnsureInstalled(oldMc));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void BuildsJvmArgsOnlyForValidOfflineSkinsWithinSizeLimit()
    {
        var dir = Directory.CreateTempSubdirectory("era-peer-skin-jvm-");
        try
        {
            var skinPath = Path.Combine(dir.FullName, "knight.png");
            File.WriteAllBytes(skinPath, ValidSkin.Png);

            var offline = new AccountRecord
            {
                Id = "acc-1",
                Username = "Knight",
                Type = AccountType.Offline,
                Uuid = Guid.NewGuid().ToString("N"),
                SkinPath = skinPath,
                SkinModel = "slim"
            };
            var args = PeerSkinSyncSupport.BuildJvmArguments(offline);
            Assert.Equal(2, args.Count);
            Assert.Equal($"-Dera.skin.path={Path.GetFullPath(skinPath)}", args[0]);
            Assert.Equal("-Dera.skin.model=slim", args[1]);

            var microsoft = offline with { Type = AccountType.Microsoft };
            Assert.Empty(PeerSkinSyncSupport.BuildJvmArguments(microsoft));

            var spoofedPath = Path.Combine(dir.FullName, "fake.png");
            File.WriteAllText(spoofedPath, "not a png");
            var spoofed = offline with { SkinPath = spoofedPath };
            Assert.False(PeerSkinSyncSupport.TryBuildJvmArguments(spoofed, out _, out var spoofReason));
            Assert.NotNull(spoofReason);

            // 512x512 HD skin is valid for localSkinServer, but must cleanly report skipReason for peer sync
            var ultraHdPath = Path.Combine(dir.FullName, "ultra512.png");
            File.WriteAllBytes(ultraHdPath, MakeSyntheticValidPng(512, 512, 64));
            Assert.False(PeerSkinSyncSupport.TryBuildJvmArguments(offline with { SkinPath = ultraHdPath }, out _, out var hdReason));
            Assert.Contains("512x512", hdReason, StringComparison.Ordinal);

            // Oversized (>128 KiB) skin must cleanly report skipReason
            var hugePath = Path.Combine(dir.FullName, "huge.png");
            File.WriteAllBytes(hugePath, MakeSyntheticValidPng(256, 256, PeerSkinSyncSupport.MaxSyncableSkinBytes + 64));
            Assert.False(PeerSkinSyncSupport.TryBuildJvmArguments(offline with { SkinPath = hugePath }, out _, out var sizeReason));
            Assert.Contains("128 KiB", sizeReason, StringComparison.Ordinal);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void RemoveIfGeneratedUnmountsLegacyOfflineSkinPackToPreventTeammateCloning()
    {
        var dir = Directory.CreateTempSubdirectory("era-peer-skin-cleanup-");
        try
        {
            var skinPath = Path.Combine(dir.FullName, "hero.png");
            File.WriteAllBytes(skinPath, ValidSkin.Png);
            var inst = MakeInstance(dir.FullName);
            var account = new AccountRecord
            {
                Id = "acc-2",
                Username = "Hero",
                Type = AccountType.Offline,
                Uuid = Guid.NewGuid().ToString("N"),
                SkinPath = skinPath,
                SkinModel = "classic"
            };

            var packPath = OfflineSkinPackWriter.Sync(inst, account);
            Assert.NotNull(packPath);
            Assert.True(File.Exists(packPath));
            var optionsPath = Path.Combine(dir.FullName, "options.txt");
            Assert.Contains("file/EraOfflineSkin.zip", File.ReadAllText(optionsPath), StringComparison.Ordinal);

            OfflineSkinPackWriter.RemoveIfGenerated(inst);
            Assert.False(File.Exists(packPath));
            Assert.DoesNotContain("file/EraOfflineSkin.zip", File.ReadAllText(optionsPath), StringComparison.Ordinal);
        }
        finally { dir.Delete(true); }
    }
}

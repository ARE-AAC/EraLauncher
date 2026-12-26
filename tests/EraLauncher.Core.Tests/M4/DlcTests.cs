using System.Text.Json;
using EraLauncher.Core.Dlc;
using EraLauncher.Core.Instances;

namespace EraLauncher.Core.Tests.M4;

public sealed class DlcTests : PackFixture
{
    [Fact]
    public async Task TierOneMountIsIsolatedReusableAndPrunesDirectories()
    {
        var i = await Install();
        var item = Addon("art", 1, "resourcepacks/theme/music.ogg");
        await Sync(i, item);
        var book = Read(i, ".era-pack/ledger.json");
        var result = await Dlc.EnableAsync(i.Id, "art");
        var file = Assert.Single(Assert.Single(result.Installed).Mounts);
        var store = ".era-dlc/store/art/" + file.Path;
        Assert.Equal(Read(i, store), Read(i, file.Path));
        if (OperatingSystem.IsWindows() && new DriveInfo(Path.GetPathRoot(i.GameDir)!).DriveFormat == "NTFS")
            Assert.Equal(MaterializeMode.HardLinked, file.Mode);
        var off = await Dlc.DisableAsync(i.Id, "art");
        Assert.False(Assert.Single(off.Installed).Enabled);
        Assert.False(Directory.Exists(PathIn(i, "resourcepacks/theme")));
        Assert.True(File.Exists(PathIn(i, store)));
        Assert.Equal(book, Read(i, ".era-pack/ledger.json"));
        await Dlc.EnableAsync(i.Id, "art");
        Assert.Single(Mock.Calls.Where(x => x == item.ArchiveUrl));
    }

    [Fact]
    public async Task TierTwoTakesPreToggleSnapshots()
    {
        var i = await Install(FileSpec("mods/base.jar", "base"));
        await Sync(i, Addon("rules", 2));
        await Dlc.EnableAsync(i.Id, "rules");
        await Dlc.DisableAsync(i.Id, "rules");
        var snapshots = Directory.GetDirectories(PathIn(i, ".era-backups"), "dlc-rules-*");
        Assert.Equal(2, snapshots.Length);
        Assert.All(snapshots, dir => Assert.Equal("base", File.ReadAllText(Path.Combine(dir, "mods/base.jar"))));
        Assert.Single(snapshots.Where(dir => File.Exists(Path.Combine(dir, "mods/rules.jar"))));
        Assert.Equal("base", Read(i, "mods/base.jar"));
    }

    [Fact]
    public async Task VaultRoundTripMovesOnlyBoundWorldsAndRequiresExactConsent()
    {
        var i = await Install();
        await Sync(i, Addon("worlds", 3));
        Put(i.GameDir, "saves/甲/region/a.mca", "terrain");
        Put(i.GameDir, "saves/乙/level.dat", "world2");
        Put(i.GameDir, "saves/未绑定/level.dat", "world3");
        await Dlc.EnableAsync(i.Id, "worlds", ["甲"]);
        await Dlc.BindSaveAsync(i.Id, "worlds", "乙");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Dlc.DisableAsync(i.Id, "worlds", ["甲"]));
        Assert.True(File.Exists(PathIn(i, "mods/worlds.jar")));
        var off = await Dlc.DisableAsync(i.Id, "worlds", ["甲", "乙"]);
        Assert.Equal(2, off.Vault.Length);
        Assert.Equal(["未绑定"], off.Worlds);
        Assert.False(Directory.Exists(PathIn(i, "saves/甲")));
        Assert.False(File.Exists(PathIn(i, "mods/worlds.jar")));
        Assert.Equal("terrain", Read(i, ".era-dlc/vault_saves/worlds/甲/region/a.mca"));
        Assert.Equal("world3", Read(i, "saves/未绑定/level.dat"));
        Assert.Empty((await Dlc.EnableAsync(i.Id, "worlds")).Vault);
        Assert.Equal("terrain", Read(i, "saves/甲/region/a.mca"));
        Assert.Equal("world2", Read(i, "saves/乙/level.dat"));
    }

    [Fact]
    public async Task VaultCollisionAbortsWithoutOverwritingEitherCopy()
    {
        var i = await Install();
        await Sync(i, Addon("terrain", 3));
        Put(i.GameDir, "saves/Survival/level.dat", "old");
        await Dlc.EnableAsync(i.Id, "terrain", ["Survival"]);
        await Dlc.DisableAsync(i.Id, "terrain", ["Survival"]);
        Put(i.GameDir, "saves/Survival/level.dat", "new");
        await Assert.ThrowsAsync<IOException>(() => Dlc.EnableAsync(i.Id, "terrain"));
        Assert.Equal("new", Read(i, "saves/Survival/level.dat"));
        Assert.Equal("old", Read(i, ".era-dlc/vault_saves/terrain/Survival/level.dat"));
        Assert.False(File.Exists(PathIn(i, "mods/terrain.jar")));
        Assert.False((await Dlc.ListAsync(i.Id)).Installed.Single().Enabled);
    }

    [Fact]
    public async Task VersionAndBidirectionalConflictCheckedBeforeDownloads()
    {
        var i = await Install();
        var blocked = Addon("a") with { RequiresPackMinVersion = "2.0" };
        var b = Addon("b") with { ConflictsWith = ["c"] };
        var c = Addon("c");
        await Sync(i, blocked, b, c);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Dlc.EnableAsync(i.Id, "a"));
        await Dlc.EnableAsync(i.Id, "b");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Dlc.EnableAsync(i.Id, "c"));
        Assert.DoesNotContain(blocked.ArchiveUrl, Mock.Calls);
        Assert.DoesNotContain(c.ArchiveUrl, Mock.Calls);
    }

    [Fact]
    public async Task ProtectsManagedAndUntrackedFilesBothDirections()
    {
        var i = await Install(FileSpec("mods/base.jar", "base"));
        Put(i.GameDir, "mods/user.jar", "user");
        await Sync(i, Addon("base"), Addon("user"), Addon("extra"));
        await Assert.ThrowsAsync<IOException>(() => Dlc.EnableAsync(i.Id, "base"));
        await Assert.ThrowsAsync<IOException>(() => Dlc.EnableAsync(i.Id, "user"));
        await Dlc.EnableAsync(i.Id, "extra");
        Publish("2", FileSpec("mods/extra.jar", "new"), FileSpec("mods/base.jar", "base"));
        await Apply(i);
        Assert.Equal("payload:extra", Read(i, "mods/extra.jar"));
        Assert.DoesNotContain("extra.jar", Read(i, ".era-pack/ledger.json"));
        await Dlc.DisableAsync(i.Id, "extra");
        Assert.Equal("base", Read(i, "mods/base.jar"));
        Assert.Equal("user", Read(i, "mods/user.jar"));
    }

    [Theory]
    [InlineData("saves/level.dat")]
    [InlineData("../outside")]
    [InlineData("mods/../../outside")]
    [InlineData("options.txt")]
    [InlineData("resourcepacks/EraAutoChinese.zip")]
    [InlineData(".era-pack/ledger.json")]
    public async Task RejectsUnsafeArchiveAndLeavesNoPayload(string path)
    {
        var i = await Install();
        await Sync(i, Addon("unsafe", 1, "mods/first.jar", path));
        await Assert.ThrowsAsync<InvalidDataException>(() => Dlc.EnableAsync(i.Id, "unsafe"));
        Assert.False(File.Exists(PathIn(i, "mods/first.jar")));
        Assert.False(Directory.Exists(PathIn(i, ".era-dlc/store/unsafe")));
    }

    [Fact]
    public async Task RejectsArchiveDigestMismatch()
    {
        var i = await Install();
        await Sync(i, Addon() with { Sha256 = new string('a', 64) });
        await Assert.ThrowsAsync<InvalidDataException>(() => Dlc.EnableAsync(i.Id, "addon"));
        Assert.Empty((await Dlc.ListAsync(i.Id)).Installed);
    }

    [Fact]
    public async Task RejectsBadWorldAndModifiedMount()
    {
        var i = await Install();
        await Sync(i, Addon("heavy", 3));
        await Dlc.EnableAsync(i.Id, "heavy");
        await Assert.ThrowsAsync<InvalidDataException>(() => Dlc.BindSaveAsync(i.Id, "heavy", "../not-a-world"));
        Put(i.GameDir, "mods/heavy.jar", "edited");
        await Assert.ThrowsAsync<IOException>(() => Dlc.DisableAsync(i.Id, "heavy", []));
        Assert.Equal("edited", Read(i, "mods/heavy.jar"));
    }

    [Fact]
    public async Task CorruptMountRegistryStopsPackWorkWithoutErasingState()
    {
        var i = await Install();
        Put(i.GameDir, ".era-dlc/state.json", "bad");
        Publish("2", FileSpec("mods/new.jar", "new"));
        await Assert.ThrowsAsync<JsonException>(() => Packs.CheckAsync(i.Id));
        Assert.Equal("bad", Read(i, ".era-dlc/state.json"));
        Assert.False(File.Exists(PathIn(i, "mods/new.jar")));
    }
}

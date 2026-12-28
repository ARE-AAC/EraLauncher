using EraLauncher.Core.Launch;
using Xunit;

namespace EraLauncher.Core.Tests.Launch;

public sealed class GameWindowGuardTests
{
    private static readonly WindowRect Primary1680 = new(0, 0, 1680, 1002);

    [Fact]
    public void NeoForgeEarlyDisplayMinimizedRectIsRepairedToPrimaryCenter()
    {
        var corrupted = new WindowRect(-32008, -32031, -30712, -31272);
        var repaired = GameWindowGuard.ComputeRepairedNormalRect(corrupted, [Primary1680], Primary1680);

        Assert.NotNull(repaired);
        Assert.Equal(new WindowRect(192, 121, 1488, 880), repaired.Value);
    }

    [Fact]
    public void NormalVisibleWindowIsNotModified()
    {
        var healthy = new WindowRect(200, 101, 1480, 901);
        var repaired = GameWindowGuard.ComputeRepairedNormalRect(healthy, [Primary1680], Primary1680);

        Assert.Null(repaired);
    }

    [Fact]
    public void LeftSecondaryMonitorWindowWithNegativeCoordinatesIsNotTreatedAsOffScreen()
    {
        var leftMonitor = new WindowRect(-1920, 0, 0, 1040);
        var onLeftMonitor = new WindowRect(-1600, 120, -320, 840);
        var repaired = GameWindowGuard.ComputeRepairedNormalRect(
            onLeftMonitor,
            [leftMonitor, Primary1680],
            Primary1680);

        Assert.Null(repaired);
    }

    [Fact]
    public void OversizedOffScreenWindowIsClampedToPrimaryWorkArea()
    {
        var hugeCorrupted = new WindowRect(-32000, -32000, -29000, -30000);
        var repaired = GameWindowGuard.ComputeRepairedNormalRect(hugeCorrupted, [Primary1680], Primary1680);

        Assert.NotNull(repaired);
        Assert.Equal(Primary1680, repaired.Value);
    }

    [Fact]
    public void DegenerateZeroSizedRectFallsBackToDefaultSizeCentered()
    {
        var collapsed = new WindowRect(-32000, -32000, -32000, -32000);
        var repaired = GameWindowGuard.ComputeRepairedNormalRect(collapsed, [Primary1680], Primary1680);

        Assert.NotNull(repaired);
        Assert.Equal(1280, repaired.Value.Width);
        Assert.Equal(720, repaired.Value.Height);
        Assert.Equal(200, repaired.Value.Left);
        Assert.Equal(141, repaired.Value.Top);
    }
}

using MultiBar.Core.Services;
using MultiBar.Core.Tasks;

namespace MultiBar.Tests;

public sealed class AltTabTests
{
    private const int Tab = 0x09, Escape = 0x1B, Left = 0x25, LeftAlt = 0xA4, A = 0x41;

    private static AltTabAction Press(AltTabKeys keys, int key, bool ctrl = false, bool shift = false) =>
        keys.Handle(key, down: true, alt: true, ctrl, shift);

    [Fact]
    public void TabsUntilAltIsReleased()
    {
        var keys = new AltTabKeys(() => true);

        Assert.Equal(AltTabAction.Pass, Press(keys, Left));
        Assert.Equal(AltTabAction.Next, Press(keys, Tab));
        Assert.Equal(AltTabAction.Swallow, keys.Handle(Tab, false, true, false, false));
        Assert.Equal(AltTabAction.Previous, Press(keys, Tab, shift: true));
        Assert.Equal(AltTabAction.Previous, Press(keys, Left));
        Assert.Equal(AltTabAction.Pass, Press(keys, A));
        Assert.Equal(AltTabAction.Commit, keys.Handle(LeftAlt, false, false, false, false));
        Assert.False(keys.Active);
        Assert.Equal(AltTabAction.Pass, keys.Handle(LeftAlt, false, false, false, false));
    }

    [Fact]
    public void EscapeCancels_AndReleasingAltThenDoesNothing()
    {
        var keys = new AltTabKeys(() => true);
        Press(keys, Tab);

        Assert.Equal(AltTabAction.Cancel, Press(keys, Escape));
        Assert.Equal(AltTabAction.Pass, keys.Handle(LeftAlt, false, false, false, false));
    }

    [Fact]
    public void LeavesToWindows_WhenNotOurs()
    {
        Assert.Equal(AltTabAction.Pass, Press(new AltTabKeys(() => false), Tab));
        Assert.Equal(AltTabAction.Pass, Press(new AltTabKeys(() => true), Tab, ctrl: true));
        Assert.Equal(AltTabAction.Pass, new AltTabKeys(() => true).Handle(Tab, true, false, false, false));
    }

    [Theory]
    [InlineData(10, false, 1)] // the active window is first: pick the previous one
    [InlineData(10, true, 2)]
    [InlineData(99, false, 0)] // the active window is on another monitor: pick this one's front window
    [InlineData(99, true, 2)]
    public void FirstSelection(int active, bool backwards, int expected)
    {
        IntPtr[] windows = [10, 20, 30];
        Assert.Equal(expected, WindowOrder.FirstSelection(windows, active, backwards));
    }

    [Fact]
    public void FirstSelection_FewWindows()
    {
        Assert.Equal(-1, WindowOrder.FirstSelection([], 10, false));
        Assert.Equal(0, WindowOrder.FirstSelection([10], 10, false));
        Assert.Equal(0, WindowOrder.FirstSelection([10], 10, true));
    }
}

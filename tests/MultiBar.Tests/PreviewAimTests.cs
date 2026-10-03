using MultiBar.Core.Tasks;

namespace MultiBar.Tests;

public sealed class PreviewAimTests
{
    // Previews 256 px wide, centered over a button at x = 1000; their bottom edge is at y = 1380.
    // The mouse left the button at (1020, 1415), near its right edge.
    private const double Left = 872, Right = 1128, Bottom = 1380, Slack = 24;
    private const double OriginX = 1020, OriginY = 1415;

    private static bool Heading(double x, double y) =>
        PreviewAim.IsHeadingToPreviews(OriginX, OriginY, x, y, Left, Right, Bottom, Slack);

    [Fact]
    public void StraightUp_IsHeading()
    {
        Assert.True(Heading(1020, 1400));
    }

    [Fact]
    public void DiagonalTowardsFarCorner_IsHeading()
    {
        // Over the next button (44 px to the right), on a line to the previews' right corner
        Assert.True(Heading(1060, 1400));
        Assert.True(Heading(990, 1400));
    }

    [Fact]
    public void SidewaysAlongTheBar_IsNotHeading()
    {
        Assert.False(Heading(1064, 1415));
        Assert.False(Heading(1064, 1420));
    }

    [Fact]
    public void ShallowDiagonalPastThePreviews_IsNotHeading()
    {
        // Two buttons to the right while barely rising: aimed beyond the previews' right edge
        Assert.False(Heading(1108, 1410));
    }

    [Fact]
    public void PreviewsNotAboveOrigin_IsNotHeading()
    {
        Assert.False(PreviewAim.IsHeadingToPreviews(OriginX, 1370, 1020, 1360, Left, Right, Bottom, Slack));
    }
}

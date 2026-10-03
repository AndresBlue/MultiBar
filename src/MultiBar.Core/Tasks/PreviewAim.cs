namespace MultiBar.Core.Tasks;

/// <summary>
/// Tells whether the mouse is travelling from a taskbar button to the window previews open above it, so that
/// crossing other buttons on the way doesn't switch the previews (the "safe triangle" used by nested menus).
/// </summary>
public static class PreviewAim
{
    /// <summary>
    /// True when (<paramref name="x"/>, <paramref name="y"/>) lies inside the triangle between the point where the
    /// mouse left the previewed button and the bottom edge of the previews, widened by <paramref name="slack"/>
    /// on each side. Screen coordinates: the previews are above the origin (smaller y).
    /// </summary>
    public static bool IsHeadingToPreviews(double originX, double originY, double x, double y,
        double previewsLeft, double previewsRight, double previewsBottom, double slack)
    {
        if (y >= originY || originY <= previewsBottom)
        {
            // Not above where it started, or the previews aren't above the origin at all
            return false;
        }

        // 0 at the origin, 1 at the previews' bottom edge
        double progress = (originY - y) / (originY - previewsBottom);
        double left = originX + (previewsLeft - slack - originX) * progress;
        double right = originX + (previewsRight + slack - originX) * progress;
        return x >= left && x <= right;
    }
}

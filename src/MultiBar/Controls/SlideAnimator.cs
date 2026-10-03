using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MultiBar.Controls;

/// <summary>
/// Makes elements glide to their new place when layout moves them sideways, instead of jumping: an app opening or
/// closing re-centers the taskbar's icons, as on Windows 11.
/// </summary>
public sealed class SlideAnimator
{
    private static readonly Duration SlideTime = TimeSpan.FromMilliseconds(250);
    private static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    private readonly Dictionary<FrameworkElement, double> _positions = new();
    private readonly FrameworkElement _root;
    private double _rootWidth;

    /// <param name="root">Positions are tracked relative to this element (the bar).</param>
    public SlideAnimator(FrameworkElement root)
    {
        _root = root;
    }

    /// <summary>
    /// Call after each layout pass with the elements to keep track of. Elements seen for the first time, and
    /// everything when the root itself is resized, are placed without animation.
    /// </summary>
    public void Update(IEnumerable<FrameworkElement> elements)
    {
        bool rootResized = _root.ActualWidth != _rootWidth;
        _rootWidth = _root.ActualWidth;

        var seen = new HashSet<FrameworkElement>();
        foreach (FrameworkElement element in elements)
        {
            if (!element.IsVisible || VisualTreeHelper.GetParent(element) is not UIElement parent)
            {
                continue;
            }

            seen.Add(element);

            // Where layout puts the element, without the slide transform applied to it
            double x = parent.TranslatePoint(LayoutInformation.GetLayoutSlot(element).TopLeft, _root).X;
            if (!rootResized && _positions.TryGetValue(element, out double previous) && Math.Abs(previous - x) >= 0.5)
            {
                if (element.RenderTransform is not TranslateTransform { IsFrozen: false } transform)
                {
                    transform = new TranslateTransform();
                    element.RenderTransform = transform;
                }

                // Start from where it is drawn right now (it may still be sliding) and settle on the new place
                double from = previous + transform.X - x;
                transform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from, 0, SlideTime) { EasingFunction = Ease });
            }

            _positions[element] = x;
        }

        foreach (FrameworkElement gone in _positions.Keys.Where(element => !seen.Contains(element)).ToList())
        {
            _positions.Remove(gone);
        }
    }
}

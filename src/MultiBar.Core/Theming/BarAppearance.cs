using MultiBar.Core.Settings;

namespace MultiBar.Core.Theming;

/// <summary>How a bar's background is drawn (the same choices TranslucentTB offers).</summary>
public enum BarMaterial
{
    /// <summary>Windows 11's own look: acrylic tinted with the theme color, or solid when transparency effects are off.</summary>
    WindowsDefault,

    /// <summary>A solid color.</summary>
    Opaque,

    /// <summary>A flat color, possibly see-through, over whatever is behind the bar.</summary>
    Clear,

    /// <summary>Blurred background tinted with a color.</summary>
    Blur,

    /// <summary>Acrylic tinted with a color.</summary>
    Acrylic
}

/// <param name="Material">How the background is drawn.</param>
/// <param name="TintArgb">Color for the material as 0xAARRGGBB; null uses the theme's taskbar color.</param>
/// <param name="ShowLine">Whether the thin line along the top edge is drawn.</param>
public sealed record BarAppearance(BarMaterial Material, uint? TintArgb, bool ShowLine)
{
    public static readonly BarAppearance WindowsDefault = new(BarMaterial.WindowsDefault, null, true);

    /// <summary>
    /// The appearance for the user's choice. <paramref name="readTranslucentTb"/> returns the primary taskbar's
    /// TranslucentTB look, or null when TranslucentTB isn't styling it.
    /// </summary>
    public static BarAppearance Resolve(BarBackgroundStyle style, Func<BarAppearance?> readTranslucentTb) => style switch
    {
        BarBackgroundStyle.Automatic => readTranslucentTb() ?? WindowsDefault,
        BarBackgroundStyle.Transparent => new BarAppearance(BarMaterial.Clear, 0x00000000, false),
        BarBackgroundStyle.Solid => new BarAppearance(BarMaterial.Opaque, null, true),
        _ => WindowsDefault
    };
}

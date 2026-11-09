using System.Windows.Media;
using MultiBar.Core.Tasks;

namespace MultiBar.Tests;

public sealed class AppIconResolverTests
{
    [Fact]
    public void PremultipliedPixels_StayPremultiplied()
    {
        // Opaque white, then a half-transparent white edge pixel premultiplied (128, 128, 128, 128), then transparent
        byte[] pixels = { 255, 255, 255, 255, 128, 128, 128, 128, 0, 0, 0, 0 };
        Assert.Equal(PixelFormats.Pbgra32, AppIconResolver.PixelFormatOf(pixels));
    }

    [Fact]
    public void ColorAboveAlpha_IsStraightAlpha()
    {
        // The same half-transparent white edge pixel with straight alpha
        byte[] pixels = { 255, 255, 255, 255, 255, 255, 255, 128 };
        Assert.Equal(PixelFormats.Bgra32, AppIconResolver.PixelFormatOf(pixels));
    }
}

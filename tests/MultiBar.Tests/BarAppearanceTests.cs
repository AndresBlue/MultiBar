using MultiBar.Core.Settings;
using MultiBar.Core.Theming;

namespace MultiBar.Tests;

public sealed class BarAppearanceTests
{
    [Theory]
    [InlineData("#00000000", 0x00000000u)]
    [InlineData("#11223344", 0x44112233u)]
    [InlineData("#112233", 0xFF112233u)]
    [InlineData("#abc", 0xFFAABBCCu)]
    [InlineData("#abc8", 0x88AABBCCu)]
    public void TryParseColor_ReadsRgbaIntoArgb(string text, uint expected)
    {
        Assert.True(TranslucentTbSettings.TryParseColor(text, out uint argb));
        Assert.Equal(expected, argb);
    }

    [Theory]
    [InlineData("")]
    [InlineData("#12345")]
    [InlineData("#zzzzzz")]
    public void TryParseColor_RejectsInvalid(string text)
    {
        Assert.False(TranslucentTbSettings.TryParseColor(text, out _));
    }

    [Fact]
    public void ParseDesktopAppearance_ReadsClearWithCommentsAndBom()
    {
        const string json = "﻿// See https://TranslucentTB.github.io/config\n" +
            "{ \"desktop_appearance\": { \"accent\": \"clear\", \"color\": \"#00000080\", \"show_line\": false, }, }";

        BarAppearance? appearance = TranslucentTbSettings.ParseDesktopAppearance(json);

        Assert.Equal(new BarAppearance(BarMaterial.Clear, 0x80000000, false), appearance);
    }

    [Theory]
    [InlineData("normal", BarMaterial.WindowsDefault)]
    [InlineData("opaque", BarMaterial.Opaque)]
    [InlineData("blur", BarMaterial.Blur)]
    [InlineData("acrylic", BarMaterial.Acrylic)]
    public void ParseDesktopAppearance_MapsAccents(string accent, BarMaterial expected)
    {
        string json = $"{{ \"desktop_appearance\": {{ \"accent\": \"{accent}\", \"color\": \"#10203040\" }} }}";

        Assert.Equal(expected, TranslucentTbSettings.ParseDesktopAppearance(json)?.Material);
    }

    [Fact]
    public void ParseDesktopAppearance_OpaqueIgnoresAlpha()
    {
        const string json = "{ \"desktop_appearance\": { \"accent\": \"opaque\", \"color\": \"#10203000\" } }";

        Assert.Equal(0xFF102030u, TranslucentTbSettings.ParseDesktopAppearance(json)?.TintArgb);
    }

    [Fact]
    public void ParseDesktopAppearance_InvalidJson_ReturnsNull()
    {
        Assert.Null(TranslucentTbSettings.ParseDesktopAppearance("{ not json"));
    }

    [Fact]
    public void Resolve_Automatic_FallsBackToWindowsLook()
    {
        Assert.Equal(BarAppearance.WindowsDefault, BarAppearance.Resolve(BarBackgroundStyle.Automatic, () => null));
    }

    [Fact]
    public void Resolve_Automatic_UsesTranslucentTb()
    {
        var clear = new BarAppearance(BarMaterial.Clear, 0, false);

        Assert.Equal(clear, BarAppearance.Resolve(BarBackgroundStyle.Automatic, () => clear));
    }

    [Fact]
    public void Resolve_ExplicitChoiceIgnoresTranslucentTb()
    {
        var clear = new BarAppearance(BarMaterial.Clear, 0, false);

        Assert.Equal(BarMaterial.Opaque, BarAppearance.Resolve(BarBackgroundStyle.Solid, () => clear).Material);
        Assert.Equal(BarAppearance.WindowsDefault, BarAppearance.Resolve(BarBackgroundStyle.Acrylic, () => clear));
    }
}

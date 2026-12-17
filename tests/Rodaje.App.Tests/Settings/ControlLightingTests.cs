using Rodaje.App.Services.Settings;

namespace Rodaje.App.Tests.Settings;

public sealed class ControlLightingTests
{
    [Fact]
    public void ElContrasteDeWindowsYElTemaAccesibleMantienenLasOpcionesPlanas()
    {
        foreach (ThemeDefinition theme in Themes.BuiltIn)
        {
            Assert.False(ControlLighting.Active(false, theme, false));
            Assert.False(ControlLighting.Active(true, theme, true));
            Assert.Equal(theme != Themes.HighContrast, ControlLighting.Active(true, theme, false));
        }
    }

    [Theory]
    [InlineData("ControlBrush", "TextBrush", false)]
    [InlineData("ControlHoverBrush", "TextBrush", false)]
    [InlineData("ControlPressedBrush", "TextBrush", false)]
    [InlineData("ControlBorderBrush", "PanelBrush", true)]
    public void LaLuzRespetaElContrasteYSeInvierteSinCambiarElCentro(string colorKey, string against, bool border)
    {
        foreach (ThemeDefinition theme in Themes.BuiltIn)
        {
            uint color = theme.Color(colorKey);
            uint background = theme.Color(against);
            double target = Math.Min(border ? Personalization.UiContrast : Personalization.TextContrast,
                Personalization.Contrast(color, background));
            foreach (double point in new[] { 0, 0.09, 0.5, 0.91, 1 })
            {
                uint lit = ControlLighting.Shade(color, background, point, false, border);
                Assert.Equal(lit, ControlLighting.Shade(color, background, 1 - point, true, border));
                Assert.True(Personalization.Contrast(lit, background) >= target, theme.Name);
                if (point == 0.5) Assert.Equal(color, lit);
            }
        }
    }

    [Fact]
    public void ElGrafitoTieneVolumenYLaSeleccionMantieneSuTransparencia()
    {
        uint color = Themes.Graphite.Color("ControlBrush");
        uint text = Themes.Graphite.Color("TextBrush");
        Assert.True(ControlLighting.Shade(color, text, 0, false, false) > color);
        Assert.True(ControlLighting.Shade(color, text, 1, false, false) < color);
        const uint selected = 0x4DE8833A;
        Assert.Equal(0x4D, Personalization.Alpha(ControlLighting.Shade(selected, text, 1, true, false)));
    }
}

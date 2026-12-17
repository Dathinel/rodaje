namespace Rodaje.App.Services.Settings;

/// <summary>Iluminación de las superficies que se pueden pulsar. Mantiene el tono de la paleta en el centro.</summary>
internal static class ControlLighting
{
    internal static bool Active(bool enabled, ThemeDefinition theme, bool systemContrast) =>
        enabled && !systemContrast && !string.Equals(theme.Name, Themes.HighContrastName, StringComparison.OrdinalIgnoreCase);

    // En reposo, luz arriba y sombra abajo. Al presionar se invierte el bisel, sin mover la zona de clic.
    internal static uint Shade(uint color, uint foreground, double position, bool pressed, bool edge)
    {
        double height = pressed ? 1 - position : position;
        if (height == 0.5) return color;
        bool top = height < 0.5;
        bool pale = Personalization.Luminance(color) > 0.48;
        double amount = edge ? (top ? 0.22 : 0.32)
            : top ? (pale ? 0.50 : 0.14) : (pale ? 0.12 : 0.30);
        // La mayor parte del relieve se concentra en los extremos, fuera de las letras.
        if (height is > 0 and < 1) amount *= 0.44;

        uint toned = top ? Personalization.Lighten(color, amount) : Personalization.Darken(color, amount);
        if (Personalization.Alpha(color) != 255) return toned;
        // Los temas del usuario pueden estar justo en el límite. La luz no debe restar legibilidad.
        double limit = Math.Min(edge ? Personalization.UiContrast : Personalization.TextContrast, Personalization.Contrast(color, foreground));
        for (int i = 0; i < 6 && Personalization.Contrast(toned, foreground) < limit; ++i)
            toned = Personalization.Mix(color, toned, 0.5);
        return Personalization.Contrast(toned, foreground) >= limit ? toned : color;
    }
}

using Microsoft.UI.Xaml.Media;
using Rodaje.App.Services.Settings;

namespace Rodaje.App.Theme;

internal static partial class ThemeResources
{
    // Se comparten por recurso, nunca por botón. Cada diccionario de WinUI (Default, Dark, Light)
    // conserva su instancia y los controles ya abiertos ven los cambios en los mismos puntos.
    private static readonly List<(LinearGradientBrush Brush, string Key, uint Original)> Surfaces = [];
    private static bool _controlDepth;

    internal static void SetControlDepth(bool enabled)
    {
        if (_controlDepth == enabled) return;
        _controlDepth = enabled;
        RefreshDepth();
    }

    private static void RegisterDepth(string key, LinearGradientBrush surface)
    {
        if (key.StartsWith("RodajeAccentEdge", StringComparison.Ordinal)) return;
        uint original = ToArgb(surface.GradientStops[0].Color);
        PrepareStops(surface);
        Surfaces.Add((surface, key, original));
    }

    private static void PrepareStops(LinearGradientBrush brush)
    {
        var points = brush.GradientStops;
        if (points.Count != 2) return;
        points.Insert(1, new GradientStop { Offset = 0.09 });
        points.Insert(2, new GradientStop { Offset = 0.5 });
        points.Insert(3, new GradientStop { Offset = 0.91 });
    }

    private static void RefreshDepth()
    {
        bool active = ControlLighting.Active(_controlDepth, Current, IsHighContrast);
        uint accent = ToArgb(SolidColor("AccentBrush"));
        uint hover = ToArgb(SolidColor("AccentHoverBrush"));
        uint pressed = ToArgb(SolidColor("AccentPressedBrush"));
        uint text = Current.Color("TextBrush");
        uint panel = Current.Color("PanelBrush");
        foreach (var (surface, key, original) in Surfaces)
        {
            uint color = AccentFamily(original, accent, hover, pressed) ?? ControlTint.Derive(original, Current) ?? original;
            // Una selección translúcida conserva su proporción de acento, también en los temas claros.
            if (key == "ToggleButtonBackgroundChecked") color = Current.Color("AccentSubtleBrush");
            Paint(surface, color, key.EndsWith("Pressed", StringComparison.Ordinal), key.Contains("BorderBrush", StringComparison.Ordinal));
        }

        Paint((LinearGradientBrush)Brush("RodajeAccentEdge"), accent, false, true);
        Paint((LinearGradientBrush)Brush("RodajeAccentEdgePointerOver"), hover, false, true);
        Paint((LinearGradientBrush)Brush("RodajeAccentEdgePressed"), pressed, true, true);

        void Paint(LinearGradientBrush surface, uint color, bool down, bool edge)
        {
            PrepareStops(surface);
            foreach (GradientStop point in surface.GradientStops)
            {
                var value = ToColor(active ? ControlLighting.Shade(color, edge ? panel : text, point.Offset, down, edge) : color);
                if (point.Color != value) point.Color = value;
            }
        }
    }
}

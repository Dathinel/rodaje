using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Rodaje.App.Services.Packages;
using Rodaje.App.Services.Titles;
using Rodaje.App.Theme;
using Rodaje.Packages.Content;

namespace Rodaje.App.Views.Plugins;

/// <summary>Las muestras solo dibujan datos validados. Nunca se carga una imagen, fuente ni dirección del paquete.</summary>
internal static class CommunityPreviewVisual
{
    public static UIElement? Create(CommunitySample sample)
    {
        if (StyleColors.TryParse(sample.Color, out var ink))
        {
            Brush background = StyleColors.TryParse(sample.Background, out var paper)
                ? new SolidColorBrush(ColorHelper.FromArgb(paper.A, paper.R, paper.G, paper.B))
                : new SolidColorBrush(ink.R + ink.G + ink.B > 384 ? Colors.Black : Colors.White);
            return new Border
            {
                Background = background, Padding = new Thickness(10, 14, 10, 14), CornerRadius = new CornerRadius(6),
                Child = new TextBlock
                {
                    Text = "Una mirada al plano", TextAlignment = TextAlignment.Center, FontSize = 22, TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(ColorHelper.FromArgb(ink.A, ink.R, ink.G, ink.B)),
                },
            };
        }

        if (sample.Zones is null && sample.Peaks is null) return null;
        var canvas = new Canvas { Background = ThemeResources.Brush("PanelBrush"), Width = 320, Height = 90 };
        Brush accent = ThemeResources.Brush("AccentBrush");
        if (sample.Zones is { } zones)
        {
            double aspect = zones.AspectHeight > 0 ? (double)zones.AspectWidth / zones.AspectHeight : 16d / 9;
            canvas.Width = Math.Min(320, aspect * 126);
            canvas.Height = canvas.Width / aspect;
            foreach (SafeZone zone in zones.Zones)
            {
                var rect = new Rectangle
                {
                    Width = zone.Width * canvas.Width, Height = zone.Height * canvas.Height,
                    Stroke = accent, StrokeThickness = 1,
                    Fill = zone.Kind == SafeZoneKind.Interface ? ThemeResources.Brush("AccentSubtleBrush") : null,
                };
                Canvas.SetLeft(rect, zone.Left * canvas.Width);
                Canvas.SetTop(rect, zone.Top * canvas.Height);
                canvas.Children.Add(rect);
            }
        }
        else if (sample.Peaks is { } peaks)
        {
            double scaling = canvas.Height / Math.Max(0.001, peaks.Max());
            for (int i = 0; i < peaks.Length; i++)
            {
                var bar = new Rectangle { Width = 3, Height = Math.Max(1, peaks[i] * scaling), Fill = accent, RadiusX = 1, RadiusY = 1 };
                Canvas.SetLeft(bar, i * canvas.Width / peaks.Length);
                Canvas.SetTop(bar, (canvas.Height - bar.Height) / 2);
                canvas.Children.Add(bar);
            }
        }

        AutomationProperties.SetName(canvas, sample.Detail);
        return new Viewbox { Child = canvas, MaxHeight = 126, Stretch = Stretch.Uniform };
    }
}

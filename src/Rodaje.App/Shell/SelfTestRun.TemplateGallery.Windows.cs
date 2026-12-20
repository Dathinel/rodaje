using System.Diagnostics;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Rodaje.App.Views.Library;

namespace Rodaje.App.Shell;

internal static partial class SelfTestRun
{
    // RODAJE_MEDIR_PLANTILLAS=50. El perfil de prueba aporta los 50 archivos en complementos/propios.
    private static async Task TemplateGalleryAsync(MainWindow window)
    {
        LibraryView library = window.LibraryPane;
        if (library.FindName("TemplatesTab") is not RadioButton templates || library.FindName("MediaTab") is not RadioButton media
            || library.FindName("OwnElementsGrid") is not GridView grid)
        {
            throw new InvalidOperationException("Faltan controles de la biblioteca de plantillas.");
        }

        bool Visible(int index)
        {
            if (grid.ActualHeight <= 0 || grid.ContainerFromIndex(index) is not { } container)
            {
                return false;
            }

            var tile = XamlCast.As<FrameworkElement>(container);
            double y = tile.TransformToVisual(grid).TransformPoint(default).Y;
            return tile.ActualHeight > 0 && y < grid.ActualHeight - 1 && y + tile.ActualHeight > 1;
        }

        bool Ready() => library.OwnElements.Count == 50 && library.OwnElements.All(item => item.Preview is not null);

        // Abrir de verdad la categoría para componer y guardar las tiras. Cambiar de categoría
        // suelta los bitmaps, por lo que la medida incluye volver a leer las miniaturas del disco.
        templates.IsChecked = true;
        for (int i = 0; i < 900 && !Ready(); i++) await Task.Delay(50);
        if (!Ready())
        {
            throw new InvalidOperationException($"Se requieren 50 plantillas propias de títulos. Con miniatura: {library.OwnElements.Count(item => item.Preview is not null)}.");
        }

        for (int run = 0; run < 3; run++)
        {
            media.IsChecked = true;
            await Task.Delay(200);
            var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            double first = 0;
            double all = 0;
            var watch = Stopwatch.StartNew();
            void OnRendering(object? sender, object e)
            {
                if (library.OwnElements.Count != 50 || library.OwnElements[0].Preview is null || !Visible(0)) return;
                if (first == 0) first = watch.Elapsed.TotalMilliseconds;
                if (Ready())
                {
                    all = watch.Elapsed.TotalMilliseconds;
                    complete.TrySetResult();
                }
            }

            CompositionTarget.Rendering += OnRendering;
            try
            {
                templates.IsChecked = true;
                await complete.Task.WaitAsync(TimeSpan.FromSeconds(15));
            }
            finally
            {
                CompositionTarget.Rendering -= OnRendering;
            }

            Program.Metrics.Note(string.Create(CultureInfo.InvariantCulture,
                $"autoprueba: biblioteca, 50 plantillas en caché, primera visible {first:0.00} ms, 50 preparadas {all:0.00} ms"));
        }

        foreach (int index in new[] { 49, 0 })
        {
            grid.ScrollIntoView(library.OwnElements[index]);
            for (int i = 0; i < 100 && !Visible(index); i++) await Task.Delay(30);
            if (!Visible(index)) throw new InvalidOperationException($"No se llega a la ficha {index + 1}.");
            await CaptureAsync(window, index == 49 ? "plantillas-ultima" : "plantillas-primera");
        }

        media.IsChecked = true;
    }
}

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Rodaje.App.Views.Inspector;

namespace Rodaje.App.Diagnostics;

/// <summary>
/// Marca el primer cuadro de XAML (<c>primer_render</c>) y cuándo la interfaz ya atiende (<c>interfaz_usable</c>: la cola
/// del hilo de la interfaz quedó vacía después de ese cuadro), y avisa entonces para lo que se dejó para después.
/// </summary>
internal static partial class StartupTrace
{
    public static void Watch(Metrics metrics, Action whenUsable)
    {
        DispatcherQueue dispatcher = DispatcherQueue.GetForCurrentThread();
        EventHandler<object>? handler = null;
        handler = (_, _) =>
        {
            CompositionTarget.Rendering -= handler;
            metrics.Milestone("primer_render");
            _ = dispatcher.RunLater(DispatcherQueuePriority.Low, () =>
            {
                metrics.Milestone("interfaz_usable");
                whenUsable();
            });
        };
        CompositionTarget.Rendering += handler;
    }
}

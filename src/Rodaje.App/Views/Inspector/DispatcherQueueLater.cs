using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using Rodaje.App.Services;
using Rodaje.App.Services.Inspector;

namespace Rodaje.App.Views.Inspector;

/// <summary>
/// La cola de la vista para <see cref="UiDeferral"/>, con el registro de fallos de la app. Es el único sitio de la app que
/// llama a <c>DispatcherQueue.TryEnqueue</c> (lo vigila <c>DispatcherQueueCallsTests</c>): un delegado puesto en la cola sin
/// envolver que lanza cierra la app con 0xC000027B y sin pila.
/// </summary>
internal static class DispatcherQueueLater
{
    private static volatile bool s_windowClosed;

    /// <summary>
    /// La ventana se cerró: lo que ya estaba en la cola no se hace. Con el árbol de XAML desmontado, leer cualquier
    /// propiedad de un control lanza E_UNEXPECTED (0x8000FFFF; modo caos, semilla 12 de la ronda 1).
    /// </summary>
    public static void StopAfterWindowClosed() => s_windowClosed = true;

    /// <summary>Si la ventana ya se cerró (ver <see cref="StopAfterWindowClosed"/>).</summary>
    public static bool WindowClosed => s_windowClosed;

    /// <summary>
    /// Hace <paramref name="action"/> después del evento en curso (si la cola no la acepta, al cerrar, se descarta). Si lanza,
    /// deja informe (<c>CrashKind.DispatcherCallback</c>) y aviso en la ventana en vez de cerrar la app sin rastro.
    /// </summary>
    public static void RunAfterEvent(this DispatcherQueue queue, Action action)
    {
        ArgumentNullException.ThrowIfNull(queue);
        _ = UiDeferral.RunAfterEvent(TryEnqueue(queue), action, Program.OnDispatcherException);
    }

    /// <summary>
    /// El <c>SelectionChanged</c> de un desplegable que edita y refresca el panel: <see cref="ComboChoices.Choose{T}"/> con
    /// esta cola (anota en el evento; aplica y refresca después).
    /// </summary>
    public static void Choose<T>(this DispatcherQueue queue, ChoiceList<T> shown, int selectedIndex, bool updating, Func<T, Action?> note)
    {
        ArgumentNullException.ThrowIfNull(queue);
        _ = ComboChoices.Choose(shown, selectedIndex, updating, note, TryEnqueue(queue), Program.OnDispatcherException);
    }

    /// <summary>
    /// Repite <paramref name="refresh"/> después de que se cierre la lista de <paramref name="box"/> si un refresco no la tocó
    /// por estar abierta (<see cref="ClosedListRetry"/>).
    /// </summary>
    public static void RetryWhenClosed(this ComboBox box, ClosedListRetry retry, Action refresh)
    {
        ArgumentNullException.ThrowIfNull(box);
        ArgumentNullException.ThrowIfNull(retry);
        box.DropDownClosed += (_, _) => retry.Closed(TryEnqueue(box.DispatcherQueue), refresh, Program.OnDispatcherException);
    }

    private static Func<Action, bool> TryEnqueue(DispatcherQueue queue) => guarded => queue.TryEnqueue(() => RunIfOpen(guarded));

    private static void RunIfOpen(Action guarded)
    {
        if (!s_windowClosed)
        {
            guarded();
        }
    }

    /// <summary>
    /// <c>TryEnqueue</c> con el registro de fallos: pone <paramref name="action"/> en la cola y devuelve si la aceptó; si no, no
    /// la hace (ver <see cref="UiDeferral.TryRunLater"/>). Para lo que llega de otro hilo.
    /// </summary>
    public static bool RunLater(this DispatcherQueue queue, Action action) => RunLater(queue, DispatcherQueuePriority.Normal, action);

    /// <inheritdoc cref="RunLater(DispatcherQueue, Action)"/>
    public static bool RunLater(this DispatcherQueue queue, DispatcherQueuePriority priority, Action action)
    {
        ArgumentNullException.ThrowIfNull(queue);
        if (s_windowClosed)
        {
            return false; // RunIfOpen la descartaría: quien espera el resultado debe saber que no se hará.
        }

        return UiDeferral.TryRunLater(guarded => queue.TryEnqueue(priority, () => RunIfOpen(guarded)), action, Program.OnDispatcherException);
    }
}

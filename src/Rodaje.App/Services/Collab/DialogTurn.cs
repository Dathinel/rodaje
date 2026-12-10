namespace Rodaje.App.Services.Collab;

/// <summary>
/// El turno de un diálogo que llega solo (lo pide la sala, no un clic): la ventana enseña uno a la vez, así que espera a que
/// se cierre el que haya en vez de darse por contestado. Sin WinUI para poder probarlo; se llama desde el hilo de la interfaz.
/// </summary>
public static class DialogTurn
{
    /// <summary>
    /// Espera a que <paramref name="isBusy"/> diga que no hay otro diálogo y entonces corre <paramref name="run"/> (sin ceder
    /// el hilo entre la comprobación y la llamada: nadie se cuela). Lanza <see cref="TimeoutException"/> si pasa
    /// <paramref name="limit"/> esperando (<see cref="Timeout.InfiniteTimeSpan"/>: sin tope) y
    /// <see cref="OperationCanceledException"/> si se cancela la espera.
    /// </summary>
    public static async Task<T> WhenFree<T>(Func<bool> isBusy, Func<Task<T>> run, TimeSpan poll, TimeSpan limit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(isBusy);
        ArgumentNullException.ThrowIfNull(run);
        long start = Environment.TickCount64;
        while (isBusy())
        {
            if (limit != Timeout.InfiniteTimeSpan && Environment.TickCount64 - start >= limit.TotalMilliseconds)
            {
                throw new TimeoutException();
            }

            // Sin ConfigureAwait(false): la vuelta tiene que ser al hilo de la interfaz, que es donde se abre el diálogo.
            await Task.Delay(poll, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return await run();
    }
}

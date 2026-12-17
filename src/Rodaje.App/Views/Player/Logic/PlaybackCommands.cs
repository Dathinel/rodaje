using System.Collections.Concurrent;

namespace Rodaje.App.Views.Player;

/// <summary>
/// La ventana puede encargar otra secuencia mientras el hilo de render consume órdenes.
/// El transporte sigue a su secuencia y los ajustes globales sobreviven a un cambio de proyecto.
/// Solo el hilo de render extrae órdenes y acepta la carga, que puede agrupar varias solicitudes.
/// </summary>
internal sealed class PlaybackCommands<T> where T : struct
{
    private readonly record struct Entry(long Load, T Value);

    private readonly ConcurrentQueue<Entry> _queue = new();
    private long _requested;
    private long _active;
    private Entry? _waiting;

    // Ambos cambios de generación se hacen bajo el mismo candado que el proyecto pendiente.
    public void RequestLoad() => Interlocked.Increment(ref _requested);

    public void AcceptLoad() => _active = Volatile.Read(ref _requested);

    public void Enqueue(T command, bool global = false) =>
        _queue.Enqueue(new Entry(global ? -1 : Volatile.Read(ref _requested), command));

    public bool TryDequeue(out T command)
    {
        while (true)
        {
            Entry entry;
            if (_waiting is { } pending) entry = pending;
            else if (!_queue.TryDequeue(out entry)) break;

            if (entry.Load > _active)
            {
                // Entró después de recoger las cargas de este cuadro. Conserva el orden.
                _waiting = entry;
                break;
            }

            _waiting = null;
            if (entry.Load >= 0 && entry.Load != _active) continue;
            command = entry.Value;
            return true;
        }

        command = default;
        return false;
    }
}

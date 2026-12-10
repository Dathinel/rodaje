namespace Rodaje.App.Services.Collab;

public sealed partial class CollabHost
{
    /// <summary>
    /// El invitado está entrando (recibir el proyecto, «Busca tus archivos», abrir la copia): si la sala termina, lo dice
    /// ese flujo y no el aviso de <see cref="ShowEndedAsync"/>. Se toca desde el hilo de la interfaz.
    /// </summary>
    public bool Joining { get; set; }

    /// <summary>
    /// «La sala terminó»: espera a que no haya otro diálogo abierto, enseña el motivo con <paramref name="show"/> y, al
    /// cerrarlo, deja la sala cerrada (así «Invitar» y «Unirse» vuelven a estar disponibles). Si mientras esperaba alguien
    /// ya cerró el aviso por otro camino, no enseña nada. Se llama desde el hilo de la interfaz.
    /// </summary>
    public Task ShowEndedAsync(Func<bool> dialogOpen, Func<string, Task> show, TimeSpan poll)
    {
        ArgumentNullException.ThrowIfNull(dialogOpen);
        ArgumentNullException.ThrowIfNull(show);
        // Quien está entrando cuenta como diálogo abierto aunque esté entre dos de los suyos: avisa él y deja la sala cerrada.
        return DialogTurn.WhenFree(() => Joining || dialogOpen(), ShowAndLeaveAsync, poll, Timeout.InfiniteTimeSpan);

        async Task<bool> ShowAndLeaveAsync()
        {
            if (Room.State is not { Phase: RoomPhase.Ended, Problem: { } problem })
            {
                return false;
            }

            await show(problem);
            if (Room.State.Phase == RoomPhase.Ended)
            {
                await Room.LeaveAsync();
            }

            return true;
        }
    }
}

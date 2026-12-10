namespace Rodaje.App.Services.Collab;

public sealed partial class CollabHost
{
    /// <summary>
    /// «La sala terminó»: espera a que no haya otro diálogo abierto, enseña el motivo con <paramref name="show"/> y, al
    /// cerrarlo, deja la sala cerrada (así «Invitar» y «Unirse» vuelven a estar disponibles). Si mientras esperaba alguien
    /// ya cerró el aviso por otro camino, no enseña nada. Se llama desde el hilo de la interfaz.
    /// </summary>
    public Task ShowEndedAsync(Func<bool> dialogOpen, Func<string, Task> show, TimeSpan poll)
    {
        ArgumentNullException.ThrowIfNull(show);
        return DialogTurn.WhenFree(dialogOpen, ShowAndLeaveAsync, poll, Timeout.InfiniteTimeSpan);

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

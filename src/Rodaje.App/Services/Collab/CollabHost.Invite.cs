using Dathinel.Sala;

namespace Rodaje.App.Services.Collab;

public sealed partial class CollabHost
{
    private Task _cancelledInviteLeave = Task.CompletedTask;

    /// <summary>
    /// «Crear invitación»: abre la sala del proyecto si no lo estaba, empieza la edición compartida y crea la invitación.
    /// Si se cancela (la persona cerró el diálogo mientras se abría), la sala que abrió esta llamada se cierra: no queda una
    /// sala hospedada ni una invitación que nadie llegó a ver. Se llama desde el hilo de la interfaz.
    /// </summary>
    /// <param name="projectFile">El archivo del proyecto abierto; <c>null</c> si aún no se guardó.</param>
    public async Task<CollabInvitation> InviteAsync(string? projectFile, string alias, Rol defaultRole, TimeSpan validity, bool oneUse, CancellationToken cancellationToken = default)
    {
        DefaultRole = defaultRole;
        // Reabrir «Invitar» mientras la cancelación anterior aún cierra su sala: se espera, en vez de tomarla por abierta.
        await _cancelledInviteLeave;
        bool opened = false;
        try
        {
            if (!Room.State.InRoom)
            {
                if (projectFile is null)
                {
                    throw new CollabException("Guarda el proyecto antes de invitar.");
                }

                // Sin ConfigureAwait(false): StartEditing toca la sesión y va en el hilo de la interfaz.
                await Room.HostAsync(alias, RoomFolderFor(projectFile), cancellationToken);
                opened = true;
                Alias = alias;
                cancellationToken.ThrowIfCancellationRequested();
                if (!StartEditing(null))
                {
                    // Prácticamente imposible en el anfitrión (nadie entró todavía), pero se trata igual que en el invitado.
                    bool over = Room.State.Phase is RoomPhase.Closed or RoomPhase.Ended;
                    await Room.LeaveAsync();
                    throw new CollabException(over
                        ? "La sala se cerró antes de crear la invitación. Vuelve a intentarlo."
                        : "Se perdieron cambios de la sala al empezar la edición. Vuelve a intentarlo.");
                }
            }

            CollabInvitation invitation = await Room.CreateInviteAsync(validity, oneUse, cancellationToken);
            if (cancellationToken.IsCancellationRequested && !opened)
            {
                // Ya estaba en la sala («Crear otra invitación»): la invitación que nadie vio no puede quedar válida.
                // (Si la abrió esta llamada, el cierre de abajo ya anula todas.)
                await Room.RevokeInviteAsync(invitation, CancellationToken.None);
            }

            cancellationToken.ThrowIfCancellationRequested();
            return invitation;
        }
        catch (OperationCanceledException) when (opened)
        {
            _cancelledInviteLeave = Room.LeaveAsync();
            await _cancelledInviteLeave;
            throw;
        }
    }
}

using Dathinel.Sala;

namespace Rodaje.App.Services.Collab;

public sealed partial class CollabHost
{
    /// <summary>
    /// «Crear invitación»: abre la sala del proyecto si no lo estaba, empieza la edición compartida y crea la invitación.
    /// Si se cancela (la persona cerró el diálogo mientras se abría), la sala que abrió esta llamada se cierra: no queda una
    /// sala hospedada ni una invitación que nadie llegó a ver. Se llama desde el hilo de la interfaz.
    /// </summary>
    /// <param name="projectFile">El archivo del proyecto abierto; <c>null</c> si aún no se guardó.</param>
    public async Task<CollabInvitation> InviteAsync(string? projectFile, string alias, Rol defaultRole, TimeSpan validity, bool oneUse, CancellationToken cancellationToken = default)
    {
        DefaultRole = defaultRole;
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
                    await Room.LeaveAsync();
                    throw new CollabException("Se perdieron cambios de la sala al empezar la edición. Vuelve a intentarlo.");
                }
            }

            CollabInvitation invitation = await Room.CreateInviteAsync(validity, oneUse, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return invitation;
        }
        catch (OperationCanceledException) when (opened)
        {
            await Room.LeaveAsync();
            throw;
        }
    }
}

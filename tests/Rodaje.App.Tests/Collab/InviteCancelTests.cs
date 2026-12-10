using Dathinel.Sala;
using Rodaje.App.Services.Collab;

namespace Rodaje.App.Tests.Collab;

/// <summary>«Cancelar» (o Esc) mientras se crea la invitación: no queda una sala abierta ni una invitación que nadie vio.</summary>
public sealed class InviteCancelTests
{
    private static CollabHost Host() =>
        new(CollabHarness.TempFolder(), a => a(), "1.0.4", CollabHarness.RedPath, red: () => Red.SinRele);

    private static string ProjectFile() => Path.Combine(CollabHarness.TempFolder(), "Boda.rodaje");

    [SalaFact]
    public async Task Crear_la_invitacion_abre_la_sala_del_proyecto()
    {
        using CollabHost host = Host();
        await using RoomService room = host.Room;
        string file = ProjectFile();

        CollabInvitation invitation = await host.InviteAsync(file, "Ana", Rol.Mirar, TimeSpan.FromHours(1), oneUse: true);

        Assert.StartsWith("rodaje", invitation.Link, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(RoomPhase.Hosting, room.State.Phase);
        Assert.Equal(CollabHost.RoomFolderFor(file), room.RoomFolder);
        Assert.Equal(Rol.Mirar, host.DefaultRole);
        Assert.Equal("Ana", host.Alias);
    }

    [SalaFact]
    public async Task Cancelar_mientras_se_abre_la_sala_no_deja_sala_abierta()
    {
        using CollabHost host = Host();
        await using RoomService room = host.Room;
        using CancellationTokenSource cancel = new();
        // «Cancelar» justo cuando sale «Abriendo la sala…».
        room.StateChanged += state =>
        {
            if (state.Phase == RoomPhase.Starting)
            {
                cancel.Cancel();
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            host.InviteAsync(ProjectFile(), "Ana", Rol.Editar, TimeSpan.FromHours(1), oneUse: true, cancel.Token).WaitAsync(TimeSpan.FromSeconds(60)));

        Assert.Equal(RoomPhase.Closed, room.State.Phase);
        Assert.Null(host.Engine);
    }

    [SalaFact]
    public async Task Cancelar_con_la_sala_recien_abierta_la_cierra()
    {
        using CollabHost host = Host();
        await using RoomService room = host.Room;
        using CancellationTokenSource cancel = new();
        // «Cancelar» cuando la sala ya abrió y falta la invitación.
        room.StateChanged += state =>
        {
            if (state.Phase == RoomPhase.Hosting)
            {
                cancel.Cancel();
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            host.InviteAsync(ProjectFile(), "Ana", Rol.Editar, TimeSpan.FromHours(1), oneUse: true, cancel.Token).WaitAsync(TimeSpan.FromSeconds(60)));

        Assert.Equal(RoomPhase.Closed, room.State.Phase);
        Assert.Null(host.Engine);
    }

    [Fact]
    public async Task Sin_proyecto_guardado_no_se_abre_nada()
    {
        using CollabHost host = new(CollabHarness.TempFolder(), a => a(), "1.0.4", redPath: "no-hace-falta");

        CollabException error = await Assert.ThrowsAsync<CollabException>(() => host.InviteAsync(null, "Ana", Rol.Editar, TimeSpan.FromHours(1), oneUse: true));

        Assert.Contains("Guarda el proyecto", error.Message);
        Assert.Equal(RoomPhase.Closed, host.Room.State.Phase);
    }
}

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

    [SalaFact]
    public async Task Volver_a_invitar_mientras_la_cancelacion_cierra_la_sala_espera_y_abre_otra()
    {
        using CollabHost host = Host();
        await using RoomService room = host.Room;
        using CancellationTokenSource cancel = new();
        room.StateChanged += state =>
        {
            if (state.Phase == RoomPhase.Hosting)
            {
                cancel.Cancel();
            }
        };
        Task<CollabInvitation> cancelled = host.InviteAsync(ProjectFile(), "Ana", Rol.Editar, TimeSpan.FromHours(1), oneUse: true, cancel.Token);
        await CollabHarness.Until(() => cancel.IsCancellationRequested, "la cancelación");
        // El cierre avisa a la sala antes de soltarla (300 ms como poco): la fase sigue en «hospedando» y ya no hay sala.
        await Task.Delay(100);

        CollabInvitation invitation = await host.InviteAsync(ProjectFile(), "Ana", Rol.Editar, TimeSpan.FromHours(1), oneUse: true).WaitAsync(TimeSpan.FromSeconds(60));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        Assert.StartsWith("rodaje", invitation.Link, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(RoomPhase.Hosting, room.State.Phase);
    }

    [SalaFact]
    public async Task La_invitacion_que_nadie_vio_se_anula_sola_y_las_demas_siguen_valiendo()
    {
        // «Crear otra invitación» cancelada cuando el billete ya salió: InviteAsync anula solo ese.
        await using RoomService host = new(CollabHarness.Env(), new RecordingHandler());
        await host.HostAsync("Ana", CollabHarness.TempFolder());
        CollabInvitation shared = await host.CreateInviteAsync(TimeSpan.FromMinutes(10), oneUse: false);
        CollabInvitation unseen = await host.CreateInviteAsync(TimeSpan.FromMinutes(10), oneUse: false);

        await host.RevokeInviteAsync(unseen);

        await using (RoomService late = new(CollabHarness.Env(), new RecordingHandler()))
        {
            CollabException error = await Assert.ThrowsAsync<CollabException>(() =>
                late.JoinAsync(unseen.Link, "Eva", CollabHarness.TempFolder()).WaitAsync(TimeSpan.FromSeconds(30)));
            Assert.Contains("ya no sirve", error.Message);
        }

        await using RoomService guest = new(CollabHarness.Env(), new RecordingHandler());
        Task joining = guest.JoinAsync(shared.Link, "Luis", CollabHarness.TempFolder());
        await CollabHarness.Until(() => host.State.Requests.Count == 1, "la solicitud de Luis con la otra invitación");
        await host.ApproveAsync(host.State.Requests[0].Key, Rol.Editar);
        await joining.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task Sin_proyecto_guardado_no_se_abre_nada()
    {
        using CollabHost host = new(CollabHarness.TempFolder(), a => a(), "1.0.4", redPath: "no-hace-falta");

        CollabException error = await Assert.ThrowsAsync<CollabException>(() => host.InviteAsync(null, "Ana", Rol.Editar, TimeSpan.FromHours(1), oneUse: true));

        Assert.Contains("Guarda el proyecto", error.Message);
        Assert.Equal(RoomPhase.Closed, host.Room.State.Phase);
    }
    [SalaFact]
    public async Task Fallar_al_crear_la_primera_invitacion_cierra_la_sala()
    {
        using CollabHost host = Host();
        await using RoomService room = host.Room;
        await Assert.ThrowsAsync<CollabException>(() => host.InviteAsync(ProjectFile(), "Ana", Rol.Editar,
            TimeSpan.FromSeconds(-1), oneUse: true));
        Assert.Equal(RoomPhase.Closed, room.State.Phase);
        Assert.Null(host.Engine);
    }

    [SalaFact]
    public async Task Fallar_al_crear_otra_invitacion_conserva_la_sala()
    {
        using CollabHost host = Host();
        await using RoomService room = host.Room;
        await host.InviteAsync(ProjectFile(), "Ana", Rol.Editar, TimeSpan.FromHours(1), oneUse: true);
        await Assert.ThrowsAsync<CollabException>(() => host.InviteAsync(ProjectFile(), "Ana", Rol.Editar,
            TimeSpan.FromSeconds(-1), oneUse: true));
        Assert.Equal(RoomPhase.Hosting, room.State.Phase);
    }
}

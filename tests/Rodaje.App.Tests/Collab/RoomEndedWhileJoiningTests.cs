using Rodaje.App.Services;
using Rodaje.App.Services.Collab;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Collab;
using Rodaje.Core.Model;
using Rodaje.Core.Tests.Model;

namespace Rodaje.App.Tests.Collab;

/// <summary>La sala termina mientras el invitado todavía está entrando («Entrando en la sala», «Busca tus archivos»).</summary>
public sealed class RoomEndedWhileJoiningTests
{
    private static (CollabHost Host, EditorSession Session) Bound()
    {
        var session = new EditorSession(new FakePlayback(), new FakeProber(), new FakeDialogs(), new SequentialIdGenerator());
        var host = new CollabHost(CollabHarness.TempFolder(), a => a(), "1.0.4", redPath: "no-hace-falta");
        host.BindSession(session);
        return (host, session);
    }

    [Fact]
    public async Task En_una_sala_terminada_no_empieza_la_edicion_compartida()
    {
        (CollabHost host, EditorSession session) = Bound();
        using CollabHost h = host;
        await host.Room.EndWithAsync("Te sacaron de la sala.");
        Assert.Equal(RoomPhase.Ended, host.Room.State.Phase);

        var received = new ReceivedProject(ModelSamples.ValidProject(), new ElementVersions(), "Boda", 0, []);
        // false: «edición empezada» no puede querer decir «no se hizo nada».
        Assert.False(host.StartEditing(received));

        Assert.Null(host.Engine);
        Assert.Null(session.CollabHistory);
        Assert.Null(session.BeforeProjectReplaced);
    }

    [Fact]
    public async Task Quien_entraba_en_una_sala_que_termino_la_deja_cerrada_y_sabe_el_motivo()
    {
        (CollabHost host, _) = Bound();
        using CollabHost h = host;
        await host.Room.EndWithAsync("Te sacaron de la sala.");

        Assert.Equal("Te sacaron de la sala.", await host.LeaveIfOverAsync());

        Assert.Equal(RoomPhase.Closed, host.Room.State.Phase);
        Assert.Null(host.Engine);
    }

    [SalaFact]
    public async Task En_una_sala_viva_no_hay_nada_que_dejar()
    {
        using var collab = new CollabHost(CollabHarness.TempFolder(), a => a(), "1.0.4", CollabHarness.RedPath, red: () => Dathinel.Sala.Red.SinRele);
        await collab.Room.HostAsync("Ana", CollabHarness.TempFolder());
        await using RoomService room = collab.Room;

        Assert.Null(await collab.LeaveIfOverAsync());
        Assert.Equal(RoomPhase.Hosting, collab.Room.State.Phase);
    }

    [SalaFact]
    public async Task Esperar_el_proyecto_termina_en_cuanto_la_sala_termina()
    {
        (RoomService host, RoomService guest, _, _) = await CollabHarness.RoomAsync();
        await using RoomService h = host;
        await using RoomService g = guest;

        // Nadie reparte el proyecto: sin el arreglo, la espera duraba los 60 s de AnswerTimeout.
        Task<ReceivedProject> receiving = ProjectShareGuest.ReceiveAsync(guest, guest.RoomFolder);
        await Task.Delay(300);
        await host.KickAsync(guest.State.MyKey);

        CollabException error = await Assert.ThrowsAsync<CollabException>(() => receiving.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(RoomPhase.Ended, guest.State.Phase);
        Assert.Equal(guest.State.Problem, error.Message);
        Assert.DoesNotContain("a tiempo", error.Message);
    }
}

using Rodaje.App.Services.Collab;

namespace Rodaje.App.Tests.Collab;

/// <summary>«La sala terminó» con otro diálogo abierto: espera su turno y, tras «Entendido», la sala queda cerrada.</summary>
public sealed class RoomEndedNoticeTests
{
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(10);

    private static CollabHost Host() => new(CollabHarness.TempFolder(), a => a(), "1.0.4", redPath: "no-hace-falta");

    [Fact]
    public async Task Con_otro_dialogo_abierto_el_aviso_espera_y_al_cerrarlo_la_sala_queda_cerrada()
    {
        using CollabHost host = Host();
        await host.Room.EndWithAsync("Te sacaron de la sala.");
        bool otherDialog = true;
        List<string> shown = [];

        Task showing = host.ShowEndedAsync(() => Volatile.Read(ref otherDialog), text => { shown.Add(text); return Task.CompletedTask; }, Poll);
        await Task.Delay(80);
        Assert.Empty(shown);
        Assert.Equal(RoomPhase.Ended, host.Room.State.Phase);

        Volatile.Write(ref otherDialog, false);
        await showing.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(["Te sacaron de la sala."], shown);
        // Closed: «Invitar a otras personas…» y «Unirse a una sala…» vuelven a estar disponibles.
        Assert.Equal(RoomPhase.Closed, host.Room.State.Phase);
    }

    [Fact]
    public async Task La_sala_sigue_terminada_mientras_el_aviso_esta_en_pantalla()
    {
        using CollabHost host = Host();
        await host.Room.EndWithAsync("Quien hospeda la sala la cerró.");
        TaskCompletionSource understood = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task showing = host.ShowEndedAsync(() => false, _ => understood.Task, Poll);
        Assert.Equal(RoomPhase.Ended, host.Room.State.Phase);

        understood.SetResult();
        await showing.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(RoomPhase.Closed, host.Room.State.Phase);
    }

    [Fact]
    public async Task Mientras_el_invitado_esta_entrando_el_aviso_lo_da_su_flujo_y_no_sale_dos_veces()
    {
        using CollabHost host = Host();
        host.Joining = true;
        await host.Room.EndWithAsync("Te sacaron de la sala.");
        int shown = 0;

        // Ningún diálogo abierto (el flujo está entre «Busca tus archivos» y abrir la copia): antes el aviso salía ya.
        Task showing = host.ShowEndedAsync(() => false, _ => { shown++; return Task.CompletedTask; }, Poll);
        await Task.Delay(80);
        Assert.Equal(0, shown);
        Assert.Equal(RoomPhase.Ended, host.Room.State.Phase);

        // El flujo se entera, avisa él y deja la sala cerrada.
        Assert.Equal("Te sacaron de la sala.", await host.LeaveIfOverAsync());
        host.Joining = false;
        await showing.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(0, shown);
        Assert.Equal(RoomPhase.Closed, host.Room.State.Phase);
    }

    [Fact]
    public async Task Si_el_aviso_ya_se_cerro_por_otro_camino_no_sale_otra_vez()
    {
        using CollabHost host = Host();
        await host.Room.EndWithAsync("Te sacaron de la sala.");
        bool otherDialog = true;
        int shown = 0;

        Task showing = host.ShowEndedAsync(() => Volatile.Read(ref otherDialog), _ => { shown++; return Task.CompletedTask; }, Poll);
        await host.Room.LeaveAsync();
        Volatile.Write(ref otherDialog, false);
        await showing.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(0, shown);
    }
}

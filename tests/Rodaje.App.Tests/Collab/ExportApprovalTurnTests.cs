using Rodaje.App.Services.Collab;
using Rodaje.App.Views.Export;
using Rodaje.Core.Tests.Model;
using Rodaje.Export;

namespace Rodaje.App.Tests.Collab;

/// <summary>La pregunta de «Exportar en el anfitrión» espera su turno si quien hospeda tiene otro diálogo abierto.</summary>
public sealed class ExportApprovalTurnTests
{
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(10);

    private static Task<ConfirmedExportProject> Confirmed(CancellationToken _) =>
        Task.FromResult(new ConfirmedExportProject(ModelSamples.ValidProject(), null));

    private static Task<string> AskAsync(RoomService guest, string name, CancellationToken cancellationToken = default) =>
        ExportShareGuest.RequestAsync(guest, "s1", name, ExportPresets.YouTube1080p.Settings, null, null, cancellationToken);

    [Fact]
    public async Task La_pregunta_solo_sale_cuando_se_cierra_el_dialogo_que_habia()
    {
        int looks = 0;
        int looksWhenAsked = -1;
        bool answer = await DialogTurn.WhenFree(
            () => ++looks <= 2,
            () =>
            {
                looksWhenAsked = looks;
                return Task.FromResult(true);
            },
            Poll, Timeout.InfiniteTimeSpan);

        Assert.True(answer);
        Assert.Equal(3, looksWhenAsked);
    }

    [Fact]
    public async Task Sin_otro_dialogo_la_pregunta_sale_en_el_acto()
    {
        bool asked = false;
        Task<int> turn = DialogTurn.WhenFree(() => false, () => { asked = true; return Task.FromResult(7); }, Poll, TimeSpan.Zero);

        Assert.True(asked);
        Assert.Equal(7, await turn);
    }

    [Fact]
    public async Task La_espera_del_turno_termina_si_se_retira_el_pedido()
    {
        using CancellationTokenSource withdrawn = new();
        bool asked = false;
        Task<bool> turn = DialogTurn.WhenFree(() => true, () => { asked = true; return Task.FromResult(true); }, Poll, Timeout.InfiniteTimeSpan, withdrawn.Token);
        await Task.Delay(50);
        Assert.False(turn.IsCompleted);

        withdrawn.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => turn.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.False(asked);
    }

    [Fact]
    public async Task La_espera_del_turno_tiene_tope()
    {
        bool asked = false;
        await Assert.ThrowsAsync<TimeoutException>(() =>
            DialogTurn.WhenFree(() => true, () => { asked = true; return Task.FromResult(true); }, Poll, TimeSpan.FromMilliseconds(60)).WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.False(asked);
    }

    [SalaFact]
    public async Task Un_pedido_que_llega_con_otro_dialogo_abierto_se_acepta_al_cerrarlo()
    {
        (RoomService host, RoomService guest, _, _) = await CollabHarness.RoomAsync();
        await using RoomService h = host;
        await using RoomService g = guest;
        using ExportJobList jobs = new(new SimulatedExportRunner(), null);
        bool otherDialog = true;
        int waits = 0;
        using ExportShareHost share = new(host, jobs, Confirmed, host.RoomFolder)
        {
            Approve = ask => DialogTurn.WhenFree(
                () => { Interlocked.Increment(ref waits); return Volatile.Read(ref otherDialog); },
                () => Task.FromResult(true), Poll, Timeout.InfiniteTimeSpan, ask.Withdrawn),
        };

        Task<string> asking = AskAsync(guest, "Boda.mp4");
        await CollabHarness.Until(() => Volatile.Read(ref waits) >= 3, "el pedido esperando su turno");
        Assert.False(asking.IsCompleted);
        Volatile.Write(ref otherDialog, false);

        Assert.Equal("Boda.mp4", await asking.WaitAsync(TimeSpan.FromSeconds(60)));
    }

    [SalaFact]
    public async Task Si_la_pregunta_no_llega_a_verse_el_invitado_no_oye_que_no_aceptaron()
    {
        (RoomService host, RoomService guest, _, _) = await CollabHarness.RoomAsync();
        await using RoomService h = host;
        await using RoomService g = guest;
        using ExportJobList jobs = new(new SimulatedExportRunner(), null);
        using ExportShareHost share = new(host, jobs, Confirmed, host.RoomFolder)
        {
            Approve = ask => DialogTurn.WhenFree(() => true, () => Task.FromResult(true), Poll, TimeSpan.FromMilliseconds(200), ask.Withdrawn),
        };

        CollabException error = await Assert.ThrowsAsync<CollabException>(() => AskAsync(guest, "Boda.mp4").WaitAsync(TimeSpan.FromSeconds(60)));

        Assert.Contains("no llegó a ver tu pedido", error.Message);
        Assert.DoesNotContain("no aceptó", error.Message);
    }

    [SalaFact]
    public async Task Si_el_servicio_se_cierra_esperando_el_turno_el_invitado_no_oye_que_habia_otra_ventana()
    {
        (RoomService host, RoomService guest, _, _) = await CollabHarness.RoomAsync();
        await using RoomService h = host;
        await using RoomService g = guest;
        using ExportJobList jobs = new(new SimulatedExportRunner(), null);
        int waits = 0;
        ExportShareHost share = new(host, jobs, Confirmed, host.RoomFolder)
        {
            Approve = ask => DialogTurn.WhenFree(() => { Interlocked.Increment(ref waits); return true; }, () => Task.FromResult(true), Poll, Timeout.InfiniteTimeSpan, ask.Withdrawn),
        };

        Task<string> asking = AskAsync(guest, "Boda.mp4");
        await CollabHarness.Until(() => Volatile.Read(ref waits) >= 3, "el pedido esperando su turno");
        share.Dispose();

        // El servicio cerrado ya no contesta nada (su token corta también el envío): el «sin-respuesta» no sale.
        await Assert.ThrowsAsync<TimeoutException>(() => asking.WaitAsync(TimeSpan.FromSeconds(1)));
    }

    [SalaFact]
    public async Task Cancelar_con_la_pregunta_en_pantalla_la_retira()
    {
        (RoomService host, RoomService guest, _, _) = await CollabHarness.RoomAsync();
        await using RoomService h = host;
        await using RoomService g = guest;
        using ExportJobList jobs = new(new SimulatedExportRunner(), null);
        TaskCompletionSource onScreen = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ExportShareHost share = new(host, jobs, Confirmed, host.RoomFolder)
        {
            // La pregunta ya está en pantalla y nadie la contesta: solo la cierra que se retire el pedido.
            Approve = ask =>
            {
                ask.Withdrawn.Register(() => answer.TrySetResult(false));
                onScreen.TrySetResult();
                return answer.Task;
            },
        };

        using CancellationTokenSource cancel = new();
        Task<string> asking = AskAsync(guest, "Boda.mp4", cancel.Token);
        await onScreen.Task.WaitAsync(TimeSpan.FromSeconds(60));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking);

        Assert.False(await answer.Task.WaitAsync(TimeSpan.FromSeconds(20)));
    }

    [SalaFact]
    public async Task Cancelar_el_pedido_mientras_espera_su_turno_lo_retira_en_el_anfitrion()
    {
        (RoomService host, RoomService guest, _, _) = await CollabHarness.RoomAsync();
        await using RoomService h = host;
        await using RoomService g = guest;
        using ExportJobList jobs = new(new SimulatedExportRunner(), null);
        bool otherDialog = true;
        int waiting = 0, left = 0, asked = 0;
        using ExportShareHost share = new(host, jobs, Confirmed, host.RoomFolder)
        {
            Approve = async ask =>
            {
                Interlocked.Increment(ref waiting);
                try
                {
                    return await DialogTurn.WhenFree(() => Volatile.Read(ref otherDialog),
                        () => { Interlocked.Increment(ref asked); return Task.FromResult(true); }, Poll, Timeout.InfiniteTimeSpan, ask.Withdrawn);
                }
                finally
                {
                    Interlocked.Increment(ref left);
                }
            },
        };

        using CancellationTokenSource cancel = new();
        Task<string> first = AskAsync(guest, "Uno.mp4", cancel.Token);
        await CollabHarness.Until(() => Volatile.Read(ref waiting) == 1, "el pedido esperando su turno");
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);

        // La espera del turno se corta sola: la pregunta de un pedido retirado nunca llega a salir.
        await CollabHarness.Until(() => Volatile.Read(ref left) == 1, "que el anfitrión deje de esperar el turno");
        Assert.Equal(0, Volatile.Read(ref asked));
        Volatile.Write(ref otherDialog, false);
        // El pedido retirado deja sitio a otro (el anfitrión lo suelta un instante después de dejar de esperar).
        string? file = null;
        for (int attempt = 0; file is null && attempt < 50; attempt++)
        {
            try
            {
                file = await AskAsync(guest, "Dos.mp4").WaitAsync(TimeSpan.FromSeconds(60));
            }
            catch (CollabException ex) when (ex.Message.Contains("Ya tienes", StringComparison.Ordinal))
            {
                await Task.Delay(100);
            }
        }

        Assert.Equal("Dos.mp4", file);
    }
}

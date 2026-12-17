using System.Collections.Concurrent;
using System.Text.Json;
using Dathinel.Sala;
using Rodaje.App.Services.Collab;
using Rodaje.Core.Collab;
using Rodaje.Core.Model;
using Rodaje.Core.Tests.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.Collab;

public sealed class CollabContinuityTests
{
    private static Marker Mark(string id) => new() { Id = id, Name = id, Time = Time.FromSeconds(1) };

    private static Patch AddMark(Project project, string author)
    {
        Project changed = project.Clone();
        changed.Sequences[0].Markers.Add(Mark("pendiente"));
        return PatchDiff.Create(SharedState.Capture(project), SharedState.Capture(changed), new ElementVersions(),
            new PatchHeader(Guid.NewGuid().ToString("N"), 0, author, "Marcar"))!;
    }

    [Fact]
    public async Task Al_salir_de_la_sala_no_se_aplica_lo_que_se_quedo_en_la_cola_de_la_interfaz()
    {
        await using Replica guest = new();
        guest.Attach(ModelSamples.ValidProject());
        await guest.Ui.Post(() => guest.Engine.StartAsHost());
        await guest.Ui.Post(() => { });
        Patch change = AddMark(guest.Live, "ana");
        using JsonDocument doc = JsonDocument.Parse(PatchWire.ToJson(change));
        await guest.Ui.Post(() =>
        {
            guest.Engine.Apply(new Ordenado(0, 1, Guid.NewGuid(), "ana", doc.RootElement.Clone()));
            Assert.Equal(1, guest.Engine.CaptureForGuest().Seq);
            guest.Engine.Dispose();
            guest.Live.Sequences[0].Name = "A solas";
        });
        await guest.Ui.Post(() => { });
        Assert.DoesNotContain(guest.Live.Sequences[0].Markers, m => m.Id == "pendiente");
        Assert.Equal("A solas", guest.Live.Sequences[0].Name);
        Assert.Equal(0, guest.Refreshes);
    }

    [SalaFact]
    public async Task Al_recuperarse_el_disco_salen_en_orden_los_cambios_guardados_sin_tener_que_reconectar()
    {
        (Replica host, Replica guest) = await CollabEngineTests.StartAsync();
        await using Replica h = host;
        await using Replica g = guest;
        await guest.Ui.Post(() => { });
        CollabJournal journal = new(guest.Room.RoomFolder);
        TaskCompletionSource start = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentQueue<int> waits = new();
        guest.Engine.WaitForJournalRetry = async (wait, token) =>
        {
            waits.Enqueue(wait);
            await start.Task.WaitAsync(token);
            if (waits.Count > 7) await Task.Delay(wait, token);
        };
        guest.Engine.SaveJournal = state => waits.Count >= 7 && journal.Save(state);
        await guest.Edit(p => p.Sequences[0].Name = "Primer paso", "Uno");
        await guest.Edit(p => p.Sequences[0].Name = "Segundo paso", "Dos");
        Assert.Equal(0, guest.Engine.SendAttempts);
        await guest.Ui.Post(() => { });
        Assert.Single(guest.Notices, n => n.Contains("registro", StringComparison.Ordinal));
        start.TrySetResult();
        await CollabHarness.Until(() => guest.Engine.UndoDescription == "Dos" && guest.Engine.CanUndo, "los dos pasos confirmados");
        Assert.Equal([250, 500, 1000, 2000, 4000, 8000, 8000], waits);
        Assert.Equal(2, guest.Engine.SendAttempts);
        Assert.Equal(2, host.Engine.CaptureForGuest().Seq);
        Assert.Equal("Segundo paso", guest.Live.Sequences[0].Name);
        await CollabHarness.Until(() => host.HashOnUi() == guest.HashOnUi(), "convergencia tras recuperar el disco");
        Assert.Empty(guest.Engine.Unsettled.Items);
        Assert.Empty(journal.Load(() => Assert.Fail("registro legible"))!.Entries);
        Assert.Empty(guest.Desyncs);
    }

    [SalaFact]
    public async Task Solo_se_escribe_el_registro_al_encolar_y_al_confirmar_el_cambio()
    {
        (Replica host, Replica guest) = await CollabEngineTests.StartAsync();
        await using Replica h = host;
        await using Replica g = guest;
        await guest.Ui.Post(() => { });
        ConcurrentQueue<JournalState> writes = new();
        guest.Engine.SaveJournal = state => { writes.Enqueue(state); return true; };
        await guest.Edit(p => p.Sequences[0].Name = "Nueva secuencia");
        await CollabHarness.Until(() => guest.Engine.CanUndo, "la confirmación");
        await guest.Ui.Post(() => { });
        Assert.Collection(writes,
            pending => Assert.Equal("pending", Assert.Single(pending.Entries).Kind),
            confirmed =>
            {
                Assert.Empty(confirmed.Entries);
                Assert.Equal(1, confirmed.Seq);
                Assert.Equal(guest.HashOnUi(), confirmed.LiveHash);
                Assert.Equal(guest.Engine.CaptureForGuest().Json, confirmed.Snapshot);
            });
    }

    [SalaFact]
    public async Task Conservar_sin_poder_guardar_no_duplica_el_cambio_ni_lo_manda_mas_tarde()
    {
        (Replica host, Replica guest) = await CollabEngineTests.StartAsync();
        await using Replica h = host;
        await using Replica g = guest;
        await guest.Ui.Post(() => { });
        string before = guest.HashOnUi();
        Patch change = AddMark(guest.Live, guest.Room.State.MyKey);
        Assert.True(guest.Engine.Unsettled.Add(change, "Sin enviar"));
        guest.Engine.SaveJournal = _ => false;
        await guest.Ui.Post(() => Assert.False(guest.Engine.KeepUnsettled(change.Id)));
        Assert.Equal(before, guest.HashOnUi());
        Assert.Equal(change.Id, Assert.Single(guest.Engine.Unsettled.Items).Id);
        guest.Engine.SaveJournal = null;
        await guest.Ui.Post(() => Assert.True(guest.Engine.KeepUnsettled(change.Id)));
        await CollabHarness.Until(() => guest.Engine.CanUndo && host.HashOnUi() == guest.HashOnUi(), "la única copia");
        Assert.Equal(1, guest.Engine.SendAttempts);
        Assert.Single(guest.Live.Sequences[0].Markers, m => m.Name == "pendiente");
        Assert.Empty(guest.Engine.Unsettled.Items);
    }

    [SalaFact]
    public async Task Al_mover_un_clip_se_reservan_origen_y_destino_y_los_tres_participantes_convergen()
    {
        (Replica host, Replica guest) = await CollabEngineTests.StartAsync();
        await using Replica h = host;
        await using Replica g = guest;
        await using Replica observer = new();
        CollabInvitation invite = await host.Room.CreateInviteAsync(TimeSpan.FromMinutes(10));
        Task joining = observer.Room.JoinAsync(invite.Link, "Luis", CollabHarness.TempFolder());
        await CollabHarness.Until(() => host.Room.State.Requests.Count == 1, "el segundo Luis");
        RoomRequest request = Assert.Single(host.Room.State.Requests);
        Assert.Contains(request.Phrase, RoomPanelView.RequestName(request, host.Room.State), StringComparison.Ordinal);
        await host.Room.ApproveAsync(request.Key, Rol.Mirar);
        await joining.WaitAsync(TimeSpan.FromSeconds(20));
        (string json, long seq) = host.Engine.CaptureForGuest();
        ProjectParseResult copy = ProjectWire.TryParse(json);
        observer.Attach(copy.Project!);
        await observer.Ui.Post(() => observer.Engine.StartAsGuest(copy.Project!.Clone(), copy.Versions!, seq));
        await CollabHarness.Until(() => guest.Room.State.Members.Count == 3, "los tres en la sala");
        Assert.Equal(Rol.Mirar, observer.Room.State.MyRole);

        ConcurrentQueue<string[]> reservations = new();
        guest.Engine.EnsureReservations = (keys, token) =>
        {
            reservations.Enqueue([.. keys]);
            return guest.Presence.EnsureAsync(keys, token);
        };
        await guest.Edit(p =>
        {
            Sequence sequence = p.Sequences[0];
            (Track from, Clip clip) = sequence.GetClip("c2");
            from.Clips.Remove(clip);
            sequence.VideoTracks[1].Clips.Add(clip);
        }, "Mover de V1 a V2");
        await CollabHarness.Until(() => guest.Engine.CanUndo || guest.Engine.Unsettled.Items.Count > 0, "el veredicto");
        Assert.Equal(["pista:v1", "pista:v2"], Assert.Single(reservations));
        Assert.Empty(guest.Engine.Unsettled.Items);
        await CollabHarness.Until(() => host.HashOnUi() == guest.HashOnUi() && guest.HashOnUi() == observer.HashOnUi(), "los tres ven el movimiento");
        Assert.Equal("v2", observer.Live.Sequences[0].GetClip("c2").Track.Id);

        await guest.Ui.Post(() => Assert.True(guest.Engine.Undo()));
        await CollabHarness.Until(() => guest.Engine.CanRedo && host.HashOnUi() == guest.HashOnUi() && guest.HashOnUi() == observer.HashOnUi(), "los tres ven deshacer");
        Assert.Equal("v1", observer.Live.Sequences[0].GetClip("c2").Track.Id);
        Assert.Equal(2, observer.Engine.CaptureForGuest().Seq);
        Assert.Empty(observer.Desyncs);
        Assert.Empty(host.Desyncs);
        Assert.Empty(guest.Desyncs);
    }

    [SalaFact]
    public async Task Anadir_un_medio_nuevo_es_independiente_de_la_reserva_del_proyecto()
    {
        (Replica host, Replica guest) = await CollabEngineTests.StartAsync();
        await using Replica h = host;
        await using Replica g = guest;
        Assert.True(await host.Room.ReserveAsync(PatchReservations.Project));
        await CollabHarness.Until(() => guest.Room.Reservations.ContainsKey(PatchReservations.Project), "la reserva ajena");
        await guest.Edit(p => p.Media.Add(new MediaRef
        {
            Id = "foto", Name = "Foto", Path = "foto.mp4", HasVideo = true,
            Duration = Time.FromSeconds(3), FrameRate = Rational.Fps30, Width = 640, Height = 360,
        }));
        await CollabHarness.Until(() => guest.Engine.CanUndo || guest.Engine.Unsettled.Items.Count > 0, "el veredicto del medio");
        Assert.Empty(guest.Engine.Unsettled.Items);
        await CollabHarness.Until(() => host.HashOnUi() == guest.HashOnUi(), "el medio llegó");
        Assert.NotNull(host.Live.FindMedia("foto"));
        Assert.Equal(host.Room.State.MyKey, guest.Room.Reservations[PatchReservations.Project]);
    }

    [SalaFact]
    public async Task Al_pasar_a_solo_mirar_el_historial_se_desactiva_y_al_volver_no_se_pierde()
    {
        (Replica host, Replica guest) = await CollabEngineTests.StartAsync();
        await using Replica h = host;
        await using Replica g = guest;
        await guest.Edit(p => p.Sequences[0].Name = "Una");
        await CollabHarness.Until(() => guest.Engine.CanUndo, "el primer cambio");
        await guest.Edit(p => p.Sequences[0].Name = "Otra");
        await CollabHarness.Until(() => guest.Engine.CanUndo, "el segundo cambio");
        await guest.Ui.Post(() => Assert.True(guest.Engine.Undo()));
        await CollabHarness.Until(() => guest.Engine.CanRedo, "deshacer confirmado");
        await guest.Ui.Post(() => { });
        int refreshes = 0;
        guest.Engine.HistoryStateChanged += () => Interlocked.Increment(ref refreshes);
        await host.Room.SetRoleAsync(guest.Room.State.MyKey, Rol.Mirar);
        await CollabHarness.Until(() => guest.Room.State.MyRole == Rol.Mirar, "permiso de mirar");
        await guest.Ui.Post(() =>
        {
            Assert.False(guest.Engine.CanUndo);
            Assert.False(guest.Engine.CanRedo);
            Assert.False(guest.Engine.Undo());
            Assert.False(guest.Engine.Redo());
        });
        Assert.Equal(3, guest.Engine.SendAttempts);
        Assert.Equal("Una", guest.Live.Sequences[0].Name);
        await CollabHarness.Until(() => Volatile.Read(ref refreshes) > 0, "menú desactivado");
        await host.Room.SetRoleAsync(guest.Room.State.MyKey, Rol.Editar);
        await CollabHarness.Until(() => guest.Engine.CanRedo && guest.Engine.CanUndo && Volatile.Read(ref refreshes) >= 2, "menú reactivado");
        await guest.Ui.Post(() => Assert.True(guest.Engine.Redo()));
        await CollabHarness.Until(() => host.HashOnUi() == guest.HashOnUi() && guest.Engine.CanUndo, "rehacer confirmado");
        Assert.Equal("Otra", host.Live.Sequences[0].Name);
        Assert.Empty(guest.Engine.Unsettled.Items);
    }
}

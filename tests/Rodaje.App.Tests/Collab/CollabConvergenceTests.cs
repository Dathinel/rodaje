using System.Collections.Concurrent;
using System.Text.Json;
using Dathinel.Sala;
using Rodaje.App.Services.Collab;
using Rodaje.Core.Collab;
using Rodaje.Core.Model;
using Rodaje.Core.Tests.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.Collab;

/// <summary>Los siete defectos del lote «convergencia» de la revisión de la colaboración, cada uno como se producía antes de su arreglo.</summary>
public sealed class CollabConvergenceTests
{
    [SalaFact]
    public async Task Un_paso_propio_ya_incluido_al_converger_conserva_su_deshacer()
    {
        (Replica host, Replica guest) = await CollabEngineTests.StartAsync();
        await using Replica h = host;
        await using Replica g = guest;
        Project initial = guest.Live.Clone();
        ConcurrentQueue<Ordenado> held = guest.Hold();
        await guest.Edit(p => ClipOf(p, "c3").Enabled = false, "Apagar c3");
        await CollabHarness.Until(() => held.Count == 1, "el primer paso retenido");
        await guest.Edit(p => ClipOf(p, "c3").Enabled = true, "Encender c3");
        await CollabHarness.Until(() => held.Count == 2, "el segundo paso retenido");
        guest.Rejected(new Rechazo(held.First().Id, "conflicto", null));
        await CollabHarness.Until(() => guest.Engine.Unsettled.Items.Count == 1, "el envío dudoso apartado");
        await guest.Ui.Post(() => { });

        // Un tercer cambio local choca con R; no sale mientras el registro no se puede escribir.
        guest.Engine.SaveJournal = _ => false;
        await guest.Edit(p => p.Sequences[0].Name = "Nombre local", "Renombrar local");
        Project remote = initial.Clone();
        remote.Sequences[0].Name = "Nombre remoto";
        Patch change = PatchDiff.Create(SharedState.Capture(initial), SharedState.Capture(remote), new ElementVersions(),
            new PatchHeader(Guid.NewGuid().ToString("N"), 0, host.Room.State.MyKey, "Renombrar remoto"))!;
        using JsonDocument doc = JsonDocument.Parse(PatchWire.ToJson(change));

        // R, p0 y p1 llegan juntos: el espejo confirma los tres antes de que la interfaz procese R.
        await guest.Ui.Post(() =>
        {
            guest.Engine.Apply(new Ordenado(0, 1, Guid.NewGuid(), host.Room.State.MyKey, doc.RootElement.Clone()));
            long seq = 2;
            foreach (Ordenado ordered in held)
            {
                guest.Engine.Apply(ordered with { Seq = seq++ });
            }
        });
        await guest.Ui.Post(() => { });

        Assert.Empty(guest.Desyncs);
        Assert.Equal("Nombre remoto", guest.Live.Sequences[0].Name);
        Assert.True(ClipOf(guest.Live, "c3").Enabled);
        Assert.Equal("Encender c3", guest.Engine.UndoDescription);
        await guest.Ui.Post(() => Assert.True(guest.Engine.Undo()));
        Assert.False(ClipOf(guest.Live, "c3").Enabled);
    }

    private static Marker MarkerAt(string id, double seconds = 1) => new() { Id = id, Name = id, Time = Time.FromSeconds(seconds) };

    private static MediaRef Medium(string id) => new()
    {
        Id = id, Path = id + ".mp4", Name = id, Duration = Time.FromSeconds(5), HasVideo = true, FrameRate = Rational.Fps30, Width = 640, Height = 360,
    };

    private static Clip ClipOf(Project project, string id) =>
        project.Sequences[0].VideoTracks.SelectMany(t => t.Clips).First(c => c.Id == id);

    [Fact]
    public async Task Tras_una_separacion_el_motor_sigue_validando_guardando_y_enviando_pasado_el_tope_del_registro()
    {
        // Defecto 1: tras el primer corte, cada paso confirmado se acumulaba sin límite; a los 1024 el anfitrión rechazaba
        // todo con «registro-lleno» y el registro dejaba de guardarse, así que lo propio ya no salía del equipo.
        await using RoomService room = new(new CollabEnvironment("sin-red", Path.Combine(CollabHarness.TempFolder(), "id.bin"), "1.0.4"), new LateHandler());
        using CollabPresence presence = new(room);
        using UiLoop ui = new();
        Project live = ModelSamples.ValidProject();
        ConcurrentQueue<string> notices = new();
        using CollabEngine engine = new(live, room, presence, ui.Post, () => { }, (text, _) => notices.Enqueue(text));
        bool saved = true;
        engine.SaveJournal = state => saved = state.Entries.Count <= CollabJournal.MaxEntries;
        engine.EnsureReservations = (_, _) => Task.FromResult<ReservationBlock?>(null);
        await ui.Post(() => engine.StartAsHost());
        engine.OnConnectionLost();

        string me = room.State.MyKey;
        Project shadow = ModelSamples.ValidProject();
        ElementVersions versions = new();
        int steps = CollabJournal.MaxEntries + 1;
        for (int i = 1; i <= steps; i++)
        {
            Project next = shadow.Clone();
            next.Media[0].Name = "paso " + i;
            Patch step = PatchDiff.Create(SharedState.Capture(shadow), SharedState.Capture(next), versions,
                new PatchHeader(Guid.NewGuid().ToString("N"), i - 1, me, "Renombrar medio"))!;
            Assert.True(PatchApply.TryApply(shadow, versions, step).IsAccepted);
            engine.Apply(new Ordenado(0, i, Guid.NewGuid(), me, JsonDocument.Parse(PatchWire.ToJson(step)).RootElement.Clone()));
        }
        await CollabHarness.Until(() => live.Media[0].Name == "paso " + steps, "los pasos confirmados en lo vivo", 60);

        Project withMedia = shadow.Clone();
        withMedia.Media.Add(Medium("m9"));
        Miembro luis = new(new string('a', 64), "Luis", Rol.Editar);
        Patch extra = PatchDiff.Create(SharedState.Capture(shadow), SharedState.Capture(withMedia), versions,
            new PatchHeader(Guid.NewGuid().ToString("N"), steps, luis.Clave, "Añadir m9"))!;
        using JsonDocument doc = JsonDocument.Parse(PatchWire.ToJson(extra));
        Veredicto verdict = await engine.ValidateAsync(luis, doc.RootElement, CancellationToken.None);
        Assert.True(verdict.Aceptada, verdict.Motivo);
        Assert.True(saved, "el registro se sigue guardando");

        await ui.Post(() =>
        {
            live.Media.Add(Medium("mz"));
            engine.OnLocalChange("Añadir mz");
        });
        await CollabHarness.Until(() => engine.SendAttempts == 1, "el cambio propio sale hacia la sala");
        Assert.DoesNotContain(notices, n => n.Contains("no se enviará", StringComparison.Ordinal));
    }

    [SalaFact]
    public async Task Deshacer_dos_veces_seguidas_sin_confirmacion_no_estropea_el_historial()
    {
        // Defecto 2, caso A: el segundo deshacer planificaba otra vez el mismo paso, avisaba en falso y lo descartaba.
        (Replica host, Replica guest) = await CollabEngineTests.StartAsync();
        await using Replica h = host;
        await using Replica g = guest;
        await guest.Edit(p => p.Sequences[0].Markers.Add(MarkerAt("t1")), "T1");
        await CollabHarness.Until(() => guest.Engine.UndoDescription == "T1", "T1 confirmado");
        await guest.Edit(p => p.Sequences[0].Markers.Add(MarkerAt("t2", 2)), "T2");
        await CollabHarness.Until(() => guest.Engine.UndoDescription == "T2", "T2 confirmado");

        ConcurrentQueue<Ordenado> held = guest.Hold();
        bool first = false, second = true;
        await guest.Ui.Post(() =>
        {
            first = guest.Engine.Undo();
            second = guest.Engine.Undo();
        });
        Assert.True(first);
        Assert.False(second);
        Assert.DoesNotContain(guest.Notices, n => n.Contains("otra persona cambió ese elemento", StringComparison.Ordinal));
        // Mientras espera, Deshacer y Rehacer salen desactivados en el menú en vez de no hacer nada.
        Assert.False(guest.Engine.CanUndo);
        Assert.False(guest.Engine.CanRedo);

        await CollabHarness.Until(() => held.Count == 1, "la confirmación del deshacer retenida");
        guest.ReleaseHeld();
        await CollabHarness.Until(() => guest.Engine.CanRedo, "el deshacer confirmado");
        Assert.Equal("T2", guest.Engine.RedoDescription);
        Assert.Equal("T1", guest.Engine.UndoDescription);

        // El historial sigue sano: rehacer T2 y deshacer los dos, esperando cada confirmación.
        bool done = false;
        await guest.Ui.Post(() => done = guest.Engine.Redo());
        Assert.True(done);
        await CollabHarness.Until(() => guest.Engine.UndoDescription == "T2", "el rehacer confirmado");
        await guest.Ui.Post(() => done = guest.Engine.Undo());
        Assert.True(done);
        await CollabHarness.Until(() => guest.Engine.UndoDescription == "T1", "T2 deshecho otra vez");
        await guest.Ui.Post(() => done = guest.Engine.Undo());
        Assert.True(done);
        await CollabHarness.Until(() => !guest.Engine.CanUndo, "T1 deshecho");
        await CollabHarness.Until(() => host.Live.Sequences[0].Markers.Count == 0 && host.HashOnUi() == guest.HashOnUi(), "los dos marcadores deshechos en todos");
        Assert.Empty(guest.Desyncs);
    }

    [SalaFact]
    public async Task Deshacer_justo_despues_de_editar_espera_a_la_confirmacion_del_paso_nuevo()
    {
        // Defecto 2, caso B: la pila aún no tenía el paso nuevo y se deshacía el anterior; al confirmarse quedaba al revés.
        (Replica host, Replica guest) = await CollabEngineTests.StartAsync();
        await using Replica h = host;
        await using Replica g = guest;
        await guest.Edit(p => p.Sequences[0].Markers.Add(MarkerAt("x")), "X");
        await CollabHarness.Until(() => guest.Engine.UndoDescription == "X", "X confirmado");

        ConcurrentQueue<Ordenado> held = guest.Hold();
        bool undone = true;
        await guest.Ui.Post(() =>
        {
            guest.Live.Sequences[0].Markers.Add(MarkerAt("a", 2));
            guest.Engine.OnLocalChange("A");
            undone = guest.Engine.Undo();
        });
        Assert.False(undone);
        await CollabHarness.Until(() => held.Count == 1, "la confirmación de A retenida");
        guest.ReleaseHeld();
        await CollabHarness.Until(() => guest.Engine.UndoDescription == "A", "A confirmado");
        Assert.False(guest.Engine.CanRedo);
        Assert.Equal(["x", "a"], guest.Live.Sequences[0].Markers.Select(m => m.Id));
        await CollabHarness.Until(() => host.HashOnUi() == guest.HashOnUi(), "mismo estado compartido");
    }

    [SalaFact]
    public async Task Un_rechazo_con_lo_ajeno_retenido_por_un_gesto_no_deshace_lo_que_vino_despues()
    {
        // Defecto 3: el rechazo llevaba lo vivo a un confirmado que ya incluía el parche ajeno retenido; al aplicarlo después
        // chocaba por versión y se deshacía todo lo propio con el aviso de «alguien cambió lo mismo».
        bool[] busy = [true];
        Replica host = new(), guest = new();
        await using Replica h = host;
        await using Replica g = guest;
        await host.Room.HostAsync("Ana", CollabHarness.TempFolder());
        host.Attach(ModelSamples.ValidProject());
        await host.Ui.Post(() => host.Engine.StartAsHost());
        CollabInvitation invite = await host.Room.CreateInviteAsync(TimeSpan.FromMinutes(10));
        Task joining = guest.Room.JoinAsync(invite.Link, "Luis", CollabHarness.TempFolder());
        await CollabHarness.Until(() => host.Room.State.Requests.Count == 1, "la solicitud de Luis");
        await host.Room.ApproveAsync(host.Room.State.Requests[0].Key, Rol.Editar);
        await joining.WaitAsync(TimeSpan.FromSeconds(20));
        ProjectParseResult parsed = ProjectWire.TryParse(host.Engine.CaptureForGuest().Json);
        guest.Attach(parsed.Project!, () => busy[0]);
        await guest.Ui.Post(() => guest.Engine.StartAsGuest(parsed.Project!.Clone(), parsed.Versions!, 0));
        await CollabHarness.Until(() => host.Room.State.Members.Count == 2 && guest.Room.State.Members.Count == 2, "dos miembros");

        Assert.True(await host.Room.ReserveAsync(PatchReservations.Project));
        await CollabHarness.Until(() => guest.Room.Reservations.ContainsKey(PatchReservations.Project), "la reserva ajena a la vista");
        await host.Edit(p => ClipOf(p, "c1").Enabled = false, "Apagar c1");
        await CollabHarness.Until(() => guest.Engine.DeferredCount == 1, "lo ajeno retenido por el gesto");

        // El marcador pide «proyecto» (ajena): no entra y lo vivo vuelve a lo confirmado, que ya trae el cambio de Ana.
        await guest.Edit(p => p.Sequences[0].Markers.Add(MarkerAt("no-entra")), "Añadir marcador");
        await CollabHarness.Until(() => guest.Engine.Unsettled.Items.Count == 1, "el marcador que no entró");

        ConcurrentQueue<Ordenado> held = guest.Hold();
        await guest.Ui.Post(() =>
        {
            busy[0] = false;
            ClipOf(guest.Live, "c3").Enabled = false;
            guest.Engine.OnLocalChange("Apagar c3");
        });
        await CollabHarness.Until(() => held.Count == 1, "la confirmación de c3 retenida");
        await Task.Delay(600);   // el reintento de lo retenido corre cada 200 ms

        Assert.DoesNotContain(guest.Notices, n => n.Contains("Alguien cambió lo mismo", StringComparison.Ordinal));
        Assert.Equal(["Añadir marcador"], guest.Engine.Unsettled.Items.Select(i => i.Description));
        Assert.False(await guest.ClipEnabled("c3"), "el cambio propio sigue en lo vivo");
        Assert.False(await guest.ClipEnabled("c1"), "el cambio ajeno está en lo vivo");
        guest.ReleaseHeld();
        await CollabHarness.Until(() => host.HashOnUi() == guest.HashOnUi() && !ClipOf(host.Live, "c3").Enabled, "mismo estado compartido");
        Assert.Empty(guest.Desyncs);
    }

    [SalaFact]
    public async Task La_reserva_del_proyecto_no_se_suelta_mientras_otro_cambio_propio_la_necesita()
    {
        // Defecto 4: al confirmarse el primer cambio global se soltaba «proyecto» aunque el segundo ya la había pedido y
        // aún no había salido; el anfitrión lo rechazaba por «reserva».
        (Replica host, Replica guest) = await CollabEngineTests.StartAsync();
        await using Replica h = host;
        await using Replica g = guest;
        string me = guest.Room.State.MyKey;
        ConcurrentQueue<Ordenado> held = guest.Hold();
        await guest.Edit(p => p.Sequences[0].Markers.Add(MarkerAt("uno")), "Marcador uno");
        await CollabHarness.Until(() => held.Count == 1, "la confirmación del primero retenida");

        // El segundo ya tiene su respuesta de reserva pero su carga aún no ha salido.
        TaskCompletionSource reserved = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        guest.Engine.EnsureReservations = async (keys, ct) =>
        {
            ReservationBlock? block = await guest.Presence.EnsureAsync(keys, ct);
            reserved.TrySetResult();
            await release.Task.WaitAsync(ct);
            return block;
        };
        await guest.Edit(p => p.Sequences[0].Markers.Add(MarkerAt("dos", 2)), "Marcador dos");
        await reserved.Task.WaitAsync(TimeSpan.FromSeconds(10));

        guest.ReleaseHeld();
        await CollabHarness.Until(() => guest.Engine.UndoDescription == "Marcador uno", "el primero confirmado");
        await Task.Delay(500);   // tiempo de sobra para que un «soltar» llegara al anfitrión
        Assert.Equal(me, host.Room.Reservations.GetValueOrDefault(PatchReservations.Project));

        release.TrySetResult();
        await CollabHarness.Until(() => host.Live.Sequences[0].Markers.Any(m => m.Id == "dos"), "el segundo marcador en el anfitrión");
        await CollabHarness.Until(() => !host.Room.Reservations.ContainsKey(PatchReservations.Project), "la reserva suelta al confirmarse el último");
        Assert.Empty(guest.Engine.Unsettled.Items);
        Assert.Empty(guest.Notices);
    }

    [SalaFact]
    public async Task Un_choque_no_aparta_lo_que_ya_salio_y_su_confirmacion_entra_como_propia()
    {
        // Defecto 5: el choque mandaba a «Cambios que no entraron» también lo ya enviado; el anfitrión lo aceptaba, entraba
        // como ajeno (sin deshacer) y «Conservar» lo duplicaba.
        (Replica host, Replica guest) = await CollabEngineTests.StartAsync();
        await using Replica h = host;
        await using Replica g = guest;
        ConcurrentQueue<Ordenado> held = guest.Hold();
        await host.Edit(p => p.Sequences[0].Name = "De Ana", "Renombrar secuencia");
        await CollabHarness.Until(() => held.Count == 1, "el cambio de Ana retenido en el invitado");

        // P2 (apagar c3) sale y el anfitrión lo ordena; P1 (renombrar la secuencia) se queda esperando su reserva.
        guest.Engine.EnsureReservations = async (keys, ct) =>
        {
            if (keys.Contains(PatchReservations.Project)) await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return await guest.Presence.EnsureAsync(keys, ct);
        };
        await guest.Edit(p => ClipOf(p, "c3").Enabled = false, "Apagar c3");
        await CollabHarness.Until(() => held.Count == 2, "P2 ordenado por el anfitrión");
        await guest.Edit(p => p.Sequences[0].Name = "De Luis", "Renombrar a mi manera");

        Assert.True(held.TryDequeue(out Ordenado? fromAna));
        guest.Engine.Apply(fromAna);
        await CollabHarness.Until(() => guest.Engine.Unsettled.Items.Count > 0, "el choque con el cambio de Ana");
        await guest.Ui.Post(() => { });
        Assert.Equal(["Renombrar a mi manera"], guest.Engine.Unsettled.Items.Select(i => i.Description));
        Assert.False(await guest.ClipEnabled("c3"), "lo ya enviado sigue en lo vivo");
        string sentId = "";
        await guest.Ui.Post(() => sentId = PatchWire.TryParse(held.First().Datos.GetRawText()).Patch!.Id);

        guest.ReleaseHeld();
        await CollabHarness.Until(() => guest.Engine.UndoDescription == "Apagar c3", "P2 confirmado como paso propio que se puede deshacer");
        Assert.DoesNotContain(guest.Engine.Unsettled.Items, i => i.Id == sentId);
        bool kept = true;
        await guest.Ui.Post(() => kept = guest.Engine.KeepUnsettled(sentId));
        Assert.False(kept);
        Assert.DoesNotContain(guest.Live.Sequences[0].VideoTracks, t => t.Name == "Cambios recuperados");
        await CollabHarness.Until(() => host.HashOnUi() == guest.HashOnUi() && !ClipOf(host.Live, "c3").Enabled, "mismo estado compartido");
        Assert.Empty(guest.Desyncs);
    }

    [SalaFact]
    public async Task Al_reabrir_un_paso_confirmado_en_la_separacion_y_reeditado_no_aparece_como_no_entrado()
    {
        // Defecto 6: al restaurar el registro, un paso propio confirmado tras la separación cuyo elemento se volvió a
        // editar se daba por perdido («quedó confirmado en otra copia de la sala»).
        (Replica host, Replica guest) = await CollabEngineTests.StartAsync();
        await using Replica a = host;
        await using Replica b = guest;
        a.Engine.OnConnectionLost();
        await a.Edit(p => ClipOf(p, "c3").Enabled = false, "A");
        await CollabHarness.Until(() => a.Engine.CaptureForGuest().Seq == 1, "A confirmado");
        await a.Edit(p => ClipOf(p, "c3").Enabled = true, "B");
        await CollabHarness.Until(() => a.Engine.CaptureForGuest().Seq == 2 && a.Engine.UndoDescription == "B", "B confirmado");

        await a.Ui.Post(() =>
        {
            Project live = a.Live.Clone();
            a.Engine.Dispose();
            a.Attach(live);
            a.Engine.StartAsHost(2);
        });
        await a.Ui.Post(() => { });

        Assert.Empty(a.Engine.Unsettled.Items);
        JournalState saved = new CollabJournal(a.Room.RoomFolder).Load(() => Assert.Fail("registro válido"))!;
        Assert.Equal(2, saved.Entries.Count(e => e.Kind == "branch"));
    }

    [SalaFact]
    public async Task Reabrir_la_sala_tras_editar_a_solas_no_vuelve_al_confirmado_de_la_sala_anterior()
    {
        // Defecto 7: el registro de la sala anterior se adoptaba como confirmado y lo vivo retrocedía a él, borrando lo
        // editado a solas después.
        (Replica host, Replica guest) = await CollabEngineTests.StartAsync();
        await using Replica a = host;
        await using Replica b = guest;
        await a.Edit(p => p.Sequences[0].Markers.Add(MarkerAt("lunes")), "Marcador del lunes");
        await CollabHarness.Until(() => a.Engine.CaptureForGuest().Seq == 1 && a.Engine.CanUndo, "lo confirmado en la sala");

        CollabJournal journal = new(a.Room.RoomFolder);
        Patch waiting = PatchDiff.Create(SharedState.Capture(new Project()), SharedState.Capture(new Project { Media = { Medium("sin-respuesta") } }),
            new ElementVersions(), new PatchHeader(Guid.NewGuid().ToString("N"), 1, "propio", "Paso sin respuesta"))!;
        await a.Ui.Post(() =>
        {
            Project solo = a.Live.Clone();
            a.Engine.Dispose();
            // Quedó además un paso sin respuesta en el registro: no se puede perder.
            JournalState closed = journal.Load(() => Assert.Fail("registro válido"))!;
            Assert.True(journal.Save(closed with { Entries = [.. closed.Entries, new JournalEntry("pending", waiting)] }));

            // El martes, a solas: un clip nuevo y una pista menos.
            solo.Sequences[0].VideoTracks[0].Clips.Add(ModelSamples.MakeClip("martes", "m1", 40, 0, 2));
            solo.Sequences[0].VideoTracks.RemoveAt(1);
            a.Attach(solo);
            a.Engine.StartAsHost();
        });
        await a.Ui.Post(() => { });

        Assert.Contains(a.Live.Sequences[0].VideoTracks[0].Clips, c => c.Id == "martes");
        Assert.Single(a.Live.Sequences[0].VideoTracks);
        Assert.Contains(a.Live.Sequences[0].Markers, m => m.Id == "lunes");
        Assert.Contains("martes", a.Engine.CaptureForGuest().Json, StringComparison.Ordinal);
        Assert.Equal(waiting.Id, Assert.Single(a.Engine.Unsettled.Items).Id);
        Assert.Empty(a.Desyncs);
    }

    [SalaFact]
    public async Task En_el_invitado_la_separacion_conserva_los_ultimos_pasos_de_cada_autor_sigue_enviando_y_avisa_al_ser_superada()
    {
        // Repaso del defecto 1, lado invitado y con el registro real en disco: pasado el tope, lo ajeno no desaloja lo
        // propio, el registro se sigue guardando, lo propio sigue saliendo y, si la sala es superada, se ofrecen los
        // últimos pasos propios con un aviso de que los más antiguos ya no están.
        (Replica host, Replica guest) = await CollabEngineTests.StartAsync();
        await using Replica a = host;
        await using Replica b = guest;
        b.Engine.OnConnectionLost();
        string me = b.Room.State.MyKey, ana = a.Room.State.MyKey;
        ProjectParseResult start = ProjectWire.TryParse(b.Engine.CaptureForGuest().Json);
        Project shadow = start.Project!;
        ElementVersions versions = start.Versions!;
        int own = CollabJournal.MaxEntries + 1, foreign = CollabEngine.MaxBranch + 44;
        List<string> ownIds = [];
        long seq = 0;
        void Order(string author, Action<Project> change)
        {
            Project next = shadow.Clone();
            change(next);
            Patch step = PatchDiff.Create(SharedState.Capture(shadow), SharedState.Capture(next), versions,
                new PatchHeader(Guid.NewGuid().ToString("N"), seq, author, "Paso de prueba"))!;
            Assert.True(PatchApply.TryApply(shadow, versions, step).IsAccepted);
            if (author == me) ownIds.Add(step.Id);
            b.Engine.Apply(new Ordenado(0, ++seq, Guid.NewGuid(), author, JsonDocument.Parse(PatchWire.ToJson(step)).RootElement.Clone()));
        }
        for (int i = 1; i <= own; i++)
        {
            int n = i;
            Order(me, p => p.Media[0].Name = "paso " + n);
            if (i <= foreign) Order(ana, p => p.Sequences[0].Name = "de Ana " + n);
        }
        await CollabHarness.Until(() => b.Live.Media[0].Name == "paso " + own, "los pasos confirmados en lo vivo", 120);

        CollabJournal journal = new(b.Room.RoomFolder);
        JournalState saved = journal.Load(() => Assert.Fail("registro válido"))!;
        Assert.Equal(own + foreign, saved.Seq);
        Assert.Equal(ownIds.TakeLast(CollabEngine.MaxBranch), saved.Entries.Where(e => e.Kind == "branch").Select(e => e.Patch.Id));

        // El anfitrión no llega a responder: el cambio propio sale y queda sin respuesta.
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        a.BeforeValidation(ct => release.Task.WaitAsync(ct));
        await b.Edit(p => p.Media.Add(Medium("mz")), "Añadir mz");
        await CollabHarness.Until(() => b.Engine.SendAttempts == 1, "el cambio propio sale hacia la sala");
        Assert.DoesNotContain(b.Notices, n => n.Contains("no se enviará", StringComparison.Ordinal));
        Assert.Single(journal.Load(() => Assert.Fail("registro válido"))!.Entries, e => e.Kind == "pending");

        await b.Engine.HandleSupersededAsync();
        string[] offered = [.. b.Engine.Unsettled.Items.Select(i => i.Id)];
        Assert.Equal(CollabEngine.MaxBranch + 1, offered.Length);
        Assert.Contains(ownIds[^1], offered);
        Assert.DoesNotContain(ownIds[0], offered);
        await b.Ui.Post(() => { });
        Assert.Contains(b.Notices, n => n.Contains("más cambios tuyos de los que se guardan", StringComparison.Ordinal));
        JournalState after = journal.Load(() => Assert.Fail("registro válido"))!;
        Assert.Equal(CollabEngine.MaxSeparatedPerAuthor, after.Entries.Count(e => e.Kind == "separated"));
        release.TrySetResult();
    }

    [SalaFact]
    public async Task Tras_un_cierre_inesperado_se_adopta_el_registro_aunque_el_archivo_abierto_sea_un_guardado_anterior()
    {
        // Repaso del defecto 7: tras un cierre inesperado se abre lo último guardado en disco, que no es ni el último vivo
        // ni lo confirmado. Es un estado por el que pasó esa sala, así que el registro manda y no se pierde lo confirmado
        // después. (El cierre ordenado seguido de edición a solas lo cubre la prueba de arriba.)
        (Replica host, Replica guest) = await CollabEngineTests.StartAsync();
        await using Replica a = host;
        await using Replica b = guest;
        await a.Edit(p => p.Sequences[0].Markers.Add(MarkerAt("guardado")), "Antes de guardar");
        await CollabHarness.Until(() => a.Engine.CaptureForGuest().Seq == 1 && a.Engine.UndoDescription == "Antes de guardar", "el paso que se guardó");
        Project file = null!;
        await a.Ui.Post(() => file = a.Live.Clone());
        await a.Edit(p => p.Sequences[0].Markers.Add(MarkerAt("despues", 2)), "Después de guardar");
        await CollabHarness.Until(() => a.Engine.CaptureForGuest().Seq == 2 && a.Engine.UndoDescription == "Después de guardar", "el paso posterior al guardado");
        await b.Edit(p => p.Sequences[0].Markers.Add(MarkerAt("de-luis", 3)), "De Luis");
        await CollabHarness.Until(() => a.Engine.CaptureForGuest().Seq == 3 && a.HashOnUi() == b.HashOnUi(), "el paso de Luis en el anfitrión");

        string path = Path.Combine(a.Room.RoomFolder, "registro.jsonl");
        // Lo vivo que guarda el registro no va un paso por detrás: el último paso fue ajeno y se guardó antes de llegar a la interfaz.
        await CollabHarness.Until(() => new CollabJournal(a.Room.RoomFolder).Load(() => { })?.LiveHash == a.HashOnUi(), "lo vivo del registro al día");
        await a.Ui.Post(() =>
        {
            // El registro queda como lo dejó el último paso, sin el guardado final de un cierre ordenado.
            byte[] crashed = File.ReadAllBytes(path);
            a.Engine.Dispose();
            File.WriteAllBytes(path, crashed);
            a.Attach(file);
            a.Engine.StartAsHost(3);
        });
        await a.Ui.Post(() => { });

        Assert.Equal(["guardado", "despues", "de-luis"], a.Live.Sequences[0].Markers.Select(m => m.Id));
        Assert.Contains("de-luis", a.Engine.CaptureForGuest().Json, StringComparison.Ordinal);
        Assert.Empty(a.Engine.Unsettled.Items);
        Assert.Empty(a.Desyncs);
    }

    [SalaFact]
    public async Task Un_paso_enviado_que_no_cabe_al_volver_a_lo_confirmado_sigue_pendiente_y_al_entrar_queda_como_propio()
    {
        // Repaso del defecto 5 (los «lost» de Remount): un paso ya enviado que no cabía al volver a lo confirmado se apartaba
        // con «dependía de otro»; si el anfitrión lo aceptaba, entraba como ajeno, sin poder deshacerse. Ahora sigue
        // pendiente, como en ConvergeToConfirmed. El rechazo del primero es simulado (como un envío que falla aunque llegó):
        // con un anfitrión real esa combinación no se fuerza a voluntad.
        (Replica host, Replica guest) = await CollabEngineTests.StartAsync();
        await using Replica h = host;
        await using Replica g = guest;
        ConcurrentQueue<Ordenado> held = guest.Hold();
        await guest.Edit(p => ClipOf(p, "c3").Enabled = false, "Apagar c3");
        await CollabHarness.Until(() => held.Count == 1, "el primero ordenado y retenido");
        await guest.Edit(p => ClipOf(p, "c3").Enabled = true, "Encender c3");
        await CollabHarness.Until(() => held.Count == 2, "el segundo ordenado y retenido");

        guest.Rejected(new Rechazo(held.First().Id, "conflicto", null));
        await CollabHarness.Until(() => guest.Engine.Unsettled.Items.Count == 1, "el rechazado apartado");
        await guest.Ui.Post(() => { });
        Assert.Equal("Apagar c3", Assert.Single(guest.Engine.Unsettled.Items).Description);
        Assert.DoesNotContain(guest.Notices, n => n.Contains("Tampoco entró", StringComparison.Ordinal));

        guest.ReleaseHeld();
        await CollabHarness.Until(() => guest.Engine.UndoDescription == "Encender c3", "los dos confirmados como pasos propios");
        Assert.Empty(guest.Engine.Unsettled.Items);
        await CollabHarness.Until(() => host.HashOnUi() == guest.HashOnUi(), "mismo estado compartido");

        bool undone = false;
        await guest.Ui.Post(() => undone = guest.Engine.Undo());
        Assert.True(undone);
        await CollabHarness.Until(() => !ClipOf(host.Live, "c3").Enabled && host.HashOnUi() == guest.HashOnUi(), "el deshacer llega a todos");
        Assert.Empty(guest.Desyncs);
    }
    [SalaFact]
    public async Task Converger_suelta_la_reserva_de_un_pendiente_en_vuelo()
    {
        (Replica host, Replica guest) = await CollabEngineTests.StartAsync();
        await using Replica h = host;
        await using Replica g = guest;
        var reserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        guest.Engine.EnsureReservations = async (keys, ct) =>
        {
            ReservationBlock? block = await guest.Presence.EnsureAsync(keys, ct);
            reserved.SetResult();
            await release.Task.WaitAsync(ct);
            return block;
        };
        try
        {
            await guest.Edit(p => p.Sequences[0].Name = "Cambio propio", "Renombrar");
            await reserved.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await guest.Ui.Post(() => typeof(CollabEngine).GetMethod("ConvergeToConfirmed",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(guest.Engine, null));
            await CollabHarness.Until(() => !host.Room.Reservations.ContainsKey(PatchReservations.Project), "la reserva suelta al apartar el pendiente", seconds: 3);
        }
        finally
        {
            release.TrySetResult();
        }
    }

}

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
}

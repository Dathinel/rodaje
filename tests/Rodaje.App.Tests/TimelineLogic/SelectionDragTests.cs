using Rodaje.App.Services;
using Rodaje.App.Tests.Support;
using Rodaje.App.Views.Timeline;
using Rodaje.Core.Commands;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.TimelineLogic;

/// <summary>Arrastrar uno de varios clips seleccionados mueve a todos con el mismo desplazamiento, en un paso.</summary>
public class SelectionDragTests
{
    private static Time S(double seconds) => Time.FromSeconds(seconds);

    /// <summary>Principal: a [0,10), b [10,20), c [20,25) con su audio; en V2, «muda» [30,34).</summary>
    private static async Task<EditorSession> Timeline()
    {
        var prober = new FakeProber().Video("a.mp4", 10).Video("b.mp4", 10).Video("c.mp4", 5).Video("muda.mp4", 8, audio: false);
        var session = new EditorSession(new FakePlayback(), prober, new FakeDialogs(), new SequentialIdGenerator());
        await session.OpenFilesAsync([Path.GetFullPath("a.mp4"), Path.GetFullPath("b.mp4"), Path.GetFullPath("c.mp4")]);
        await session.ImportMediaAsync([Path.GetFullPath("muda.mp4")]);
        string muted = session.Project.Media.First(m => m.Name == "muda").Id;
        Assert.True(session.Execute(Edits.Overwrite(session.SequenceId, muted, Time.Zero, S(4), session.Sequence.VideoTracks[1].Id, S(30))));
        return session;
    }

    private static string Layout(EditorSession session, Track track) =>
        string.Join(" ", track.Clips.Select(c => FormattableString.Invariant($"{session.Project.GetMedia(c.MediaId).Name}@{c.Start.ToSeconds():0.##}-{c.End.ToSeconds():0.##}")));

    private static string All(EditorSession session) => string.Join(" | ", session.Sequence.AllTracks.Select(t => Layout(session, t)));

    private static Clip Named(EditorSession session, string name) =>
        session.Sequence.VideoTracks.SelectMany(t => t.Clips).First(c => session.Project.GetMedia(c.MediaId).Name == name);

    private static DragOptions Options(EditorSession session, bool magnetic, bool snapping = false) => new()
    {
        Snapping = snapping,
        MagneticTrackId = magnetic ? session.MainTrack!.Id : null,
        RippleScope = session.Timeline.RippleScope,
        PixelsPerSecond = 100,
    };

    private static TrackRow Row(EditorSession session, Track track) =>
        TrackLayout.Build(session.Sequence, session.MainTrack).Find(track.Id)!;

    private static ClipDragSession Start(EditorSession session, Clip clip, double grab, DragOptions options)
    {
        var drag = new ClipDragSession(session, new ClipDrag(session.Project, session.SequenceId, clip.Id, DragOperation.Move, S(grab), options, null,
            selection: session.SelectedClipIds));
        drag.Begin();
        return drag;
    }

    private static ClipDragSession StartTrim(EditorSession session, Clip clip, DragOperation edge, DragOptions options)
    {
        var drag = new ClipDragSession(session, new ClipDrag(session.Project, session.SequenceId, clip.Id, edge,
            edge == DragOperation.TrimStart ? clip.Start : clip.End, options, null, selection: session.SelectedClipIds));
        drag.Begin();
        return drag;
    }

    [Fact]
    public void RecortarElBordeDeUnoRecortaElMismoBordeDeTodosLosSeleccionados_EnPistasDistintas() => UiThread.Run(async () =>
    {
        EditorSession session = await Timeline();
        string before = All(session);
        int steps = session.History.Count;
        Clip c = Named(session, "c");
        session.Select([c.Id, Named(session, "muda").Id]);

        ClipDragSession drag = StartTrim(session, c, DragOperation.TrimEnd, Options(session, magnetic: false));
        drag.Move(S(24), Row(session, session.MainTrack!));
        drag.Move(S(23), Row(session, session.MainTrack!));
        drag.Complete();

        Assert.Equal("a@0-10 b@10-20 c@20-23", Layout(session, session.MainTrack!));
        Assert.Equal("muda@30-32", Layout(session, session.Sequence.VideoTracks[1]));
        Assert.Equal("a@0-10 b@10-20 c@20-23", Layout(session, session.Sequence.AudioTracks[0]));
        Assert.Equal(steps + 1, session.History.Count);
        session.Undo();
        Assert.Equal(before, All(session));

        // El borde de entrada, igual: los dos empiezan dos segundos más tarde.
        ClipDragSession start = StartTrim(session, Named(session, "muda"), DragOperation.TrimStart, Options(session, magnetic: false));
        start.Move(S(32), Row(session, session.Sequence.VideoTracks[1]));
        start.Complete();
        Assert.Equal("a@0-10 b@10-20 c@22-25", Layout(session, session.MainTrack!));
        Assert.Equal("muda@32-34", Layout(session, session.Sequence.VideoTracks[1]));
    });

    [Fact]
    public void RecortarVariosDeLaMismaPista_SinRippleCadaUnoEnSuSitio_YConLaPrincipalMagneticaSeCierranLosHuecos() => UiThread.Run(async () =>
    {
        EditorSession session = await Timeline();
        string before = All(session);
        session.Select([Named(session, "a").Id, Named(session, "b").Id]);

        ClipDragSession drag = StartTrim(session, Named(session, "b"), DragOperation.TrimEnd, Options(session, magnetic: false));
        drag.Move(S(18), Row(session, session.MainTrack!));
        drag.Complete();
        Assert.Equal("a@0-8 b@10-18 c@20-25", Layout(session, session.MainTrack!));
        Assert.Equal("a@0-8 b@10-18 c@20-25", Layout(session, session.Sequence.AudioTracks[0]));

        // Sin ripple no se montan sobre el vecino: alargar «a» chocaría con «b», así que no se alarga ninguno más de lo que cabe.
        ClipDragSession grow = StartTrim(session, Named(session, "b"), DragOperation.TrimEnd, Options(session, magnetic: false));
        grow.Move(S(25), Row(session, session.MainTrack!));
        grow.Complete();
        Assert.Equal("a@0-10 b@10-20 c@20-25", Layout(session, session.MainTrack!));

        session.Undo();
        session.Undo();
        Assert.Equal(before, All(session));
        int steps = session.History.Count;
        ClipDragSession ripple = StartTrim(session, Named(session, "b"), DragOperation.TrimEnd, Options(session, magnetic: true));
        ripple.Move(S(19), Row(session, session.MainTrack!));
        ripple.Move(S(18), Row(session, session.MainTrack!));
        ripple.Move(S(18), Row(session, session.MainTrack!));
        ripple.Complete();
        Assert.Equal("a@0-8 b@8-16 c@16-21", Layout(session, session.MainTrack!));
        Assert.Equal(steps + 1, session.History.Count);
        session.Undo();
        Assert.Equal(before, All(session));
    });

    [Fact]
    public void ElRecorteEnGrupoSeDetieneDondeAUnoSeLeAcabaElMaterial_YNoTocaPistasBloqueadas() => UiThread.Run(async () =>
    {
        EditorSession session = await Timeline();
        string before = All(session);
        Clip muda = Named(session, "muda");
        session.Select([Named(session, "c").Id, muda.Id]);

        // «c» usa todo su medio: no puede alargarse, así que «muda» (que tiene 4 s más) tampoco.
        ClipDragSession blocked = StartTrim(session, muda, DragOperation.TrimEnd, Options(session, magnetic: false));
        blocked.Move(S(37), Row(session, session.Sequence.VideoTracks[1]));
        blocked.Complete();
        Assert.Equal(before, All(session));

        // Con 2 s de margen en «c», los dos se alargan 2 s aunque se pidan 3.
        Assert.True(session.Execute(Edits.Trim(session.SequenceId, Named(session, "c").Id, Rodaje.Core.Editing.TrimEdge.Out, S(-2))));
        ClipDragSession capped = StartTrim(session, muda, DragOperation.TrimEnd, Options(session, magnetic: false));
        capped.Move(S(37), Row(session, session.Sequence.VideoTracks[1]));
        capped.Complete();
        Assert.Equal("a@0-10 b@10-20 c@20-25", Layout(session, session.MainTrack!));
        Assert.Equal("muda@30-36", Layout(session, session.Sequence.VideoTracks[1]));

        // Con la pista de «muda» bloqueada, recortar «c» no la toca.
        Assert.True(session.Execute(Edits.SetTrackState(session.SequenceId, session.Sequence.VideoTracks[1].Id, locked: true)));
        ClipDragSession locked = StartTrim(session, Named(session, "c"), DragOperation.TrimEnd, Options(session, magnetic: false));
        locked.Move(S(22), Row(session, session.MainTrack!));
        locked.Complete();
        Assert.Equal("a@0-10 b@10-20 c@20-22", Layout(session, session.MainTrack!));
        Assert.Equal("muda@30-36", Layout(session, session.Sequence.VideoTracks[1]));
    });

    [Fact]
    public void ArrastrarUnoMueveATodaLaSeleccion_EnUnPaso() => UiThread.Run(async () =>
    {
        EditorSession session = await Timeline();
        string before = All(session);
        int steps = session.History.Count;
        Clip c = Named(session, "c");
        session.Select([c.Id, Named(session, "muda").Id]);

        ClipDragSession drag = Start(session, c, 22, Options(session, magnetic: false));
        drag.Move(S(25), Row(session, session.MainTrack!));
        drag.Move(S(27), Row(session, session.MainTrack!));
        drag.Complete();

        Assert.Equal("c@25-30", Layout(session, session.MainTrack!).Split(' ')[^1]);
        Assert.Equal("muda@35-39", Layout(session, session.Sequence.VideoTracks[1]));
        Assert.Equal("a@0-10 b@10-20 c@25-30", Layout(session, session.Sequence.AudioTracks[0]));
        Assert.Equal(steps + 1, session.History.Count);
        session.Undo();
        Assert.Equal(before, All(session));
    });

    [Fact]
    public void SiUnoChocaNoSeMueveNinguno_YSinPistaParaTodosSoloCambiaElTiempo() => UiThread.Run(async () =>
    {
        EditorSession session = await Timeline();
        string before = All(session);
        Clip b = Named(session, "b");
        Clip muda = Named(session, "muda");
        session.Select([b.Id, muda.Id]);

        ClipDragSession blocked = Start(session, b, 12, Options(session, magnetic: false));
        blocked.Move(S(15), Row(session, session.MainTrack!));
        blocked.Complete();
        Assert.Equal(before, All(session));
        Assert.Equal(0, blocked.LiveSteps);

        // Bajar «muda» a V1 llevaría «b» por debajo de V1, que no existe: se mueven solo en el tiempo.
        session.Select([Named(session, "c").Id, muda.Id]);
        ClipDragSession down = Start(session, muda, 31, Options(session, magnetic: false));
        down.Move(S(33), Row(session, session.MainTrack!));
        down.Complete();
        Assert.Equal("muda@32-36", Layout(session, session.Sequence.VideoTracks[1]));
        Assert.Equal("a@0-10 b@10-20 c@22-27", Layout(session, session.MainTrack!));
    });

    [Fact]
    public void ConLaPrincipalMagnetica_LosSeleccionadosSeReordenanJuntos() => UiThread.Run(async () =>
    {
        EditorSession session = await Timeline();
        string before = All(session);
        Clip a = Named(session, "a");
        session.Select([a.Id, Named(session, "c").Id]);

        ClipDragSession drag = Start(session, a, 5, Options(session, magnetic: true));
        DragPlan plan = drag.Move(S(30), Row(session, session.MainTrack!));
        drag.Complete();

        Assert.Equal("b@0-10 a@10-20 c@20-25", Layout(session, session.MainTrack!));
        Assert.Equal("b@0-10 a@10-20 c@20-25", Layout(session, session.Sequence.AudioTracks[0]));
        Assert.Equal(S(10), plan.InsertAt);
        Assert.Equal("Mover clip", session.UndoDescription);
        session.Undo();
        Assert.Equal(before, All(session));
    });

    [Fact]
    public void ElImanCorrigeAlGrupoEntero() => UiThread.Run(async () =>
    {
        EditorSession session = await Timeline();
        Clip c = Named(session, "c");
        session.Select([c.Id, Named(session, "muda").Id]);

        ClipDragSession drag = Start(session, c, 22, Options(session, magnetic: false, snapping: true));
        DragPlan plan = drag.Move(S(22.06), Row(session, session.MainTrack!));
        drag.Complete();

        Assert.Equal(S(20), plan.SnapGuide);
        Assert.Equal("muda@30-34", Layout(session, session.Sequence.VideoTracks[1]));
        Assert.Equal("a@0-10 b@10-20 c@20-25", Layout(session, session.MainTrack!));
    });

    [Fact]
    public void ConUnaPistaBloqueadaEnLaSeleccion_AlSoltarSeAvisaPorQueNoSeMovio() => UiThread.Run(async () =>
    {
        EditorSession session = await Timeline();
        Track v2 = session.Sequence.VideoTracks[1];
        Assert.True(session.Execute(Edits.SetTrackState(session.SequenceId, v2.Id, locked: true)));
        string before = All(session);
        var notices = new List<EditorNotification>();
        session.Notified += (_, n) => notices.Add(n);
        Clip c = Named(session, "c");
        session.Select([c.Id, Named(session, "muda").Id]);

        ClipDragSession drag = Start(session, c, 22, Options(session, magnetic: false));
        drag.Move(S(25), Row(session, session.MainTrack!));
        Assert.Empty(notices);
        drag.Complete();

        Assert.Equal(0, drag.LiveSteps);
        Assert.Equal(before, All(session));
        Assert.Contains("bloqueada", Assert.Single(notices).Message, StringComparison.Ordinal);
    });

    [Fact]
    public void ConLaPrincipalMagnetica_LasSombrasCoincidenConElResultado() => UiThread.Run(async () =>
    {
        EditorSession session = await Timeline();
        Clip a = Named(session, "a");
        session.Select([a.Id, Named(session, "c").Id, Named(session, "muda").Id]);

        // El puntero sobre V2: el bloque se reordena en la principal y no cambia de pista.
        ClipDragSession drag = Start(session, a, 5, Options(session, magnetic: true));
        DragPlan plan = drag.Move(S(30), Row(session, session.Sequence.VideoTracks[1]));
        drag.Complete();

        Assert.Equal("b@0-10 a@10-20 c@20-25", Layout(session, session.MainTrack!));
        Assert.Equal("b@0-10 a@10-20 c@20-25", Layout(session, session.Sequence.AudioTracks[0]));
        Assert.Equal("muda@40-44", Layout(session, session.Sequence.VideoTracks[1]));
        var result = session.Sequence.AllTracks
            .SelectMany(t => t.Clips.Where(clip => drag.Drag.Group.Contains(clip.Id)).Select(clip => (t.Id, clip.Start, clip.End)))
            .Order();
        Assert.Equal(result, plan.Ghosts!.Order());
    });

    [Fact]
    public void DragShadow_DibujaFantasmasParaTodosLosMiembrosDelGrupo() => UiThread.Run(async () =>
    {
        EditorSession session = await Timeline();
        Clip c = Named(session, "c");
        Clip muda = Named(session, "muda");
        session.Select([c.Id, muda.Id]);

        ClipDragSession drag = Start(session, c, 22, Options(session, magnetic: false));
        DragPlan plan = drag.Move(S(25), Row(session, session.MainTrack!));

        Assert.NotNull(plan.Ghosts);
        Assert.True(plan.Ghosts.Count >= 2);
        // c se movió de 20-25 con delta +3 a 23-28 (o según offset de grab)
        // c: grab en 22, move a 25 => delta = +3. c estaba en 20 => 23 a 28
        // muda: estaba en 30 => 33 a 37 en VideoTrack[1]
        Assert.Contains(plan.Ghosts, g => g.TrackId == session.MainTrack!.Id && g.Start == S(23) && g.End == S(28));
        Assert.Contains(plan.Ghosts, g => g.TrackId == session.Sequence.VideoTracks[1].Id && g.Start == S(33) && g.End == S(37));
    });
}

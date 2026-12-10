using Rodaje.App.Services;
using Rodaje.App.Services.Shortcuts;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.Session;

public class QualityOfLifeTests
{
    private static Time S(double value) => Time.FromSeconds(value);

    private static (EditorSession Session, FakePlayback Playback, FakeDialogs Dialogs) Create()
    {
        var playback = new FakePlayback();
        var dialogs = new FakeDialogs();
        return (new EditorSession(playback, new FakeProber().Video("a.mp4").Video("b.mp4").Video("c.mp4"), dialogs, new SequentialIdGenerator()), playback, dialogs);
    }

    [Fact]
    public void RemoveUnusedMediaSkipsUsedAndUndoesTheBatch() => UiThread.Run(async () =>
    {
        (EditorSession session, _, _) = Create();
        ImportResult imported = await session.ImportMediaAsync(["a.mp4", "b.mp4", "c.mp4"]);
        session.AppendToTimeline(imported.MediaIds[1]);
        int steps = session.History.UndoCommands.Count;
        var notices = new List<EditorNotification>();
        session.Notified += (_, notice) => notices.Add(notice);
        session.RemoveUnusedMedia(imported.MediaIds.Concat([imported.MediaIds[0]]));
        Assert.Equal(imported.MediaIds[1], Assert.Single(session.Project.Media).Id);
        Assert.Equal(steps + 1, session.History.UndoCommands.Count);
        Assert.Equal("Medios en uso", Assert.Single(notices).Title);
        session.Undo();
        Assert.Equal(3, session.Project.Media.Count);
        Assert.Single(session.MainTrack!.Clips);
    });

    [Fact]
    public void AppendMediaKeepsOrderAndSubclipRangeInOneStep() => UiThread.Run(async () =>
    {
        (EditorSession session, _, _) = Create();
        ImportResult imported = await session.ImportMediaAsync(["a.mp4", "b.mp4"]);
        int steps = session.History.UndoCommands.Count;
        session.AppendMedia([(imported.MediaIds[1], S(2), S(5)), (imported.MediaIds[0], null, null)]);
        Assert.Equal([imported.MediaIds[1], imported.MediaIds[0]], session.MainTrack!.Clips.Select(c => c.MediaId));
        Assert.Equal(S(3), session.MainTrack.Clips[0].Duration);
        Assert.Equal(S(3), session.MainTrack.Clips[1].Start);
        Assert.Equal(steps + 1, session.History.UndoCommands.Count);
        session.Undo();
        Assert.Empty(session.MainTrack.Clips);
    });

    [Theory]
    [InlineData(false, "Ya estaba en la biblioteca")]
    [InlineData(true, "1 nuevo, 1 ya estaba")]
    public void UserImportReportsExistingMedia(bool mixed, string title) => UiThread.Run(async () =>
    {
        (EditorSession session, _, FakeDialogs dialogs) = Create();
        await session.ImportMediaAsync(["a.mp4"]);
        var notices = new List<EditorNotification>();
        session.Notified += (_, notice) => notices.Add(notice);
        dialogs.MediaFiles = mixed ? ["a.mp4", "b.mp4"] : ["a.mp4"];
        await session.ImportMediaAsync();
        Assert.Equal(title, Assert.Single(notices).Title);
        notices.Clear();
        await session.ImportMediaAsync(["a.mp4"]);
        Assert.Empty(notices);
    });

    [Fact]
    public void UserImportDoesNotDuplicateSkippedWarning() => UiThread.Run(async () =>
    {
        (EditorSession session, _, _) = Create();
        await session.ImportMediaAsync(["a.mp4"]);
        var notices = new List<EditorNotification>();
        session.Notified += (_, notice) => notices.Add(notice);
        await session.ImportUserMediaAsync(["a.mp4", "missing.mp4"]);
        Assert.Equal(NotificationSeverity.Warning, Assert.Single(notices).Severity);
    });

    [Fact]
    public void CutsSkipCurrentPointAndLockedTracks() => UiThread.Run(async () =>
    {
        (EditorSession session, FakePlayback playback, _) = Create();
        await session.OpenFilesAsync(["a.mp4", "b.mp4"]);
        session.UpdateTransport(PlaybackSnapshot.Empty with { Position = S(10) });
        Assert.True(session.GoToCut(forward: true));
        Assert.Equal(S(20), playback.Seeks[^1]);
        session.UpdateTransport(PlaybackSnapshot.Empty with { Position = S(10) });
        Assert.True(session.GoToCut(forward: false));
        Assert.Equal(S(0), playback.Seeks[^1]);
        foreach (Track track in session.Sequence.AllTracks) track.Locked = true;
        Assert.False(session.GoToCut(forward: true));
    });

    [Fact]
    public void MarkerActionsSeekAndReportTheEnd() => UiThread.Run(async () =>
    {
        (EditorSession session, FakePlayback playback, _) = Create();
        await session.OpenFilesAsync(["a.mp4"]);
        session.Sequence.Markers.Add(new Marker { Id = "m1", Time = S(2) });
        session.Sequence.Markers.Add(new Marker { Id = "m2", Time = S(4) });
        var router = new ShortcutRouter(ShortcutCatalog.CreateRegistry());
        using IDisposable binding = EditorShortcuts.Bind(router, session);
        var notices = new List<EditorNotification>();
        session.Notified += (_, notice) => notices.Add(notice);
        session.UpdateTransport(PlaybackSnapshot.Empty with { Position = S(2) });
        Assert.True(router.Dispatch(KeyChord.Parse("Ctrl+Mayús+M"), false, false));
        Assert.Equal(S(4), playback.Seeks[^1]);
        session.UpdateTransport(PlaybackSnapshot.Empty with { Position = S(4) });
        Assert.True(session.GoToMarker(forward: false));
        Assert.Equal(S(2), playback.Seeks[^1]);
        session.UpdateTransport(PlaybackSnapshot.Empty with { Position = S(4) });
        Assert.False(session.GoToMarker(forward: true));
        Assert.Equal("No hay marcadores", Assert.Single(notices).Title);
    });

    [Theory]
    [InlineData("S")]
    [InlineData("Q")]
    [InlineData("W")]
    public void EmptyMainTrackExplainsTheMissingTarget(string key) => UiThread.Run(async () =>
    {
        (EditorSession session, _, _) = Create();
        await session.OpenFilesAsync(["a.mp4"]);
        session.UpdateTransport(PlaybackSnapshot.Empty with { Position = S(15) });
        var router = new ShortcutRouter(ShortcutCatalog.CreateRegistry());
        using IDisposable binding = EditorShortcuts.Bind(router, session);
        var notices = new List<EditorNotification>();
        session.Notified += (_, notice) => notices.Add(notice);
        int steps = session.History.UndoCommands.Count;
        Assert.True(router.Dispatch(KeyChord.Parse(key), false, false));
        Assert.Equal("No hay clip de la pista principal bajo el cursor", Assert.Single(notices).Title);
        Assert.Equal(steps, session.History.UndoCommands.Count);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CutClipsCopiesThenDeletesInOneStep(bool magnetic) => UiThread.Run(async () =>
    {
        (EditorSession session, _, _) = Create();
        Assert.False(session.CutSelection());
        Assert.False(session.CanUndo);
        await session.OpenFilesAsync(["a.mp4", "b.mp4"]);
        session.Timeline.MagneticMainTrack = magnetic;
        session.Select([session.MainTrack!.Clips[0].Id]);
        int steps = session.History.UndoCommands.Count;
        Assert.True(session.CutSelection());
        Assert.True(session.CanPaste);
        Assert.Equal(magnetic ? S(0) : S(10), Assert.Single(session.MainTrack.Clips).Start);
        Assert.Equal(steps + 1, session.History.UndoCommands.Count);
        session.Undo();
        Assert.Equal(2, session.MainTrack.Clips.Count);
        session.MainTrack.Locked = true;
        session.Select([session.MainTrack.Clips[0].Id]);
        Assert.False(session.CutSelection());
        Assert.Equal(2, session.MainTrack.Clips.Count);
    });

    [Fact]
    public void EscapeReturnsToNormalBeforeClearingSelectionAndEdge() => UiThread.Run(async () =>
    {
        (EditorSession session, _, _) = Create();
        await session.OpenFilesAsync(["a.mp4"]);
        string clip = session.MainTrack!.Clips[0].Id;
        session.Select([clip]);
        session.SelectedEdge = new SelectedEdge(clip, TrimEdge.In, false);
        session.Timeline.Tool = TimelineTool.Blade;
        Assert.True(session.EscapeTimeline());
        Assert.Equal(TimelineTool.Normal, session.Timeline.Tool);
        Assert.Single(session.SelectedClipIds);
        Assert.NotNull(session.SelectedEdge);
        Assert.True(session.EscapeTimeline());
        Assert.Empty(session.SelectedClipIds);
        Assert.Null(session.SelectedEdge);
        Assert.False(session.EscapeTimeline());
    });

    [Fact]
    public void LockedTrackNoticeNamesTheTrack() => UiThread.Run(() =>
    {
        (EditorSession session, _, _) = Create();
        var notices = new List<EditorNotification>();
        session.Notified += (_, notice) => notices.Add(notice);
        session.MainTrack!.Name = "Tomas";
        session.NotifyLockedTrack(session.MainTrack);
        Assert.Equal("La pista está bloqueada", Assert.Single(notices).Title);
        Assert.Contains("«Tomas»", notices[0].Message, StringComparison.Ordinal);
    });
}

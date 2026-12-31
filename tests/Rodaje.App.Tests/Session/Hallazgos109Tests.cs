using Rodaje.App.Services;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.Session;

public sealed class Hallazgos109Tests
{
    [Fact]
    public void A_picker_for_the_previous_project_does_not_import_into_the_new_one() => UiThread.Run(async () =>
    {
        var chosen = new TaskCompletionSource<IReadOnlyList<string>>();
        var dialogs = new FakeDialogs { PickMedia = () => chosen.Task };
        var prober = new FakeProber().Video("anterior.mp4");
        var session = new EditorSession(new FakePlayback(), prober, dialogs, new SequentialIdGenerator());
        Task<ImportResult> pending = session.ImportMediaAsync();
        Assert.True(await session.NewProjectAsync());
        chosen.SetResult(["anterior.mp4"]);

        ImportResult result = await pending;

        Assert.Empty(result.MediaIds);
        Assert.Empty(session.Project.Media);
        Assert.False(session.IsDirty);
        Assert.Equal(0, prober.Calls);
    });

    [Fact]
    public void A_clip_deleted_before_the_edit_is_reported_as_a_refusal() => UiThread.Run(() =>
    {
        var session = new EditorSession(new FakePlayback(), new FakeProber(), new FakeDialogs(), new SequentialIdGenerator());
        var notices = new List<EditorNotification>();
        session.Notified += (_, notice) => notices.Add(notice);

        Assert.False(session.Execute(Edits.Trim(session.SequenceId, "ya-no-existe", TrimEdge.Out, Time.FromSeconds(1))));

        Assert.Equal(NotificationSeverity.Warning, Assert.Single(notices).Severity);
        Assert.False(session.IsDirty);
        Assert.False(session.CanUndo);
    });

    [Fact]
    public void A_failed_busy_notification_does_not_leave_the_session_busy() => UiThread.Run(async () =>
    {
        var prober = new FakeProber().Video("video.mp4");
        var session = new EditorSession(new FakePlayback(), prober, new FakeDialogs(), new SequentialIdGenerator());
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditorSession.IsBusy) && session.IsBusy)
            {
                throw new InvalidOperationException("Falló el panel");
            }
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => session.ImportMediaAsync(["video.mp4"]));

        Assert.False(session.IsBusy);
        Assert.Empty(session.Project.Media);
        Assert.Equal(0, prober.Calls);
    });

    [Fact]
    public void A_failed_property_notification_does_not_hide_the_room_history_event() => UiThread.Run(() =>
    {
        var session = new EditorSession(new FakePlayback(), new FakeProber(), new FakeDialogs(), new SequentialIdGenerator());
        int notified = 0;
        session.HistoryChanged += (_, _) => notified++;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditorSession.IsDirty))
            {
                throw new InvalidOperationException("Falló el panel");
            }
        };

        Assert.Throws<InvalidOperationException>(session.RefreshCollabHistory);

        Assert.Equal(1, notified);
    });
}

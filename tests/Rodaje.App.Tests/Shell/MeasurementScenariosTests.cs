using Rodaje.App.Services;
using Rodaje.App.Shell;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Model;

namespace Rodaje.App.Tests.Shell;

public sealed class MeasurementScenariosTests
{
    [Fact]
    public void Efectos_divide_solo_el_primer_clip_y_conserva_el_segundo() => UiThread.Run(async () =>
    {
        using var dir = new TempDirectory();
        string a = dir.File("a.mp4");
        string b = dir.File("b.mp4");
        var session = new EditorSession(new FakePlayback(), new FakeProber().Video(a, 1).Video(b, 1),
            new FakeDialogs(), new SequentialIdGenerator());
        ImportResult imported = await session.ImportMediaAsync([a, b]);
        foreach (string id in imported.MediaIds) Assert.True(session.AppendToTimeline(id));
        Clip second = session.MainTrack!.Clips[1].Clone();
        Assert.NotNull(MeasurementScenarios.Build("efectos", session));
        Assert.Equal(6, session.MainTrack.Clips.Count);
        Clip after = session.MainTrack.Clips[^1];
        Assert.Equal(second.Id, after.Id);
        Assert.Equal(second.Start, after.Start);
        Assert.Equal(second.SourceIn, after.SourceIn);
        Assert.Equal(second.SourceOut, after.SourceOut);
        Assert.Empty(after.Effects);
        Assert.Equal(4, session.MainTrack.Transitions.Count);
    });
}

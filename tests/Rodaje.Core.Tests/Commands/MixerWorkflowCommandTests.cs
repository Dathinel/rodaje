using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Tests.Editing.Trimming;
using static Rodaje.Core.Tests.Editing.Trimming.TrimFixture;
using A = Rodaje.Core.Model.BuiltInEffects.AudioParameters;

namespace Rodaje.Core.Tests.Commands;

public sealed class MixerWorkflowCommandTests
{
    [Fact]
    public void Moving_a_bus_keeps_its_output_send_and_insert_attached_to_its_id()
    {
        var f = new TrimFixture();
        var history = new UndoStack(f.Project);
        SequenceEditCommand create = Edits.AddBuses("seq", ["Voz", "Música", "Sala"]);
        history.Execute(create);
        string room = create.CreatedIds[2];
        history.Execute(Edits.SetTrackOutput("seq", "a1", room));
        history.Execute(Edits.SetSend("seq", "a2", room, gainDb: -8, preFader: true));
        history.Execute(Edits.SetFader("seq", room, A.Pan, -35, F(0)));
        string before = ProjectSerializer.Serialize(f.Project);

        history.Execute(Edits.MoveBus("seq", room, 0));

        Assert.Equal(["Sala", "Voz", "Música"], f.Sequence.AudioBuses.Select(b => b.Name));
        AudioBus moved = f.Sequence.AudioBuses[0];
        Assert.Equal(room, moved.Id);
        Assert.Equal(room, f.Track("a1").Output);
        AudioSend send = Assert.Single(f.Track("a2").Sends);
        Assert.Equal((room, -8.0, true), (send.BusId, send.GainDb, send.PreFader));
        Assert.Equal(-35, Assert.Single(moved.Effects).Parameters[A.Pan].Value);
        f.AssertValid();
        string after = ProjectSerializer.Serialize(f.Project);
        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
        Assert.True(history.Redo());
        Assert.Equal(after, ProjectSerializer.Serialize(f.Project));
    }

    [Fact]
    public void Solo_on_a_bus_is_exclusive_across_tracks_and_buses_and_is_reversible()
    {
        var f = new TrimFixture();
        string first = MixerEdits.AddBus(f.Ctx, "Música");
        string second = MixerEdits.AddBus(f.Ctx, "Voz");
        MixerEdits.SetTrackMix(f.Ctx, "a1", solo: true, armed: true);
        MixerEdits.SetBusState(f.Ctx, first, solo: true);
        var history = new UndoStack(f.Project);

        history.Execute(Edits.SoloExclusive("seq", second));
        Assert.All(f.Sequence.AudioTracks, t => Assert.False(t.Solo));
        Assert.Equal([false, true], f.Sequence.AudioBuses.Select(b => b.Solo));
        Assert.True(f.Track("a1").Armed);
        history.Execute(Edits.SoloExclusive("seq", second));
        Assert.All(f.Sequence.AudioBuses, b => Assert.False(b.Solo));
        Assert.True(history.Undo());
        Assert.Equal([false, true], f.Sequence.AudioBuses.Select(b => b.Solo));
        Assert.True(history.Undo());
        Assert.Equal([true, false], f.Sequence.AudioBuses.Select(b => b.Solo));
        Assert.True(f.Track("a1").Solo);
    }

    [Fact]
    public void Touch_automation_snapshots_input_and_merges_only_fader_changes_at_the_same_time()
    {
        var f = new TrimFixture();
        string bus = MixerEdits.AddBus(f.Ctx, "Música");
        MixerEdits.SetFader(f.Ctx, bus, A.GainDb, -4, F(0));
        var history = new UndoStack(f.Project);
        var points = new List<MixerEdits.AutomationPoint>
        {
            new(F(8), -40), new(F(10), -6), new(F(10), -8), new(F(11), double.NaN), new(F(15), -40),
        };
        SequenceEditCommand write = Edits.WriteAutomation("seq", bus, A.GainDb, points, F(8), F(15));
        points.Clear();
        history.Execute(write);

        Parameter Gain() => Assert.Single(f.Sequence.FindBus(bus)!.Effects).Parameters[A.GainDb];
        Assert.Equal([new Keyframe(F(8), -4), new Keyframe(F(10), -8), new Keyframe(F(15), -4)], Gain().Keyframes);
        history.Execute(Edits.SetFader("seq", bus, A.GainDb, -12, F(10)));
        history.Execute(Edits.SetFader("seq", bus, A.GainDb, -18, F(10)));
        history.Execute(Edits.SetFader("seq", bus, A.GainDb, -6, F(13)));
        Assert.Equal(3, history.Count);
        Assert.Equal([F(8), F(10), F(13), F(15)], Gain().Keyframes.Select(k => k.Time));
        Assert.Equal(-18, Gain().Evaluate(F(10)));
        Assert.Equal(-6, Gain().Evaluate(F(13)));
        Assert.True(history.Undo());
        Assert.Equal(-18, Gain().Evaluate(F(10)));
        Assert.Equal([F(8), F(10), F(15)], Gain().Keyframes.Select(k => k.Time));
        Assert.True(history.Undo());
        Assert.Equal(-8, Gain().Evaluate(F(10)));
        Assert.True(history.Undo());
        Assert.Empty(Gain().Keyframes);
        Assert.Equal(-4, Gain().Value);
        f.AssertValid();
    }

    [Fact]
    public void Malformed_mixer_commands_leave_no_partial_sends_inserts_or_history_entries()
    {
        var f = new TrimFixture();
        string bus = MixerEdits.AddBus(f.Ctx, "Voces");
        MixerEdits.SetTrackMix(f.Ctx, "a1", solo: true);
        var history = new UndoStack(f.Project);
        history.Execute(Edits.SetBusState("seq", bus, muted: true));
        Assert.True(history.Undo());
        string before = ProjectSerializer.Serialize(f.Project);

        SequenceEditCommand[] invalid =
        [
            Edits.AddBuses("seq", ["Ambiente", " "]),
            Edits.AddBus("seq", "Ambiente", 2),
            Edits.MoveBus("seq", bus, 1),
            Edits.SetBusState("seq", bus, name: " ", muted: true),
            Edits.SoloExclusive("seq", "ausente"),
            Edits.SetSend("seq", "a1", bus, gainDb: double.PositiveInfinity),
            Edits.RemoveSend("seq", "a1", bus),
            Edits.SetFader("seq", "a1", A.Pan, double.NaN, F(0)),
            Edits.SetFader("seq", bus, "opacity", 1, F(0)),
            Edits.WriteAutomation("seq", bus, A.GainDb, [], F(1), F(3)),
            Edits.WriteAutomation("seq", bus, A.GainDb, [new(F(2), -5)], F(3), F(1)),
        ];
        foreach (SequenceEditCommand command in invalid)
        {
            Assert.Throws<EditException>(() => history.Execute(command));
            Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
            Assert.False(history.CanUndo);
            Assert.True(history.CanRedo);
        }

        Assert.True(history.Redo());
        Assert.True(f.Sequence.FindBus(bus)!.Muted);
    }
}

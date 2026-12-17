using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Tests.Editing.Trimming;
using Rodaje.Core.Timing;
using static Rodaje.Core.Tests.Editing.Trimming.TrimFixture;

namespace Rodaje.Core.Tests.Commands;

public sealed class TimelineWorkflowCommandTests
{
    private static TrimFixture LinkedShots() => new TrimFixture()
        .Add("v1", "first", "m1", 10, 50, 0, "L1")
        .Add("a1", "voice", "m1", 10, 50, 0, "L1")
        .Add("v1", "second", "m2", 20, 80, 40, "L2")
        .Add("a1", "sound", "m2", 20, 80, 40, "L2");

    [Fact]
    public void Batch_speed_retimes_linked_shots_in_one_gesture_without_drifting_or_touching_music()
    {
        TrimFixture f = LinkedShots().Add("a2", "music", "m3", 0, 50, 50);
        var history = new UndoStack(f.Project);
        string before = ProjectSerializer.Serialize(f.Project);
        var selected = new List<string> { "first", "second" };
        SequenceEditCommand change = Edits.SetSpeedOnClips("seq", selected, new Rational(2, 1));
        selected.Clear();
        history.Execute(change);
        Assert.Equal(F(20), f.Clip("second").Start);
        Assert.Equal(F(50), f.Clip("sound").End);
        history.Execute(Edits.SetSpeedOnClips("seq", ["first", "second"], new Rational(4, 1)));

        Assert.Equal(1, history.Count);
        f.AssertClip("first", 10, 50, 0);
        f.AssertClip("voice", 10, 50, 0);
        f.AssertClip("second", 20, 80, 10);
        f.AssertClip("sound", 20, 80, 10);
        Assert.Equal(F(25), f.Clip("second").End);
        Assert.Equal(F(25), f.Clip("sound").End);
        f.AssertClip("music", 0, 50, 50);
        Assert.Null(f.Clip("music").Speed);
        f.AssertValid();
        string after = ProjectSerializer.Serialize(f.Project);
        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
        Assert.True(history.Redo());
        Assert.Equal(after, ProjectSerializer.Serialize(f.Project));
    }

    [Fact]
    public void A_stale_curve_handle_cannot_modify_a_new_ramp_or_an_unretimed_clip()
    {
        TrimFixture f = LinkedShots();
        var history = new UndoStack(f.Project);
        var point = new SpeedPoint(0, 50);
        Assert.Throws<EditException>(() => history.Execute(Edits.SetCurvePoint("seq", "first", 0, point)));
        Assert.Null(f.Clip("voice").Speed);
        Assert.False(history.CanUndo);

        history.Execute(Edits.ApplySpeedPreset("seq", "first", SpeedPreset.Hero));
        string ramp = ProjectSerializer.Serialize(f.Project);
        int count = f.Clip("first").Speed!.Curve!.Points.Count;
        Assert.Throws<EditException>(() => history.Execute(Edits.SetCurvePoint("seq", "first", count, point)));
        Assert.Equal(ramp, ProjectSerializer.Serialize(f.Project));
        Assert.True(history.Undo());
        Assert.Null(f.Clip("first").Speed);
        Assert.Null(f.Clip("voice").Speed);
        Assert.True(history.Redo());
        Assert.Equal(ramp, ProjectSerializer.Serialize(f.Project));
    }

    [Fact]
    public void Sampling_a_mixed_selection_ignores_deleted_ids_and_modifies_the_linked_video_once()
    {
        TrimFixture f = LinkedShots();
        var history = new UndoStack(f.Project);
        history.Execute(Edits.SetFrameSampling("seq", ["gone", "voice", "first", "voice"], FrameSampling.OpticalFlow));

        Assert.Equal(FrameSampling.OpticalFlow, f.Clip("first").Speed!.FrameSampling);
        Assert.Null(f.Clip("voice").Speed);
        Assert.Null(f.Clip("second").Speed);
        Assert.Equal(F(40), f.Clip("first").Duration);
        Assert.True(history.Undo());
        Assert.Null(f.Clip("first").Speed);
        Assert.True(history.Redo());
        Assert.Equal(FrameSampling.OpticalFlow, f.Clip("first").Speed!.FrameSampling);
        f.AssertValid();
    }

    [Fact]
    public void Fitting_a_double_speed_clip_to_a_distant_beat_stops_at_the_last_source_frame()
    {
        var f = new TrimFixture().Add("v1", "shot", "m1", 60, 80, 0);
        TimelineEdits.SetSpeed(f.Ctx, "shot", new Rational(2, 1));
        var history = new UndoStack(f.Project);
        history.Execute(Edits.FitClipsToBeats("seq", ["shot"], [F(40)], step: 1));
        f.AssertClip("shot", 60, 100, 0);
        Assert.Equal(F(20), f.Clip("shot").End);
        Assert.True(history.Undo());
        f.AssertClip("shot", 60, 80, 0);
        Assert.Equal(F(10), f.Clip("shot").End);
        Assert.True(history.Redo());
        Assert.Equal(F(20), f.Clip("shot").End);
        f.AssertValid();
    }

    [Fact]
    public void An_angle_change_moves_effect_keys_to_the_new_source_and_keeps_the_original_sound()
    {
        TrimFixture f = LinkedShots();
        f.Clip("first").Effects.Add(new EffectInstance
        {
            Id = "fx",
            Type = BuiltInEffects.Transform,
            Parameters = { ["opacity"] = new Parameter { Keyframes = [new(F(35), 0.4), new(F(45), 1)] } },
        });
        var history = new UndoStack(f.Project);
        string before = ProjectSerializer.Serialize(f.Project);
        var angles = new List<MulticamAngle> { new("m1", F(4)), new("m2", F(9)) };
        SequenceEditCommand cut = Edits.SwitchAngle("seq", angles, "v1", F(20), 1);
        angles.Clear();
        history.Execute(cut);

        string right = Assert.Single(cut.CreatedIds);
        f.AssertClip("first", 10, 30, 0);
        f.AssertClip(right, 25, 45, 20);
        Assert.Equal("m2", f.Clip(right).MediaId);
        Parameter opacity = Assert.Single(f.Clip(right).Effects).Parameters["opacity"];
        Assert.Equal(0.4, opacity.Evaluate(F(30)), 8);
        Assert.Equal(1, opacity.Evaluate(F(40)));
        Clip audio = Assert.Single(f.Track("a1").Clips, c => c.Start == F(20));
        Assert.Equal("m1", audio.MediaId);
        Assert.Equal(F(30), audio.SourceIn);
        Assert.Equal(f.Clip(right).LinkId, audio.LinkId);
        f.AssertValid();
        string after = ProjectSerializer.Serialize(f.Project);
        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
        Assert.True(history.Redo());
        Assert.Equal(after, ProjectSerializer.Serialize(f.Project));
    }

    [Fact]
    public void Unavailable_angles_or_retimed_sources_do_not_leave_stray_cuts()
    {
        TrimFixture f = LinkedShots();
        var history = new UndoStack(f.Project);
        MulticamAngle[] cameras = [new("m1", F(0)), new("m2", F(0))];
        string before = ProjectSerializer.Serialize(f.Project);
        Assert.Throws<EditException>(() => history.Execute(Edits.SwitchAngle("seq", cameras, "a1", F(10), 1)));
        Assert.Throws<EditException>(() => history.Execute(Edits.SwitchAngle("seq", [new("m2", F(0))], "v1", F(10), 0)));
        Assert.Throws<EditException>(() => history.Execute(Edits.SwitchAngle("seq", [new("m1", F(0)), new("m3", F(0))], "v1", F(10), 1)));
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));

        history.Execute(Edits.SetSpeed("seq", "first", new Rational(2, 1)));
        Assert.Throws<EditException>(() => history.Execute(Edits.SwitchAngle("seq", cameras, "v1", F(10), 1)));
        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
    }

    [Fact]
    public void A_magnetic_move_keeps_the_overlay_and_sound_at_their_offsets_and_undo_restores_every_track()
    {
        TrimFixture f = LinkedShots().AddTitle("v2", "title", 0, 20, 5);
        var history = new UndoStack(f.Project);
        string before = ProjectSerializer.Serialize(f.Project);
        Assert.Throws<EditException>(() => history.Execute(Edits.MoveClipsOnMainTrack("seq", ["first"], "v1", 2)));
        history.Execute(Edits.MoveClipsOnMainTrack("seq", ["first", "title"], "v1", 1));

        f.AssertClip("second", 20, 80, 0);
        f.AssertClip("sound", 20, 80, 0);
        f.AssertClip("first", 10, 50, 60);
        f.AssertClip("voice", 10, 50, 60);
        f.AssertClip("title", 0, 20, 65);
        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
        Assert.True(history.Redo());
        f.AssertClip("title", 0, 20, 65);
        f.AssertValid();
    }

    [Fact]
    public void Horizontal_drag_and_track_reordering_preserve_links_and_have_separate_undo_steps()
    {
        TrimFixture f = LinkedShots();
        var history = new UndoStack(f.Project);
        history.Execute(Edits.MoveClips("seq", ["second"], F(5), TrackKind.Video, 0));
        history.Execute(Edits.StepTrack("seq", "a1", up: false));
        Assert.Equal(["a2", "a1"], f.Sequence.AudioTracks.Select(t => t.Id));
        f.AssertClip("second", 20, 80, 45);
        f.AssertClip("sound", 20, 80, 45);
        Assert.True(history.Undo());
        Assert.Equal(["a1", "a2"], f.Sequence.AudioTracks.Select(t => t.Id));
        f.AssertClip("sound", 20, 80, 45);
        Assert.True(history.Undo());
        f.AssertClip("second", 20, 80, 40);
        f.AssertClip("sound", 20, 80, 40);
        f.AssertValid();
    }
}

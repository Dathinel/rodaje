using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Tests.Editing.Transcript;
using Rodaje.Core.Tests.Editing.Trimming;
using Rodaje.Core.Timing;
using static Rodaje.Core.Tests.Editing.Trimming.TrimFixture;

namespace Rodaje.Core.Tests.Commands;

public sealed class AnalysisWorkflowCommandTests
{
    private static TrimFixture Interview() => new TrimFixture()
        .Add("v1", "v", "m2", 0, 200, 0, "link")
        .Add("a1", "a", "m2", 0, 200, 0, "link");

    [Fact]
    public void Beat_cuts_freeze_the_detector_output_and_keep_a_distinct_link_for_each_pair()
    {
        TrimFixture f = Interview();
        var history = new UndoStack(f.Project);
        var detected = new List<Time> { F(200), F(75), F(25), F(25) + Time.FromTicks(1), F(0) };
        SequenceEditCommand cut = Edits.CutToBeats("seq", "v", detected);
        detected.Clear();
        history.Execute(cut);

        List<Clip> video = f.Track("v1").Clips;
        List<Clip> audio = f.Track("a1").Clips;
        Assert.Equal([F(0), F(25), F(75)], video.Select(c => c.Start));
        Assert.Equal(video.Select(c => (c.Start, c.End, c.LinkId)), audio.Select(c => (c.Start, c.End, c.LinkId)));
        Assert.All(video, clip => Assert.NotNull(clip.LinkId));
        Assert.Equal(3, video.Select(c => c.LinkId).Distinct().Count());
        Assert.Equal([F(25), F(25), F(75), F(75)], cut.CreatedIds.Select(id => f.Clip(id).Start));
        f.AssertValid();
        string after = ProjectSerializer.Serialize(f.Project);
        Assert.True(history.Undo());
        f.AssertClip("v", 0, 200, 0);
        f.AssertClip("a", 0, 200, 0);
        Assert.True(history.Redo());
        Assert.Equal(after, ProjectSerializer.Serialize(f.Project));
    }

    [Fact]
    public void Overlapping_silence_regions_are_merged_before_ripple_and_linked_audio_stays_in_sync()
    {
        TrimFixture f = Interview();
        var history = new UndoStack(f.Project);
        history.Execute(Edits.RemoveSilences("seq", "a",
            [(F(30), F(40)), (F(10), F(25)), (F(20), F(30)), (F(18), F(22)), (F(250), F(260))], ripple: true));

        Assert.Equal([(F(0), F(10)), (F(40), F(200))], f.Track("a1").Clips.Select(c => (c.SourceIn, c.SourceOut)));
        Assert.Equal([F(0), F(10)], f.Track("v1").Clips.Select(c => c.Start));
        Assert.Equal(F(170), f.Sequence.Duration);
        Assert.Equal(f.Track("v1").Clips.Select(c => c.LinkId), f.Track("a1").Clips.Select(c => c.LinkId));
        Assert.True(history.Undo());
        Assert.Equal(F(200), f.Sequence.Duration);
        Assert.Throws<EditException>(() =>
            history.Execute(Edits.RemoveSilences("seq", "v", [(F(0), F(101)), (F(100), F(200))], ripple: true)));
        Assert.True(history.Redo());
        Assert.Equal(F(170), f.Sequence.Duration);
        f.AssertValid();
    }

    [Fact]
    public void Ducking_on_trimmed_music_adds_to_existing_keys_in_source_time_and_preserves_interpolation()
    {
        var f = new TrimFixture().Add("a1", "music", "m2", 50, 150, 10);
        const string gain = BuiltInEffects.AudioParameters.GainDb;
        f.Clip("music").Effects.Add(new EffectInstance
        {
            Type = BuiltInEffects.Audio,
            Id = "volume",
            Parameters =
            {
                [gain] = new Parameter { Value = -2, Keyframes = [new(F(60), -2), new(F(70), -4, Interpolation.Hold), new(F(120), -8)] },
            },
        });
        var history = new UndoStack(f.Project);
        string before = ProjectSerializer.Serialize(f.Project);
        var envelope = new List<(Time, double)> { (F(50), 0), (F(40), -12), (F(20), 0) };
        SequenceEditCommand duck = Edits.Duck("seq", ["music"], envelope);
        envelope.Clear();
        history.Execute(duck);

        Parameter result = Assert.Single(f.Clip("music").Effects).Parameters[gain];
        Assert.Equal([F(60), F(70), F(80), F(90), F(120)], result.Keyframes.Select(k => k.Time));
        Assert.Equal(new Keyframe(F(70), -10, Interpolation.Hold), result.Keyframes[1]);
        Assert.Equal(-16, result.Evaluate(F(80)));
        Assert.Equal(-4, result.Evaluate(F(90)));
        Assert.Equal(-8, result.Evaluate(F(120)));
        string after = ProjectSerializer.Serialize(f.Project);
        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
        Assert.True(history.Redo());
        Assert.Equal(after, ProjectSerializer.Serialize(f.Project));
    }

    [Fact]
    public void Invalid_analysis_results_cannot_leave_half_of_a_batch_applied()
    {
        var f = new TrimFixture().Add("a1", "music", "m2", 0, 100, 0).AddTitle("v2", "caption", 0, 25, 0)
            .Add("a2", "voice", "m1", 0, 50, 0);
        var history = new UndoStack(f.Project);
        string before = ProjectSerializer.Serialize(f.Project);
        SequenceEditCommand[] invalid =
        [
            Edits.Duck("seq", ["music", "caption"], [(F(10), -6)]),
            Edits.Duck("seq", ["music", "missing"], [(F(10), -6)]),
            Edits.Duck("seq", ["music"], [(F(10), double.NaN)]),
            Edits.AlignByAudio("seq", "voice", [("voice", F(25)), ("music", F(10)), ("missing", F(0))]),
        ];
        foreach (SequenceEditCommand command in invalid)
        {
            Assert.Throws<EditException>(() => history.Execute(command));
            Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
            Assert.False(history.CanUndo);
        }

        AnalysisEdits.ApplyGainOffsets(f.Ctx, "music", []);
        Assert.Empty(f.Clip("music").Effects);
    }

    [Fact]
    public void Removing_safe_english_fillers_keeps_doubtful_words_and_does_not_edit_the_transcript()
    {
        TrimFixture f = Interview().WithTranscript();
        MediaTranscript transcript = f.Project.Transcripts[0];
        transcript.Language = "en";
        transcript.Words[2].Text = "Um,";
        transcript.Words[3].Text = "like";
        var history = new UndoStack(f.Project);
        var selected = TranscriptEdits.FillerCandidates(f.Doc(), transcript.Language)
            .Where(candidate => candidate.Safe).Select(candidate => candidate.Word).ToList();
        Assert.Equal([2], selected);
        SequenceEditCommand remove = Edits.RemoveFillers("seq", "a1", selected, ripple: true);
        selected.Clear();
        history.Execute(remove);

        Assert.Equal("like", f.Doc().Words[2].Text);
        Assert.Equal(F(190), f.Sequence.Duration);
        Assert.Equal("Um,", f.Project.Transcripts[0].Words[2].Text);
        Assert.True(history.Undo());
        Assert.Equal("Um,", f.Doc().Words[2].Text);
        Assert.True(history.Redo());
        Assert.Equal("like", f.Doc().Words[2].Text);
        f.AssertValid();
    }

    [Theory]
    [InlineData(true, 170)]
    [InlineData(false, 110)]
    public void Pause_removal_supports_an_explicit_selection_or_all_long_pauses(bool selectedOnly, int frames)
    {
        TrimFixture f = Interview().WithTranscript(words: 4, step: 50, length: 10);
        var history = new UndoStack(f.Project);
        string before = ProjectSerializer.Serialize(f.Project);
        var selected = new List<(string, Time, Time)> { ("a", F(60), F(100)) };
        SequenceEditCommand command = selectedOnly
            ? Edits.RemovePauses("seq", selected, F(10), ripple: true)
            : Edits.RemovePauses("seq", "a1", F(30), F(10), ripple: true);
        selected.Clear();
        history.Execute(command);

        Assert.Equal(F(frames), f.Sequence.Duration);
        Assert.Equal(["w0", "w1", "w2", "w3"], f.Doc().Texts());
        Assert.Equal(f.Track("a1").Clips.Select(c => (c.Start, c.End, c.LinkId)), f.Track("v1").Clips.Select(c => (c.Start, c.End, c.LinkId)));
        Assert.Equal(F(selectedOnly ? 50 : 20), f.Doc().Words[1].SeqStart);
        f.AssertValid();
        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
        Assert.True(history.Redo());
        Assert.Equal(F(frames), f.Sequence.Duration);
    }
}

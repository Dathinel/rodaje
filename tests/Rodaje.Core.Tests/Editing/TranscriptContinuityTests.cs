using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Tests.Editing.Transcript;
using Rodaje.Core.Tests.Editing.Trimming;
using Rodaje.Core.Timing;
using static Rodaje.Core.Tests.Editing.Trimming.TrimFixture;

namespace Rodaje.Core.Tests.Editing;

public sealed class TranscriptContinuityTests
{
    private static GeneratorWord Word(string text, long start, long end) =>
        new() { Text = text, Start = F(start), End = F(end) };

    private static TrimFixture Caption()
    {
        var fixture = new TrimFixture().AddTitle("v2", "caption", 0, 25, 100);
        fixture.Track("v2").Role = TrackRoles.Subtitles;
        ClipGenerator text = fixture.Clip("caption").Generator!;
        text.Text = "Hola tarde hoy";
        text.Words = [Word("Hola", 0, 5), Word("tarde", 5, 12), Word("hoy", 12, 20)];
        return fixture;
    }

    [Fact]
    public void Correcting_a_word_missing_from_the_visible_text_rebuilds_the_line_and_shares_only_its_time()
    {
        TrimFixture f = Caption();
        f.Clip("caption").Generator!.Text = "Hola hoy";
        string before = ProjectSerializer.Serialize(f.Project);
        var history = new UndoStack(f.Project);
        history.Execute(Edits.CorrectSubtitleWord("seq", "caption", 1, "buen día"));
        ClipGenerator edited = f.Clip("caption").Generator!;
        List<GeneratorWord> words = edited.Words!;
        Assert.Equal("Hola buen día hoy", edited.Text);
        Assert.Equal(["Hola", "buen", "día", "hoy"], words.Select(w => w.Text));
        Assert.Equal([F(0), F(5), F(9), F(12)], words.Select(w => w.Start));
        Assert.Equal([F(5), F(9), F(12), F(20)], words.Select(w => w.End));
        f.AssertClip("caption", 0, 25, 100);
        f.AssertValid();
        history.Undo();
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
        history.Redo();
        Assert.Equal("Hola buen día hoy", f.Clip("caption").Generator!.Text);
    }

    [Fact]
    public void Stale_word_indices_and_an_overlong_replacement_leave_the_caption_intact()
    {
        TrimFixture f = Caption();
        string saved = ProjectSerializer.Serialize(f.Project);
        Assert.Throws<EditException>(() => SubtitleEdits.CorrectWord(f.Ctx, "caption", -1, "ayer"));
        Assert.Throws<EditException>(() => SubtitleEdits.CorrectWord(f.Ctx, "caption", 3, "ayer"));
        Assert.Throws<EditException>(() =>
            SubtitleEdits.CorrectWord(f.Ctx, "caption", 1, "ayer " + new string('x', ModelValidator.MaxWordLength + 1)));
        Assert.Equal(saved, ProjectSerializer.Serialize(f.Project));
    }

    [Fact]
    public void Joining_trimmed_captions_clamps_only_hidden_words_that_cross_the_cut()
    {
        var f = new TrimFixture().AddTitle("v2", "left", 0, 20, 0).AddTitle("v2", "right", 20, 40, 20);
        ClipGenerator left = f.Clip("left").Generator!;
        left.Text = "Una historia";
        left.Words = [Word("Una", 0, 8), Word("historia", 23, 25)];
        ClipGenerator right = f.Clip("right").Generator!;
        right.Text = "para contar.";
        right.Words = [Word("para", 15, 19), Word("contar.", 30, 36)];
        f.AssertValid();

        SubtitleEdits.JoinWithNext(f.Ctx, "left");

        Assert.Equal("Una historia para contar.", left.Text);
        Assert.Equal([F(0), F(20), F(20), F(30)], left.Words!.Select(w => w.Start));
        Assert.Equal(F(20), left.Words[2].End);
        Assert.Equal(F(36), left.Words[3].End);
        Assert.Single(f.Track("v2").Clips);
        f.AssertClip("left", 0, 40, 0);
        f.AssertValid();
    }

    [Fact]
    public void Joining_manual_and_transcribed_text_preserves_punctuation_without_inventing_karaoke_times()
    {
        TrimFixture f = Caption().AddTitle("v2", "manual", 0, 25, 125);
        ClipGenerator manual = f.Clip("manual").Generator!;
        manual.Text = "¡Ya!\n¿Listos?";
        manual.Words = null;
        SubtitleEdits.JoinWithNext(f.Ctx, "caption");
        ClipGenerator joined = f.Clip("caption").Generator!;
        Assert.Equal("Hola tarde hoy ¡Ya! ¿Listos?", joined.Text);
        Assert.Null(joined.Words);
        f.AssertClip("caption", 0, 50, 100);
        f.AssertValid();
    }

    [Fact]
    public void Search_folds_accents_and_punctuation_but_returns_the_original_spoken_word_range()
    {
        TrimFixture f = new TrimFixture().Add("a1", "voice", "m2", 0, 100, 0).WithTranscript();
        string[] words = ["¿Águila,", "Éxito", "Ídolo", "—", "Órbita", "Útil", "Niño", "Açúcar?"];
        MediaTranscript transcript = Assert.Single(f.Project.Transcripts);
        for (int i = 0; i < words.Length; i++)
        {
            transcript.Words[i].Text = words[i];
        }

        TranscriptDocument doc = f.Doc();
        Assert.Equal((0, 8), Assert.Single(doc.Find("aguila exito idolo orbita util nino acucar")));
        Assert.Equal((2, 3), Assert.Single(doc.Find("ÍDOLO ÓRBITA")));
        Assert.Equal((6, 2), Assert.Single(doc.Find("nino acucar")));
        Assert.Equal(words, doc.Texts().Take(words.Length));
        Assert.Equal(F(40), doc.Words[4].SeqStart);
        f.AssertValid();
    }

    [Fact]
    public void Reassigning_a_speaker_rejects_a_stale_range_or_deleted_speaker_without_partial_changes()
    {
        TrimFixture f = new TrimFixture().Add("a1", "voice", "m2", 0, 200, 0).WithTranscript();
        MediaTranscript transcript = Assert.Single(f.Project.Transcripts);
        TranscriptEdits.AddSpeaker(transcript, new TranscriptSpeaker { Id = "guest", Name = "Invitada" });
        TranscriptEdits.AssignSpeaker(transcript, 18, 2, "guest");
        string saved = ProjectSerializer.Serialize(f.Project);
        Assert.Throws<EditException>(() => TranscriptEdits.AssignSpeaker(transcript, 19, 2, null));
        Assert.Throws<EditException>(() => TranscriptEdits.AssignSpeaker(transcript, 18, 2, "missing"));
        Assert.Equal(saved, ProjectSerializer.Serialize(f.Project));
        Assert.All(f.Doc().Words.Skip(18), w => Assert.Equal("guest", w.SpeakerId));
        TranscriptEdits.AssignSpeaker(transcript, 18, 2, null);
        Assert.All(f.Doc().Words, w => Assert.Null(w.SpeakerId));
        f.AssertValid();
    }

    [Fact]
    public void Recovery_uses_the_linked_right_neighbor_with_its_source_offset_and_rejects_duplicate_recovery()
    {
        TrimFixture f = new TrimFixture()
            .Add("a1", "left", "m2", 0, 20, 0)
            .Add("a1", "right", "m2", 40, 100, 40, link: "pair")
            .Add("v1", "camera", "m2", 45, 105, 40, link: "pair")
            .WithTranscript();
        TranscriptDocument original = f.Doc("a1");
        RemovedTranscriptSpan missing = Assert.Single(TranscriptEdits.RemovedWords(f.Project, f.Sequence, original));
        Assert.Equal((2, 2, F(20), F(40)), (missing.FirstWord, missing.Count, missing.SourceIn, missing.SourceOut));
        Time length = f.Sequence.Duration;
        IReadOnlyList<string> added = TranscriptEdits.RecoverWords(f.Ctx, original, missing);
        Assert.Equal(2, added.Count);
        Clip audio = f.Track("a1").Clips.Single(c => added.Contains(c.Id));
        Clip video = f.Track("v1").Clips.Single(c => added.Contains(c.Id));
        f.AssertClip(audio.Id, 20, 40, 20);
        f.AssertClip(video.Id, 25, 45, 20);
        Assert.NotNull(audio.LinkId);
        Assert.Equal(audio.LinkId, video.LinkId);
        Assert.Equal(length, f.Sequence.Duration);
        Assert.Equal(["w1", "w2", "w3", "w4"], f.Doc("a1").Texts().Skip(1).Take(4));
        f.AssertValid();
        string restored = ProjectSerializer.Serialize(f.Project);
        Assert.Throws<EditException>(() => TranscriptEdits.RecoverWords(f.Ctx, f.Doc("a1"), missing));
        Assert.Equal(restored, ProjectSerializer.Serialize(f.Project));
    }

    [Fact]
    public void Moving_an_invalid_or_subframe_phrase_does_not_split_the_guide()
    {
        TrimFixture f = new TrimFixture().Add("a1", "voice", "m2", 0, 30, 0).WithTranscript(words: 3);
        List<SpokenWord> words = f.Project.Transcripts[0].Words;
        words[0].End = Time.FromTicks(1);
        words[1].Start = Time.FromTicks(2);
        TranscriptDocument doc = f.Doc();
        string saved = ProjectSerializer.Serialize(f.Project);
        Assert.Throws<ArgumentOutOfRangeException>(() => TranscriptEdits.MoveWords(f.Ctx, doc, 1, 3, 0, RippleScope.Track));
        Assert.Throws<ArgumentOutOfRangeException>(() => TranscriptEdits.MoveWords(f.Ctx, doc, 0, 1, 4, RippleScope.Track));
        Assert.Throws<EditException>(() => TranscriptEdits.MoveWords(f.Ctx, doc, 0, 1, 3, RippleScope.Track));
        Assert.Equal(saved, ProjectSerializer.Serialize(f.Project));
        f.AssertValid();
    }

    [Fact]
    public void Lifting_two_words_preserves_the_earlier_audio_lead_in_a_linked_J_cut()
    {
        TrimFixture f = new TrimFixture()
            .Add("a1", "guide", "m2", 0, 100, 0, link: "take")
            .Add("v1", "picture", "m2", 2, 100, 2, link: "take")
            .WithTranscript();
        string saved = ProjectSerializer.Serialize(f.Project);
        var history = new UndoStack(f.Project);
        history.Execute(Edits.DeleteWords("seq", "a1", [2, 6], ripple: false, ids: new SequentialIdGenerator()));
        Assert.Equal([F(0), F(28), F(68)], f.Track("a1").Clips.Select(c => c.Start));
        Assert.Equal([F(2), F(28), F(68)], f.Track("v1").Clips.Select(c => c.Start));
        Assert.Equal([F(18), F(58), F(100)], f.Track("v1").Clips.Select(c => c.End));
        Assert.Equal(["w0", "w1", "w3", "w4", "w5", "w7", "w8", "w9"], f.Doc("a1").Texts());
        f.AssertValid();
        history.Undo();
        Assert.Equal(saved, ProjectSerializer.Serialize(f.Project));
    }

    [Fact]
    public void Lifting_words_on_each_side_of_a_guide_transition_preserves_the_cut()
    {
        TrimFixture f = new TrimFixture()
            .Add("v1", "first", "m2", 0, 100, 0)
            .Add("v1", "second", "m2", 100, 200, 100)
            .WithTranscript();
        TransitionEdits.AddTransition(f.Ctx, "first", BuiltInTransitions.Crossfade, F(10));
        IReadOnlyList<(Time Start, Time End)> spans =
            TranscriptEdits.DeleteWords(f.Ctx, f.Doc("v1"), [2, 15], ripple: false, RippleScope.Track);
        Assert.Equal([(F(18), F(28)), (F(148), F(158))], spans);
        TransitionInstance transition = Assert.Single(f.Track("v1").Transitions);
        Assert.Equal(F(100), f.Clip(transition.From).End);
        Assert.Equal(F(100), f.Clip(transition.To).Start);
        Assert.Equal(F(10), transition.Duration);
        f.AssertValid();
    }

    [Fact]
    public void Removing_a_word_clears_a_subframe_caption_remnant_and_leaves_a_separately_linked_title_untouched()
    {
        TrimFixture f = new TrimFixture()
            .Add("a1", "guide", "m2", 0, 100, 0)
            .AddTitle("v2", "short", 0, 6, 18)
            .AddTitle("v2", "credits", 0, 10, 40, link: "credits-pair")
            .Add("a2", "music", "m3", 0, 10, 40, link: "credits-pair")
            .WithTranscript();
        f.Track("v2").Role = TrackRoles.Subtitles;
        f.Clip("short").Start -= Time.FromTicks(1);
        f.Clip("short").Generator!.Words = null;
        IReadOnlyList<(Time Start, Time End)> removed =
            TranscriptEdits.DeleteWords(f.Ctx, f.Doc("a1"), [2], ripple: true, RippleScope.Track);
        Assert.Equal((F(18), F(28)), Assert.Single(removed));
        Assert.Equal("credits", Assert.Single(f.Track("v2").Clips).Id);
        f.AssertClip("credits", 0, 10, 40);
        f.AssertClip("music", 0, 10, 40);
        Assert.Equal("w3", f.Doc("a1").Words[2].Text);
        f.AssertValid();
    }
}

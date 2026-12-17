using Rodaje.Analysis.Speech;
using Rodaje.App.Views.Subtitles;
using Rodaje.App.Views.Transcript;
using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Tests.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.Speakers;

public sealed class SpeakerDraftTests
{
    private static MediaTranscript Source() => new()
    {
        Id = "t1", MediaId = "m1", Language = "es", Model = "local", MediaDuration = Time.FromSeconds(60),
        Speakers = [new TranscriptSpeaker { Id = "ana", Name = "Ana", Color = "#BB7755" }],
        Words = [.. new[] { "Hola", "equipo", "Buenas", "tardes", "Adiós" }.Select((text, i) => new SpokenWord
        {
            Text = text, Start = Time.FromSeconds(i), End = Time.FromSeconds(i + 0.8),
            SpeakerId = i == 0 ? "ana" : null, Confidence = 0.9,
        })],
    };

    private static SpeakerDraft Draft(MediaTranscript source) =>
        new(source, [new(0, 2, 1, false), new(2, 2, 2, false), new(4, 1, 1, true)]);

    [Fact]
    public void Review_maps_a_known_name_and_only_commits_used_labels_in_one_undoable_action()
    {
        Project project = ModelSamples.ValidProject();
        MediaTranscript source = Source();
        project.Transcripts.Add(source);
        var before = source.Clone();
        var draft = Draft(source);
        Assert.True(draft.HasAssigned);
        Assert.Equal(2, draft.Groups);
        Assert.Equal(4, draft.ChangeCount);
        Assert.Equal("Buenas tardes", draft.Excerpt(1));
        Assert.True(draft.Turns[2].NeedsReview);
        Assert.False(draft.Rename(draft.Turns[1].Choice, "Ana"));
        Assert.True(draft.Rename(draft.Turns[1].Choice, " Luis "));
        Assert.True(source.ContentEquals(before));

        EditTranscriptCommand command = Assert.IsType<EditTranscriptCommand>(draft.Command());
        command.Apply(project);
        MediaTranscript edited = Assert.Single(project.Transcripts);
        Assert.Equal(["Ana", "Luis"], edited.Speakers.Select(s => s.Name));
        string other = edited.Speakers[1].Id;
        Assert.Equal(["ana", "ana", other, other, "ana"], edited.Words.Select(w => w.SpeakerId));
        Assert.Equal(before.Words.Select(w => (w.Text, w.Start, w.End, w.Confidence)), edited.Words.Select(w => (w.Text, w.Start, w.End, w.Confidence)));
        Assert.Empty(ModelValidator.Validate(project));
        command.Revert(project);
        Assert.True(before.ContentEquals(Assert.Single(project.Transcripts)));
        command.Apply(project);
        Assert.True(edited.ContentEquals(Assert.Single(project.Transcripts)));
    }

    [Fact]
    public void Manual_corrections_are_protected_and_an_ignored_group_creates_no_speaker()
    {
        var draft = Draft(Source());
        int second = draft.Turns[1].Choice;
        draft.Assign(0, second, sameVoice: true);
        Assert.Equal(second, draft.Turns[2].Choice);
        Assert.Equal("ana", draft.Edited()!.Words[0].SpeakerId);
        draft.KeepAssigned = false;
        Assert.Equal(draft.Choices[second].Id, draft.Edited()!.Words[0].SpeakerId);
        draft.Assign(0, -1, sameVoice: true);
        draft.Assign(1, -1, sameVoice: false);
        Assert.Null(draft.Command());
        Assert.Null(draft.Edited());
    }

    [Fact]
    public void A_collaborators_later_word_edit_cannot_be_overwritten_by_old_analysis()
    {
        Project project = ModelSamples.ValidProject();
        MediaTranscript source = Source();
        project.Transcripts.Add(source);
        EditTranscriptCommand command = Draft(source).Command()!;
        source.Words[0].Text = "Saludos";
        Assert.Throws<EditException>(() => command.Apply(project));
        Assert.Equal("Saludos", Assert.Single(project.Transcripts).Words[0].Text);
        Assert.Throws<ArgumentException>(() => new SpeakerDraft(source, [new(3, 3, 1, false)]));
    }

    [Fact]
    public void Subtitles_cut_between_speakers_even_when_there_is_no_paragraph_break()
    {
        var clip = ModelSamples.MakeClip("clip", "m1", 10, 0, 5);
        MediaTranscript edited = Draft(Source()).Edited()!;
        var segments = AutoSubtitles.ToSequence(clip, edited);
        var cues = AutoSubtitles.Cues(segments, Rational.Fps25);
        Assert.Equal(["Hola equipo", "Buenas tardes", "Adiós"], cues.Select(c => c.Text));
        Assert.Equal([10d, 12d, 14d], cues.Select(c => c.Start.ToSeconds()));
        Assert.True(cues[0].End <= cues[1].Start);
    }
}

using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Tests.Editing.Trimming;
using Rodaje.Core.Timing;
using static Rodaje.Core.Tests.Editing.Trimming.TrimFixture;

namespace Rodaje.Core.Tests.Editing.Transcript;

public sealed class TranscriptBatchTests
{
    private static TrimFixture Interview(int tracks)
    {
        var f = new TrimFixture().WithTranscript();
        for (int i = 0; i < 4; i++)
        {
            int start = (i * 50) + (i >= 2 ? 7 : 0);
            string? link = tracks == 1 ? null : $"l{i}";
            foreach (string track in new[] { "a1", "v1", "a2" }.Take(tracks))
            {
                f.Add(track, $"{track}-{i}", "m2", i * 50, (i + 1) * 50, start, link);
            }
        }

        // Esta pista no participa en el cierre, aunque atraviesa los huecos.
        return f.Add("v2", "background", "m1", 0, 100, 0);
    }

    [Theory]
    [InlineData(1, true, false)]
    [InlineData(2, true, false)]
    [InlineData(3, true, false)]
    [InlineData(2, false, false)]
    [InlineData(2, true, true)]
    [InlineData(2, false, true)]
    public void Removing_words_together_matches_separate_cuts_including_ids_and_gaps(int tracks, bool ripple, bool transition)
    {
        TrimFixture expected = Interview(tracks), actual = Interview(tracks);
        if (transition)
        {
            TransitionEdits.AddTransition(expected.Ctx, "v1-0", BuiltInTransitions.Crossfade, F(16));
            TransitionEdits.AddTransition(actual.Ctx, "v1-0", BuiltInTransitions.Crossfade, F(16));
        }

        // Dos cortes internos en el primero, la cola del segundo, el tercero entero y el inicio del cuarto.
        int[] selection = [1, 3, 8, 9, 10, 11, 12, 13, 14, 15, 16, 18];
        var spans = TranscriptEdits.SpansOf(expected.Doc("a1"), expected.Sequence, selection);
        foreach ((string id, Time start, Time end) in spans.Reverse())
        {
            Clip clip = expected.Clip(id);
            if (clip.Start != start || clip.End != end)
            {
                AnalysisEdits.RemoveSpans(expected.Ctx, id, [(start, end)], ripple, RippleScope.Track);
            }
            else if (ripple)
            {
                TimelineEdits.RippleDelete(expected.Ctx, [id], RippleScope.Track);
            }
            else
            {
                TimelineEdits.Lift(expected.Ctx, [id]);
            }
        }

        var removed = TranscriptEdits.DeleteWords(actual.Ctx, actual.Doc("a1"), selection, ripple, RippleScope.Track);
        Assert.Equal(spans.Select(s => (s.Start, s.End)), removed);
        Assert.Equal(ProjectSerializer.Serialize(expected.Project), ProjectSerializer.Serialize(actual.Project));
        actual.AssertValid();
    }

    [Fact]
    public void Locked_partner_aborts_the_batch_without_changing_the_project()
    {
        TrimFixture f = Interview(3).Lock("a2");
        string before = ProjectSerializer.Serialize(f.Project);
        var stack = new UndoStack(f.Project);
        Assert.Throws<EditException>(() => stack.Execute(Edits.DeleteWords("seq", "a1", [2, 7, 11], true)));
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
    }
}

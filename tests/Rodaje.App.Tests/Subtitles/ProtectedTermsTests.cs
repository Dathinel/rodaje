using Rodaje.App.Services.Titles;
using Rodaje.App.Services.Translate;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.Subtitles;

public sealed class ProtectedTermsTests
{
    private static Track TrackOf(string text) => new()
    {
        Id = "v", Name = "Subtítulos", Kind = TrackKind.Video, Role = TrackRoles.Subtitles,
        Clips = [new Clip
        {
            Id = "c", Start = Time.FromSeconds(3.5), SourceOut = Time.FromSeconds(2), Generator = SubtitleStyles.NewSubtitle(text),
        }],
    };

    private static TrackTranslation Translated(string text) => new(new Dictionary<string, string> { ["c"] = text }, []);

    [Fact]
    public void The_list_belongs_to_the_open_project_and_can_be_cleared()
    {
        var first = new Project { Id = "p" };
        Project other = first.Clone();
        Track track = TrackOf("Rodaje");
        Assert.Null(ProtectedTerms.Prepare(first, track, " \r\n \t"));
        Assert.NotNull(ProtectedTerms.Prepare(first, track, " Rodaje \r\nRodaje \n"));
        Assert.Equal("Rodaje", ProtectedTerms.Recall(first));
        Assert.Empty(ProtectedTerms.Recall(other));
        Assert.Null(ProtectedTerms.Prepare(first, track, ""));
        Assert.Empty(ProtectedTerms.Recall(first));
    }

    [Fact]
    public void Invalid_or_unused_terms_stop_before_requesting_a_translation()
    {
        Track track = TrackOf("Ana María");
        Assert.Throws<TranslationException>(() => ProtectedTerms.Prepare(new Project(), track, "ana"));
        Assert.Throws<TranslationException>(() => ProtectedTerms.Prepare(new Project(), track, "Ana\r" + new string('x', 101)));
        Assert.Throws<TranslationException>(() => ProtectedTerms.Prepare(new Project(), track, "Ana\r" + string.Join('\n', Enumerable.Range(0, 32))));
    }

    [Theory]
    [InlineData("Ana y Anabel", "Ana", "Ana and Anabel")]
    [InlineData("Río\nFrío llegó", "Río Frío", "Río  Frío arrived")]
    [InlineData("動く東京", "東京", "Welcome to 東京")]
    [InlineData("Mira Rodaje", "Rodaje", "用Rodaje剪辑")]
    public void Preserved_names_require_no_rewrite(string original, string term, string translation)
    {
        ProtectedTerms plan = ProtectedTerms.Prepare(new Project(), TrackOf(original), term)!;
        TrackTranslation result = Translated(translation);
        plan.Review(result);
        Assert.Empty(plan.Corrections);
        Assert.Same(result, plan.Apply());
    }

    [Fact]
    public void An_omitted_or_duplicated_name_must_be_fixed_before_creating_the_track()
    {
        ProtectedTerms plan = ProtectedTerms.Prepare(new Project(), TrackOf("Ana y Ana, de Rodaje"), "Ana\rRodaje")!;
        Assert.Throws<TranslationException>(() => plan.Apply());
        TrackTranslation result = Translated("Ana and Anna, from Shooting");
        plan.Review(result);
        ProtectedTerms.Correction edit = Assert.Single(plan.Corrections);
        Assert.Throws<TranslationException>(() => plan.Apply());
        edit.Text = "Ana and Ana, from Rodaje Rodaje";
        Assert.Throws<TranslationException>(() => plan.Apply());
        edit.Text = "Ana and Ana, from Rodaje";
        Assert.Equal(edit.Text, plan.Apply().Texts["c"]);
        Assert.Equal("Ana and Anna, from Shooting", result.Texts["c"]);
    }

    [Fact]
    public void Invalid_corrections_cannot_be_silently_truncated_or_applied()
    {
        ProtectedTerms plan = ProtectedTerms.Prepare(new Project(), TrackOf("Ana"), "Ana")!;
        plan.Review(Translated("Anna"));
        ProtectedTerms.Correction edit = Assert.Single(plan.Corrections);
        edit.Text = "Ana " + new string('x', ModelValidator.MaxTextLength);
        Assert.Throws<TranslationException>(() => plan.Apply());
        edit.Text = "Ana " + new string('\n', ModelValidator.MaxTextLines);
        Assert.Throws<TranslationException>(() => plan.Apply());
        edit.Text = "Ana\0";
        Assert.Throws<TranslationException>(() => plan.Apply());
    }

    [Fact]
    public void Changing_text_or_timing_invalidates_results_even_without_protected_terms()
    {
        Track track = TrackOf("Rodaje");
        var original = new TranslationSource(track);
        Assert.True(original.Matches(track));
        Assert.False(original.Matches(TrackOf("Otro texto")));
        track.Name = "Otro nombre";
        Assert.True(original.Matches(track));
        track.Clips[0].Start += Time.FromSeconds(1);
        Assert.False(original.Matches(track));
        track.Clips.Clear();
        Assert.False(original.Matches(track));
    }

    [Fact]
    public void A_correction_replaces_the_complete_split_clip_and_preserves_timing_and_original()
    {
        string original = new string('x', 496) + " Ana María";
        Track track = TrackOf(original);
        var sequence = new Sequence { Id = "s", Name = "Secuencia", VideoTracks = [track] };
        var project = new Project { Id = "p", Name = "Proyecto", Sequences = [sequence] };
        Assert.Equal(2, SubtitleTrackTranslation.Collect(track).Count);
        ProtectedTerms plan = ProtectedTerms.Prepare(project, track, "Ana María")!;
        plan.Review(new TrackTranslation(new Dictionary<string, string> { ["c"] = "Hello Anna", ["c#2"] = "Maria" }, []));
        ProtectedTerms.Correction edit = Assert.Single(plan.Corrections);
        Assert.Equal("Hello Anna\nMaria", edit.Text);
        edit.Text = "Hello Ana\nMaría";
        SubtitleTrackTranslation.Command("s", "v", plan.Apply().Texts, "Nueva").Apply(project);
        Clip translated = Assert.Single(sequence.VideoTracks[1].Clips);
        Assert.Equal(edit.Text, translated.Generator!.Text);
        Assert.Equal(original, track.Clips[0].Generator!.Text);
        Assert.Equal(track.Clips[0].Start, translated.Start);
        Assert.Equal(track.Clips[0].Duration, translated.Duration);
        Assert.Empty(ModelValidator.Validate(project));
    }
}

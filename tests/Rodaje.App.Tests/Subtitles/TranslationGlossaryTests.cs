using Rodaje.App.Services.Titles;
using Rodaje.App.Services.Translate;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.Subtitles;

public sealed class TranslationGlossaryTests
{
    private static Track Caption(string text) => new()
    {
        Id = "v", Name = "Subtítulos", Kind = TrackKind.Video, Role = TrackRoles.Subtitles,
        Clips = [new Clip
        {
            Id = "c", Start = Time.FromSeconds(3.5), SourceOut = Time.FromSeconds(2), Generator = SubtitleStyles.NewSubtitle(text),
        }],
    };

    private static TrackTranslation Translated(string text) => new(new Dictionary<string, string> { ["c"] = text }, []);

    [Fact]
    public void Tsv_accepts_unicode_optional_header_and_identical_rows_without_changing_case()
    {
        TranslationGlossary list = TranslationGlossary.Parse("\ufeffORIGEN\tDestino\r\n\r\n  Río   Frío\tCold River \r\nRío Frío\tCold River\n東京\tTokyo\nrío\t🏞️");
        Assert.Equal(3, list.Entries.Count);
        Assert.Equal(new GlossaryTerm("Río Frío", "Cold River"), list.Entries[0]);
        Assert.Equal(list.Entries, TranslationGlossary.Parse(list.ToTsv()).Entries);
        TranslationGlossary updated = list.Edit(1, "東京", "Tokio").Remove(2).Edit(-1, "día, noche", "day, night");
        Assert.Equal("Tokyo", list.Entries[1].Target);
        Assert.Equal("Tokio", updated.Entries[1].Target);
        Assert.Equal("day, night", updated.Entries[2].Target);
        Assert.Throws<TranslationException>(() => updated.Edit(0, "東京", "Tokio"));
    }

    [Theory]
    [InlineData("A")]
    [InlineData("A\tB\tC")]
    [InlineData(" \t ")]
    [InlineData("A\t")]
    [InlineData("\tB")]
    [InlineData("A\tB\0")]
    [InlineData(" =1+1\tB")]
    [InlineData("A\t@fórmula")]
    [InlineData("A\tC")]
    public void Bad_rows_report_the_original_line_and_never_merge_partially(string invalid)
    {
        TranslationException error = Assert.Throws<TranslationException>(() => TranslationGlossary.Parse($"A\tB\n\n{invalid}"));
        Assert.Contains("Línea 3.", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Editor_and_import_share_character_and_entry_limits_and_do_not_override_conflicts()
    {
        TranslationGlossary list = TranslationGlossary.Parse("plano\tshot");
        Assert.Throws<TranslationException>(() => list.Merge(TranslationGlossary.Parse("escena\tscene\nplano\tplane")));
        Assert.Equal(new GlossaryTerm("plano", "shot"), Assert.Single(list.Entries));
        Assert.Single(list.Merge(list).Entries);
        Assert.Throws<TranslationException>(() => list.Edit(-1, "x", "a\nb"));
        Assert.Throws<TranslationException>(() => list.Edit(-1, "x", "\ud800"));
        Assert.Throws<TranslationException>(() => list.Edit(-1, new string('A', TranslationGlossary.MaxLength + 1), "y"));
        string rows = string.Join('\n', Enumerable.Range(0, TranslationGlossary.MaxEntries).Select(n => $"{n}\t{n}"));
        TranslationGlossary full = TranslationGlossary.Parse(rows);
        Assert.Throws<TranslationException>(() => full.Merge(list));
        Assert.Throws<TranslationException>(() => full.Edit(-1, "x", "y"));
        Assert.Throws<TranslationException>(() => TranslationGlossary.Parse(rows + "\nx\ty"));
    }

    [Fact]
    public void Saving_by_target_survives_reopening_rejects_stale_drafts_and_allows_clearing()
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory();
        try
        {
            var first = new TranslationGlossaryStore(folder.FullName);
            TranslationGlossary original = first.Load("pt-PT");
            TranslationGlossary list = original.Edit(-1, "pantalla", "ecrã");
            first.Save("pt-PT", original, list);
            var reopened = new TranslationGlossaryStore(folder.FullName);
            Assert.Empty(reopened.Load("pt-BR").Entries);
            Assert.Equal(list.Entries, reopened.Load("pt-PT").Entries);
            Assert.Throws<TranslationException>(() => reopened.Save("pt-PT", original, TranslationGlossary.Empty));
            Assert.Throws<TranslationException>(() => reopened.Save("../pt-PT", original, list));
            Assert.Equal(list.Entries, first.Load("pt-PT").Entries);
            Assert.Throws<TranslationException>(() => first.Export(Path.Combine(folder.FullName, "glosarios", "pt-BR.tsv"), list));
            Assert.Throws<TranslationException>(() => first.Export(Path.Combine(folder.FullName, "clip.mp4"), list));
            string path = Path.Combine(folder.FullName, "copia.tsv");
            reopened.Export(path, list);
            reopened.Save("pt-PT", list, list.Remove(0));
            Assert.Empty(first.Load("pt-PT").Entries);
            Assert.Equal(list.Entries, TranslationGlossary.Read(path).Entries);
            Assert.Empty(folder.GetFiles("*.tmp", SearchOption.AllDirectories));
            Assert.Empty(folder.GetFiles("*.lock", SearchOption.AllDirectories));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void Damaged_or_oversized_files_are_never_overwritten_when_saving()
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory();
        try
        {
            var store = new TranslationGlossaryStore(folder.FullName);
            string path = Path.Combine(folder.CreateSubdirectory("glosarios").FullName, "ja.tsv");
            File.WriteAllBytes(path, [0xff, 0xfe, 0xff]);
            Assert.Throws<TranslationException>(() => store.Load("ja"));
            Assert.Throws<TranslationException>(() => store.Save("ja", TranslationGlossary.Empty, TranslationGlossary.Parse("A\tB")));
            Assert.Equal(new byte[] { 0xff, 0xfe, 0xff }, File.ReadAllBytes(path));
            File.WriteAllBytes(path, new byte[TranslationGlossary.MaxBytes + 1]);
            Assert.Throws<TranslationException>(() => store.Load("ja"));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void An_unrelated_glossary_needs_no_review_and_matching_is_case_sensitive_at_word_boundaries()
    {
        var project = new Project();
        Track track = Caption("Planos y plano");
        Assert.Null(ProtectedTerms.Prepare(project, track, "", TranslationGlossary.Empty));
        Assert.Null(ProtectedTerms.Prepare(project, track, "", TranslationGlossary.Parse("Plano\tShot")));
        Assert.Empty(ProtectedTerms.Recall(project));
        Assert.Throws<TranslationException>(() => ProtectedTerms.Prepare(project, track, "Otro", TranslationGlossary.Parse("plano\tshot")));
    }

    [Fact]
    public void Longest_phrase_wins_across_lines_and_the_proposed_label_retains_timing_and_original()
    {
        Track track = Caption("primer\nplano");
        var sequence = new Sequence { Id = "s", Name = "Secuencia", VideoTracks = [track] };
        var project = new Project { Id = "p", Name = "Proyecto", Sequences = [sequence] };
        TranslationGlossary list = TranslationGlossary.Parse("plano\tshot\nprimer plano\tclose-up");
        ProtectedTerms plan = ProtectedTerms.Prepare(project, track, "", list)!;
        TrackTranslation result = Translated("first shot");
        plan.Review(result);
        ProtectedTerms.Correction edit = Assert.Single(plan.Corrections);
        Assert.Equal("first shot", edit.ModelText);
        Assert.Equal("close-up", edit.Text);
        SubtitleTrackTranslation.Command("s", "v", plan.Apply().Texts, "Nueva").Apply(project);
        Clip translated = Assert.Single(sequence.VideoTracks[1].Clips);
        Assert.Equal("close-up", translated.Generator!.Text);
        Assert.Equal("primer\nplano", track.Clips[0].Generator!.Text);
        Assert.Equal(track.Clips[0].Start, translated.Start);
        Assert.Equal(track.Clips[0].Duration, translated.Duration);
        Assert.Empty(ModelValidator.Validate(project));
        Assert.Equal("first shot", result.Texts["c"]);
    }

    [Fact]
    public void Literal_residue_gets_a_proposal_but_an_ambiguous_translation_needs_review()
    {
        var list = TranslationGlossary.Parse("plano\tshot");
        ProtectedTerms plan = ProtectedTerms.Prepare(new Project(), Caption("Otro plano aquí."), "", list)!;
        plan.Review(Translated("Another plano\nhere."));
        Assert.Equal("Another shot\nhere.", Assert.Single(plan.Corrections).Text);
        plan.Review(Translated("Another plane here."));
        ProtectedTerms.Correction edit = Assert.Single(plan.Corrections);
        Assert.Equal("Another plane here.", edit.Text);
        Assert.Contains("plano", Assert.Throws<TranslationException>(() => plan.Apply()).Message, StringComparison.Ordinal);
        edit.Text = "Another shot here.";
        Assert.Equal(edit.Text, plan.Apply().Texts["c"]);
    }

    [Fact]
    public void Project_names_have_priority_and_shared_destinations_count_each_source_occurrence()
    {
        var list = TranslationGlossary.Parse("Río Frío\tCold River\nplano\tshot\ntoma\tshot");
        var project = new Project();
        ProtectedTerms plan = ProtectedTerms.Prepare(project, Caption("Río Frío, plano, toma, plano"), "Río", list)!;
        Assert.Equal("Río", ProtectedTerms.Recall(project));
        plan.Review(Translated("Río Frío, shot, shot"));
        ProtectedTerms.Correction edit = Assert.Single(plan.Corrections);
        edit.Text = "Cold River, shot, shot, shot";
        Assert.Throws<TranslationException>(() => plan.Apply());
        TrackTranslation valid = Translated("Río Frío, shot, shot, shot");
        plan.Review(valid);
        Assert.Empty(plan.Corrections);
        Assert.Same(valid, plan.Apply());
    }

    [Theory]
    [InlineData("montador\tvideo editor\npelícula\tvideo", "video editor", "video editor and video")]
    [InlineData("película\tvideo\nmontador\tvideo editor", "video\neditor", "video and video\neditor")]
    [InlineData("montador\tvideo editor\npelícula\teditor", "video editor", "editor and video editor")]
    [InlineData("montador\tvideo editor\npelícula\teditor room", "video editor room", "video editor in the editor room")]
    [InlineData("montador\t東京駅\npelícula\t東京", "東京駅", "東京駅と東京")]
    public void A_single_span_cannot_satisfy_overlapping_glossary_destinations(string tsv, string missing, string complete)
    {
        ProtectedTerms plan = ProtectedTerms.Prepare(new Project(), Caption("montador y película"), "", TranslationGlossary.Parse(tsv))!;
        plan.Review(Translated(missing));
        ProtectedTerms.Correction edit = Assert.Single(plan.Corrections);
        Assert.Throws<TranslationException>(() => plan.Apply());
        edit.Text = complete;
        Assert.Equal(complete, plan.Apply().Texts["c"]);
        TrackTranslation valid = Translated(complete);
        plan.Review(valid);
        Assert.Empty(plan.Corrections);
        Assert.Same(valid, plan.Apply());
    }

    [Fact]
    public void Protected_names_are_counted_separately_from_longer_translations_and_keep_their_entry_order()
    {
        var project = new Project();
        var list = TranslationGlossary.Parse("abuela\tAna María");
        ProtectedTerms plan = ProtectedTerms.Prepare(project, Caption("Ana, Ana López y abuela"), "Ana\nAna López", list)!;
        Assert.Equal("Ana\rAna López", ProtectedTerms.Recall(project));
        plan.Review(Translated("Ana López and Ana María"));
        ProtectedTerms.Correction edit = Assert.Single(plan.Corrections);
        edit.Text = "Ana, Ana, Ana López and Ana María";
        Assert.Throws<TranslationException>(() => plan.Apply());
        edit.Text = "Ana, Ana López and Ana María";
        Assert.Equal(edit.Text, plan.Apply().Texts["c"]);
    }

    [Fact]
    public void A_rejected_overlap_does_not_hide_the_next_match_starting_one_word_later()
    {
        var list = TranslationGlossary.Parse("inicio\tlook here\nfinal\there here");
        ProtectedTerms plan = ProtectedTerms.Prepare(new Project(), Caption("inicio final"), "", list)!;
        TrackTranslation valid = Translated("look here here here");
        plan.Review(valid);
        Assert.Empty(plan.Corrections);
        Assert.Same(valid, plan.Apply());
    }
}

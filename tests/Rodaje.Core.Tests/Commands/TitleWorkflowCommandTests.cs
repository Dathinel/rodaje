using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Tests.Editing.Trimming;
using Rodaje.Core.Tests.Model;
using static Rodaje.Core.Tests.Editing.Trimming.TrimFixture;

namespace Rodaje.Core.Tests.Commands;

public sealed class TitleWorkflowCommandTests
{
    [Fact]
    public void Batch_style_from_a_package_is_copied_for_each_title_and_one_undo_restores_both()
    {
        var f = new TrimFixture().AddTitle("v2", "first", 0, 25, 0).AddTitle("v2", "last", 0, 25, 25)
            .Add("v1", "video", "m1", 0, 50, 0);
        f.Clip("last").Generator!.Style!.Size = 72;
        var history = new UndoStack(f.Project);
        string before = ProjectSerializer.Serialize(f.Project);
        TextStyle template = ModelSamples.FullStyle();
        template.Size = 120;
        var targets = new List<(string, TextStyle)> { ("first", template), ("video", template), ("last", template) };
        SequenceEditCommand apply = Edits.SetTitleStyles("seq", targets);
        targets.Clear();
        template.Size = 40;
        template.Font.Weight = 300;

        history.Execute(apply);

        TextStyle first = f.Clip("first").Generator!.Style!;
        TextStyle last = f.Clip("last").Generator!.Style!;
        Assert.NotSame(first.Font, last.Font);
        Assert.NotSame(template.Font, first.Font);
        Assert.Equal(120, first.Size);
        Assert.Equal(120, last.Size);
        Assert.Equal(700, last.Font.Weight);
        Assert.Null(f.Clip("video").Generator);
        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
        Assert.False(history.CanUndo);
        Assert.True(history.Redo());
        Assert.Equal(120, f.Clip("last").Generator!.Style!.Size);
        Assert.Equal(40, template.Size);
        Assert.Equal(300, template.Font.Weight);
    }

    [Fact]
    public void A_locked_title_rejects_the_whole_style_batch_including_the_editable_first_clip()
    {
        var f = new TrimFixture().AddTitle("v1", "first", 0, 25, 0).AddTitle("v2", "locked", 0, 25, 0).Lock("v2");
        var history = new UndoStack(f.Project);
        string before = ProjectSerializer.Serialize(f.Project);
        TextStyle template = ModelSamples.FullStyle();
        template.Size = 120;

        Assert.Throws<EditException>(() =>
            history.Execute(Edits.SetTitleStyles("seq", [("first", template), ("locked", template)])));

        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
        Assert.False(history.CanUndo);
    }

    [Fact]
    public void Resizing_the_box_is_one_gesture_and_preserves_the_independent_word_format()
    {
        var f = new TrimFixture().AddTitle("v2", "title", 0, 50, 0);
        var history = new UndoStack(f.Project);
        history.Execute(Edits.FormatTitleText("seq", "title", 0, 2, span => span with { Color = "#F02020", Weight = 800 }));
        history.Execute(Edits.SetTitleBox("seq", "title", new TextFrame { WidthFraction = 0.7 }));
        var input = new TextFrame { WidthFraction = 0.5 };
        SequenceEditCommand resize = Edits.SetTitleBox("seq", "title", input);
        input.WidthFraction = 0.9;
        history.Execute(resize);

        ClipGenerator Title() => f.Clip("title").Generator!;
        Assert.Equal(0.5, Title().Box!.WidthFraction);
        Assert.Equal(2, history.Count);
        Assert.True(history.Undo());
        Assert.Null(Title().Box);
        Assert.Equal(new TextSpan { Start = 0, Length = 2, Color = "#F02020", Weight = 800 }, Assert.Single(Title().Spans!));
        Assert.True(history.Undo());
        Assert.Null(Title().Spans);
        Assert.True(history.Redo());
        Assert.True(history.Redo());
        Assert.Equal(0.5, Title().Box!.WidthFraction);
        Assert.Equal("#F02020", Assert.Single(Title().Spans!).Color);
        f.AssertValid();
    }

    [Fact]
    public void Baking_a_trimmed_entry_samples_the_visible_edge_and_existing_transform_keys()
    {
        // Entrada de diez cuadros, recortada en el cuarto. Opacidad original animada a mitad de la entrada.
        var f = new TrimFixture().AddTitle("v2", "title", 4, 40, 50);
        Clip clip = f.Clip("title");
        clip.Generator!.Edges.Before = F(4);
        clip.Generator.Edges.Out = false;
        clip.Effects.Add(new EffectInstance
        {
            Id = "transform",
            Type = BuiltInEffects.Transform,
            Parameters =
            {
                ["opacity"] = new Parameter { Value = 1, Keyframes = [new(F(4), 0.5), new(F(5), 0.8), new(F(15), 0.8)] },
            },
        });
        var history = new UndoStack(f.Project);
        string before = ProjectSerializer.Serialize(f.Project);
        history.Execute(Edits.ConvertTitleAnimation("seq", "title"));

        Parameter opacity = Assert.Single(f.Clip("title").Effects).Parameters["opacity"];
        Assert.Equal([F(4), F(5), F(10), F(15)], opacity.Keyframes.Select(k => k.Time));
        Assert.Equal(0.2, opacity.Evaluate(F(4)), 8);
        Assert.Equal(0.4, opacity.Evaluate(F(5)), 8);
        Assert.Equal(0.8, opacity.Evaluate(F(10)), 8);
        Assert.Equal(0.8, opacity.Evaluate(F(15)), 8);
        Assert.Null(f.Clip("title").Generator!.Style!.In);
        Assert.NotNull(f.Clip("title").Generator!.Style!.Out);
        f.AssertValid();
        string after = ProjectSerializer.Serialize(f.Project);
        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
        Assert.True(history.Redo());
        Assert.Equal(after, ProjectSerializer.Serialize(f.Project));
    }

    [Fact]
    public void Inserting_a_caption_places_it_low_but_invalid_placements_create_no_new_track()
    {
        var f = new TrimFixture().Add("v1", "video", "m1", 0, 50, 0);
        string captions = TitleEdits.AddSubtitleTrack(f.Ctx, "Subtítulos");
        var history = new UndoStack(f.Project);
        var generator = new ClipGenerator { Text = "Entrada", Style = ModelSamples.FullStyle() };
        Assert.Throws<EditException>(() => history.Execute(Edits.InsertTitle("seq", F(-1), F(25), generator)));
        Assert.Throws<EditException>(() => history.Execute(Edits.ConvertTitleAnimation("seq", "video")));
        Assert.False(history.CanUndo);
        Assert.Equal(3, f.Sequence.VideoTracks.Count);

        SequenceEditCommand insert = Edits.InsertGenerator("seq", captions, F(4), F(25), generator);
        history.Execute(insert);
        string id = Assert.Single(insert.CreatedIds);
        EffectInstance transform = Assert.Single(f.Clip(id).Effects);
        Assert.Equal(BuiltInEffects.Transform, transform.Type);
        Assert.Equal(SubtitleEdits.LowOffset * f.Sequence.Height, transform.Parameters["y"].Value);
        Assert.True(history.Undo());
        Assert.Empty(f.Track(captions).Clips);
        Assert.True(history.Redo());
        f.AssertClip(id, 0, 25, 4);
        f.AssertValid();
    }
}

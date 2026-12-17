using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Tests.Editing.Trimming;
using static Rodaje.Core.Tests.Editing.Trimming.TrimFixture;
using static Rodaje.Core.Tests.Model.ModelSamples;

namespace Rodaje.Core.Tests.Editing;

public sealed class TemplatePlacementTests
{
    private static TrimFixture WithLowerThird()
    {
        var f = new TrimFixture();
        f.Track("v1").Clips.Add(MakeTemplate("bar", 2, 5));
        return f;
    }

    [Fact]
    public void Layers_skip_locked_caption_and_busy_tracks_and_reuse_a_gap_that_fits_only_the_visible_window()
    {
        TrimFixture f = WithLowerThird().Lock("v2");
        f.Clip("bar").Generator!.Template!.Layers.Add(new TemplateLayer { Id = "city", Text = "Bogotá", Style = FullStyle() });
        string captions = TitleEdits.AddSubtitleTrack(f.Ctx, "Subtítulos");
        string busy = TimelineEdits.AddTrack(f.Ctx, TrackKind.Video, 3, "Entrevista");
        string free = TimelineEdits.AddTrack(f.Ctx, TrackKind.Video, 4, "Rótulos");
        f.Add(busy, "interview", "m2", 0, 50, 85)
            .Add(free, "prior", "m1", 0, 55, 0)
            .Add(free, "next", "m1", 0, 10, 175);
        TimelineGap gap = Assert.Single(TimelineEdits.FindGaps(f.Sequence, [free]));
        Assert.Equal(Sec(4.8), gap.Duration);
        Assert.True(gap.Duration < f.Clip("bar").Duration);
        var history = new UndoStack(f.Project);
        string before = ProjectSerializer.Serialize(f.Project);
        SequenceEditCommand convert = Edits.ConvertTemplateToTitles("seq", "bar");

        history.Execute(convert);

        Assert.Equal(4, convert.CreatedIds.Count);
        string name = convert.CreatedIds[0], role = convert.CreatedIds[1], city = convert.CreatedIds[2], added = convert.CreatedIds[3];
        Assert.Equal(name, Assert.Single(f.Track("v1").Clips).Id);
        Assert.Empty(f.Track("v2").Clips);
        Assert.Empty(f.Track(captions).Clips);
        Assert.Equal("interview", Assert.Single(f.Track(busy).Clips).Id);
        Assert.Equal(["prior", role, "next"], f.Track(free).Clips.Select(c => c.Id));
        Assert.Equal((Sec(2.2), Sec(6.9)), (f.Clip(role).Start, f.Clip(role).End));
        Assert.Equal(city, Assert.Single(f.Track(added).Clips).Id);
        Assert.Equal(added, f.Sequence.VideoTracks[^1].Id);
        Assert.Equal("Bogotá", f.Clip(city).Generator!.Text);
        Assert.Empty(f.Clip(city).Effects);
        f.AssertValid();
        string after = ProjectSerializer.Serialize(f.Project);
        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
        Assert.True(history.Redo());
        Assert.Equal(after, ProjectSerializer.Serialize(f.Project));
    }

    [Fact]
    public void Split_inside_a_delayed_entry_does_not_create_an_invisible_title_or_restart_the_base_animation()
    {
        TrimFixture f = WithLowerThird();
        var history = new UndoStack(f.Project);
        SequenceEditCommand split = Edits.Split("seq", "bar", Sec(2.12));
        history.Execute(split);
        string right = Assert.Single(split.CreatedIds);
        SequenceEditCommand leftTitles = Edits.ConvertTemplateToTitles("seq", "bar");
        history.Execute(leftTitles);
        Clip left = f.Clip(Assert.Single(leftTitles.CreatedIds));
        Assert.Equal("Ana Ruiz", left.Generator!.Text);
        Assert.Equal(Sec(0.12), left.Duration);
        Assert.Equal(Sec(4.88), left.Generator.Edges.After);
        Assert.Empty(f.Track("v2").Clips);

        SequenceEditCommand rightTitles = Edits.ConvertTemplateToTitles("seq", right);
        history.Execute(rightTitles);
        Clip name = f.Clip(rightTitles.CreatedIds[0]);
        Clip role = f.Clip(rightTitles.CreatedIds[1]);
        Assert.Equal(left.End, name.Start);
        Assert.Equal(Sec(0.12), name.Generator!.Edges.Before);
        Assert.Equal(Sec(0), role.Generator!.Edges.Before);
        Assert.Equal((Sec(2.2), Sec(6.9)), (role.Start, role.End));
        Assert.Equal((Sec(0.2), Sec(4.9)), (role.SourceIn, role.SourceOut));
        Assert.Equal(-560, Assert.Single(role.Effects).Parameters["x"].Value);
        f.AssertValid();
        Assert.True(history.Undo());
        Assert.NotNull(f.Clip(right).Generator!.Template);
        Assert.Empty(f.Track("v2").Clips);
    }

    [Fact]
    public void Reduced_resolution_scales_layer_offsets_once_and_preserves_the_transform_curve_and_mask_targets()
    {
        TrimFixture f = WithLowerThird();
        f.Sequence.Width = 960;
        f.Sequence.Height = 540;
        var first = new Keyframe(Sec(1), 20, Interpolation.EaseIn) { SpatialOut = 14 };
        f.Clip("bar").Effects.Add(new EffectInstance
        {
            Id = "placement",
            Type = BuiltInEffects.Transform,
            Parameters =
            {
                ["x"] = new Parameter { Value = 30, Keyframes = [first, new(Sec(3), 40)] },
                ["y"] = new Parameter { Value = -10 },
            },
        });
        (string blur, string mask) = MaskEdits.AddZone(f.Ctx, "bar", ZoneEffect.Blur);
        MaskEdits.ApplyTrack(f.Ctx, "bar", mask,
            [new(Sec(1), 0.5, 0.5, 0.2, 0.3, 0), new(Sec(3), 0.5, 0.5, 0.4, 0.6, 0)], MaskTrackParts.Scale);
        var history = new UndoStack(f.Project);
        string before = ProjectSerializer.Serialize(f.Project);
        SequenceEditCommand convert = Edits.ConvertTemplateToTitles("seq", "bar");
        history.Execute(convert);

        Assert.Equal(2, convert.CreatedIds.Count);
        var ids = new HashSet<string> { "placement", blur, mask };
        foreach (string id in convert.CreatedIds)
        {
            Clip title = f.Clip(id);
            Assert.All(title.Effects, e => Assert.True(ids.Add(e.Id)));
            EffectInstance transform = Assert.Single(title.Effects, e => e.Type == BuiltInEffects.Transform);
            Assert.Equal(-250, transform.Parameters["x"].Value);
            Assert.Equal([first with { Value = -260 }, new Keyframe(Sec(3), -240)], transform.Parameters["x"].Keyframes);
            Assert.Equal(id == convert.CreatedIds[0] ? 180 : 215, transform.Parameters["y"].Value);
            EffectInstance localBlur = Assert.Single(title.Effects, e => e.Type == BuiltInEffects.Blur);
            EffectInstance localMask = Assert.Single(title.Effects, e => e.Type == BuiltInEffects.Mask);
            Assert.Equal(localBlur.Id, localMask.Options[BuiltInEffects.MaskOptions.Target]);
            Assert.Equal(0.3, localMask.Parameters[BuiltInEffects.MaskParameters.Width].Evaluate(Sec(2)), 8);
            Assert.Equal(0.45, localMask.Parameters[BuiltInEffects.MaskParameters.Height].Evaluate(Sec(2)), 8);
        }

        f.AssertValid();
        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
    }

    [Fact]
    public void A_template_between_two_titles_rejects_overlapping_or_unknown_transition_settings_atomically()
    {
        TrimFixture f = WithLowerThird().AddTitle("v1", "intro", 0, 50, 0).AddTitle("v1", "outro", 0, 125, 175);
        string entry = TransitionEdits.AddTransition(f.Ctx, "intro", BuiltInTransitions.Crossfade, Sec(1));
        TransitionEdits.SetAlignment(f.Ctx, entry, TransitionAlignment.Before);
        string exit = TransitionEdits.AddTransition(f.Ctx, "bar", BuiltInTransitions.Crossfade, Sec(5));
        TransitionEdits.SetAlignment(f.Ctx, exit, TransitionAlignment.Before);
        Assert.Equal(Sec(5), f.Track("v1").TransitionFrom("bar")!.Before);
        var history = new UndoStack(f.Project);
        string before = ProjectSerializer.Serialize(f.Project);

        Assert.Throws<EditException>(() => history.Execute(Edits.SetTransitionAlignment("seq", entry, TransitionAlignment.After)));
        Assert.Throws<EditException>(() => history.Execute(Edits.SetTransitionAlignment("seq", entry, (TransitionAlignment)999)));
        Assert.Throws<EditException>(() => history.Execute(Edits.SetTransitionCurve("seq", exit, (Interpolation)999)));

        Assert.False(history.CanUndo);
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
        f.AssertValid();
    }

    [Fact]
    public void Converting_an_overlay_preserves_the_voice_insert_chain_and_automation_through_save_and_undo()
    {
        var f = new TrimFixture().Add("v1", "shot", "m2", 0, 200, 0, "av").Add("a1", "voice", "m2", 0, 200, 0, "av");
        var history = new UndoStack(f.Project);
        Assert.Distinct(BuiltInEffects.AudioInserts);
        Assert.DoesNotContain(BuiltInEffects.Audio, BuiltInEffects.AudioInserts);
        foreach (string type in BuiltInEffects.AudioInserts)
        {
            EffectEdits.AddEffect(f.Ctx, "a1", type);
        }

        const string gain = BuiltInEffects.AudioParameters.GainDb;
        MixerEdits.WriteAutomation(f.Ctx, "a1", gain, [new(Sec(3), -8)], Sec(2), Sec(4));
        string[] chain = [BuiltInEffects.Audio, .. BuiltInEffects.AudioInserts];
        SequenceEditCommand insert = Edits.InsertTitle("seq", Sec(2), Sec(5), MakeTemplate("bar", 0, 5).Generator!);
        history.Execute(insert);
        string id = Assert.Single(insert.CreatedIds);
        string before = ProjectSerializer.Serialize(f.Project);
        history.Execute(Edits.ConvertTemplateToTitles("seq", id));

        Project reopened = ProjectSerializer.Deserialize(ProjectSerializer.Serialize(f.Project));
        Track voice = reopened.GetSequence("seq").GetTrack("a1");
        Assert.Equal(chain, voice.Effects.Select(effect => effect.Type));
        Assert.Equal(-8, voice.Effects[0].Parameters[gain].Evaluate(Sec(3)));
        Assert.Equal("av", Assert.Single(voice.Clips).LinkId);
        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
    }
}

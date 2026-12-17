using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Tests.Editing.Trimming;
using static Rodaje.Core.Tests.Editing.Trimming.TrimFixture;

namespace Rodaje.Core.Tests.Commands;

public sealed class ExtensionWorkflowCommandTests
{
    private const string Plugin = "prueba.halacion";

    private static TrimFixture WithExternalFilter()
    {
        var f = new TrimFixture().Add("v1", "original", "m1", 10, 50, 0);
        f.Clip("original").Effects.Add(new EffectInstance
        {
            Id = "filter",
            Type = Plugin,
            Options = { ["profile"] = "cine" },
            Parameters =
            {
                ["spread"] = new Parameter { Value = 2, Keyframes = [new(F(10), 2), new(F(30), 10)] },
            },
        });
        return f;
    }

    [Fact]
    public void Pasting_an_external_filter_maps_keys_to_the_shorter_shot_without_copying_tracking_data()
    {
        TrimFixture f = WithExternalFilter().Add("v1", "target", "m2", 60, 70, 40);
        f.Clip("original").Effects.Add(new EffectInstance { Id = "tracking", Type = BuiltInEffects.Track });
        f.Clip("target").Effects.Add(new EffectInstance { Id = "placement", Type = BuiltInEffects.Transform });
        ClipAttributes attributes = ClipAttributes.Capture(f.Sequence, "original");
        Assert.Equal("original", attributes.ClipId);
        f.Clip("original").Effects[0].Options["profile"] = "otro";
        var history = new UndoStack(f.Project);
        string before = ProjectSerializer.Serialize(f.Project);

        history.Execute(Edits.PasteAttributes("seq", ["target"], attributes, ClipAttributeKinds.Effects));

        Assert.Equal([BuiltInEffects.Transform, Plugin], f.Clip("target").Effects.Select(e => e.Type));
        EffectInstance copy = f.Clip("target").Effects[1];
        Assert.NotEqual("filter", copy.Id);
        Assert.Equal("cine", copy.Options["profile"]);
        Assert.Equal([new Keyframe(F(60), 2), new Keyframe(F(70), 6)], copy.Parameters["spread"].Keyframes);
        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
        Assert.True(history.Redo());
        Assert.Equal(copy.Id, f.Clip("target").Effects[1].Id);
        f.AssertValid();
    }

    [Fact]
    public void Cross_project_paste_remaps_only_matching_files_and_round_trips_an_uninstalled_filter()
    {
        TrimFixture source = WithExternalFilter().Add("v1", "other", "m2", 0, 25, 40);
        source.Project.GetMedia("m1").Path = "cine.mov";
        source.Project.GetMedia("m2").Path = "voz.mov";
        var target = new TrimFixture();
        target.Project.Id = "destino";
        target.Project.GetMedia("m1").Id = "local";
        target.Project.GetMedia("local").Path = "CINE.MOV";
        target.Project.GetMedia("m2").Path = "voz.mov";
        ClipClipboard captured = ClipClipboard.Capture(source.Sequence, ["original", "other"], project: source.Project)!;
        MediaResolution resolution = captured.ResolveMedia(target.Project);
        Assert.True(resolution.IsComplete);
        Assert.Equal("local", resolution.Renamed["m1"]);
        ClipClipboard mapped = captured.WithMediaRenamed(resolution.Renamed);
        Assert.Equal(["local", "m2"], mapped.Media.Select(m => m.Id));
        Assert.Equal(["m1", "m2"], captured.Media.Select(m => m.Id));

        var history = new UndoStack(target.Project);
        SequenceEditCommand paste = Edits.PasteClips("seq", mapped, F(5));
        history.Execute(paste);
        string clipId = paste.CreatedIds[0];
        target.AssertClip(clipId, 10, 50, 5);
        Assert.Equal("local", target.Clip(clipId).MediaId);
        Assert.Equal("m2", target.Clip(paste.CreatedIds[1]).MediaId);
        target.AssertValid();
        string saved = ProjectSerializer.Serialize(target.Project);
        Project reopened = ProjectSerializer.Deserialize(saved);
        EffectInstance filter = Assert.Single(reopened.GetSequence("seq").GetClip(clipId).Clip.Effects);
        Assert.NotEqual("filter", filter.Id);
        Assert.Equal(Plugin, filter.Type);
        Assert.Equal("cine", filter.Options["profile"]);
        Assert.Equal(6, filter.Parameters["spread"].Evaluate(F(20)), 8);
        Assert.True(history.Undo());
        Assert.Empty(target.Track("v1").Clips);
        Assert.True(history.Redo());
        Assert.Equal(saved, ProjectSerializer.Serialize(target.Project));
    }

    [Fact]
    public void An_invalid_extension_batch_preserves_the_existing_filter_and_undo_history()
    {
        TrimFixture f = WithExternalFilter();
        var history = new UndoStack(f.Project);
        string before = ProjectSerializer.Serialize(f.Project);
        SequenceEditCommand[] invalid =
        [
            Edits.AddEffect("seq", "v1", Plugin),
            Edits.AddEffect("seq", "original", BuiltInEffects.Speed),
            Edits.MoveKeyframes("seq", "original", "filter", "spread", [F(10), F(10)], F(2)),
            Edits.SetKeyframesInterpolation("seq", "original", "filter", "spread", [], Interpolation.Hold),
            Edits.ShiftGain("seq", new Dictionary<string, double> { ["a1"] = -8, ["v1"] = -10 }, "Nivelar pistas"),
        ];
        foreach (SequenceEditCommand command in invalid)
        {
            Assert.Throws<EditException>(() => history.Execute(command));
            Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
        }

        Assert.Throws<EditException>(() => EffectEdits.ReplaceKeyframes(f.Ctx, "original", "filter", "spread", []));
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
        Assert.False(history.CanUndo);
        f.AssertValid();
    }

    [Fact]
    public void Removing_a_sidechain_track_clears_the_bus_compressor_key_and_undo_restores_its_preset()
    {
        var f = new TrimFixture();
        string bus = MixerEdits.AddBus(f.Ctx, "Diálogo");
        string compressor = EffectEdits.AddEffect(f.Ctx, bus, BuiltInEffects.Compressor);
        var history = new UndoStack(f.Project);
        InsertPreset preset = InsertPresets.For(BuiltInEffects.Compressor)[0];
        history.Execute(Edits.ApplyInsertPreset("seq", bus, compressor, preset));
        const string key = BuiltInEffects.CompressorOptions.Sidechain;
        history.Execute(Edits.SetEffectOption("seq", bus, compressor, key, "a2"));
        string before = ProjectSerializer.Serialize(f.Project);

        history.Execute(Edits.DeleteTrack("seq", "a2"));

        EffectInstance Compressor() => Assert.Single(f.Sequence.FindBus(bus)!.Effects);
        Assert.False(Compressor().Options.ContainsKey(key));
        Assert.Equal(preset.Id, InsertPresets.Match(Compressor())?.Id);
        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(f.Project));
        Assert.Equal("a2", Compressor().Options[key]);
        Assert.True(history.Redo());
        Assert.False(Compressor().Options.ContainsKey(key));
        f.AssertValid();
    }
}

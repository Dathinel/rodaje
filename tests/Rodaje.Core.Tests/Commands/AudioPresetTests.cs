using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;
using static Rodaje.Core.Tests.Commands.CommandFixtures;
using K = Rodaje.Core.Model.BuiltInEffects.CompressorParameters;

namespace Rodaje.Core.Tests.Commands;

public sealed class AudioPresetTests
{
    private const string TrackId = "track-a1";

    [Theory]
    [InlineData(BuiltInEffects.Equalizer)]
    [InlineData(BuiltInEffects.GraphicEqualizer)]
    [InlineData(BuiltInEffects.Compressor)]
    [InlineData(BuiltInEffects.Gate)]
    [InlineData(BuiltInEffects.DeEsser)]
    [InlineData(BuiltInEffects.Saturation)]
    [InlineData(BuiltInEffects.Delay)]
    [InlineData(BuiltInEffects.Reverb)]
    [InlineData(BuiltInEffects.PitchShift)]
    [InlineData(BuiltInEffects.Limiter)]
    public void CadaPreajusteSeReconoceTrasReabrirYSeDeshaceSinAlterarOtrasInserciones(string type)
    {
        IReadOnlyList<InsertPreset> presets = InsertPresets.For(type);
        Assert.NotEmpty(presets);
        Assert.Distinct(presets.Select(p => p.Id));
        var stack = new UndoStack(Create());
        stack.Execute(Edits.AddEffect(SequenceId, TrackId, type));
        var add = Edits.AddEffect(SequenceId, TrackId, type);
        stack.Execute(add);
        string effectId = Assert.Single(add.CreatedIds);
        stack.Execute(Edits.SetEffectEnabled(SequenceId, TrackId, effectId, false));
        string before = ProjectSerializer.Serialize(stack.Project);
        foreach (InsertPreset preset in presets)
        {
            Assert.False(string.IsNullOrWhiteSpace(preset.Name));
            Assert.False(string.IsNullOrWhiteSpace(preset.Description));
            stack.Execute(Edits.ApplyInsertPreset(SequenceId, TrackId, effectId, preset));
            string after = ProjectSerializer.Serialize(stack.Project);
            Project reopened = ProjectSerializer.Deserialize(after, out int clamped);
            Assert.Equal(0, clamped);
            List<EffectInstance> inserts = Seq(reopened).GetTrack(TrackId).Effects;
            Assert.Empty(inserts[0].Parameters);
            Assert.Equal(effectId, inserts[1].Id);
            Assert.True(inserts[1].Enabled);
            Assert.Equal(preset.Id, InsertPresets.Match(inserts[1])?.Id);
            AssertValues(inserts[1], preset.Values);
            Assert.True(stack.Undo());
            Assert.Equal(before, ProjectSerializer.Serialize(stack.Project));
            Assert.True(stack.Redo());
            Assert.Equal(after, ProjectSerializer.Serialize(stack.Project));
            Assert.True(stack.Undo());
        }
    }

    [Fact]
    public void LasCadenasDeVozYMusicaSePuedenAplicarYQuitarEnLaMezcla()
    {
        Assert.Distinct(AudioPresets.All.Select(p => p.Id));
        Assert.Equal(AudioPresets.All.Select(p => p.Id), InsertPresets.For(BuiltInEffects.Compressor).Select(p => p.Id));
        foreach (AudioPreset preset in AudioPresets.All)
        {
            var stack = new UndoStack(Create());
            Assert.False(string.IsNullOrWhiteSpace(preset.Description));
            Assert.NotNull(preset.Compressor);
            if (preset.Equalizer is { } eq)
            {
                stack.Execute(Edits.SetEffectValues(SequenceId, SequenceId, BuiltInEffects.Equalizer, eq, preset.Name));
                AssertValues(Assert.Single(Seq(stack.Project).MasterEffects), eq);
            }

            string before = ProjectSerializer.Serialize(stack.Project);
            stack.Execute(Edits.SetEffectValues(SequenceId, SequenceId, BuiltInEffects.Compressor, preset.Compressor, preset.Name));
            Project reopened = ProjectSerializer.Deserialize(ProjectSerializer.Serialize(stack.Project));
            EffectInstance compressor = Seq(reopened).MasterEffects[^1];
            Assert.Equal(preset.Id, InsertPresets.Match(compressor)?.Id);
            AssertValues(compressor, preset.Compressor);
            stack.Execute(Edits.SetEffectValues(SequenceId, SequenceId, BuiltInEffects.Compressor, null, "Quitar compresor"));
            Assert.Equal(before, ProjectSerializer.Serialize(stack.Project));
        }
    }

    [Fact]
    public void LaAutomatizacionOUnCambioManualDejanDeCoincidirYSeRecuperanAlDeshacer()
    {
        var stack = new UndoStack(Create());
        List<EffectInstance> Effects() => Seq(stack.Project).GetTrack(TrackId).Effects;
        AudioPreset preset = AudioPresets.Podcast;
        stack.Execute(Edits.SetEffectValues(SequenceId, TrackId, BuiltInEffects.Compressor, preset.Compressor, preset.Name));
        EffectInstance effect = Assert.Single(Effects());
        Assert.Equal(preset.Id, InsertPresets.Match(effect)?.Id);
        stack.Execute(Edits.SetKeyframe(SequenceId, TrackId, effect.Id, K.Threshold, Time.Zero, effect.Parameters[K.Threshold].Value));
        Assert.Null(InsertPresets.Match(Assert.Single(Effects())));
        string automated = ProjectSerializer.Serialize(stack.Project);
        stack.Execute(Edits.SetEffectValues(SequenceId, TrackId, BuiltInEffects.Compressor, preset.Compressor, preset.Name));
        Assert.Equal(preset.Id, InsertPresets.Match(Assert.Single(Effects()))?.Id);
        Assert.True(stack.Undo());
        Assert.Equal(automated, ProjectSerializer.Serialize(stack.Project));
        Assert.True(stack.Undo());
        stack.Execute(Edits.SetParameter(SequenceId, TrackId, effect.Id, K.Mix, 43, Time.Zero));
        Assert.Null(InsertPresets.Match(Assert.Single(Effects())));
        Assert.True(stack.Undo());
        Assert.Equal(preset.Id, InsertPresets.Match(Assert.Single(Effects()))?.Id);
        Assert.Null(InsertPresets.Match(new EffectInstance { Type = "ajeno" }));
        Assert.Empty(InsertPresets.For("ajeno"));
    }

    [Fact]
    public void UnPreajusteInvalidoNoCreaNiVaciaEfectosAunqueSeApliqueDirectamente()
    {
        Project project = Create();
        var ctx = new EditContext(project, Seq(project), new SequentialIdGenerator());
        var invalid = new Dictionary<string, double> { [K.Ratio] = 5, ["ajeno"] = 0 };
        string original = ProjectSerializer.Serialize(project);
        Assert.Throws<EditException>(() => EffectEdits.SetEffectValues(ctx, TrackId, BuiltInEffects.Compressor, invalid));
        Assert.Equal(original, ProjectSerializer.Serialize(project));

        EffectEdits.SetEffectValues(ctx, TrackId, BuiltInEffects.Compressor, AudioPresets.Podcast.Compressor);
        string effectId = Assert.Single(Seq(project).GetTrack(TrackId).Effects).Id;
        EffectEdits.SetEffectEnabled(ctx, TrackId, effectId, false);
        original = ProjectSerializer.Serialize(project);
        Assert.Throws<EditException>(() => EffectEdits.ReplaceParameters(ctx, TrackId, effectId, invalid));
        Assert.Equal(original, ProjectSerializer.Serialize(project));
        invalid[K.Ratio] = double.NaN;
        Assert.Throws<EditException>(() => EffectEdits.ReplaceParameters(ctx, TrackId, effectId, invalid));
        Assert.Equal(original, ProjectSerializer.Serialize(project));
    }

    private static void AssertValues(EffectInstance effect, IReadOnlyDictionary<string, double> expected)
    {
        Assert.Equal(expected.Count, effect.Parameters.Count);
        foreach ((string name, double value) in expected)
        {
            Assert.Equal(value, effect.Parameters[name].Value);
            Assert.Empty(effect.Parameters[name].Keyframes);
        }
    }
}

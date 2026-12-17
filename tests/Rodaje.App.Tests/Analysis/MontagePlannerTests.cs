using Rodaje.Analysis;
using Rodaje.App.Services;
using Rodaje.App.Tests.Support;
using Rodaje.App.Views.Analysis;
using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.Analysis;

public sealed class MontagePlannerTests
{
    private static Time S(double seconds) => Time.FromSeconds(seconds);
    private static MontagePreset Preset(MontageStyle style) => MontagePreset.All.Single(p => p.Style == style);
    private static MontageSource Source(string name, double seconds, bool video = true, bool audio = true) =>
        new(new MediaRef
        {
            Name = name, Id = name, Path = name + ".mp4", Duration = S(seconds), HasAudio = audio, HasVideo = video,
            FrameRate = video ? new Rational(25, 1) : null, Width = video ? 1920 : 0, Height = video ? 1080 : 0, SampleRate = 48000, AudioChannels = 2,
        }, Time.Zero, S(seconds));
    private static MontageSignals Signals(double seconds = 120) => new(Source("Toma", seconds), [new(0, 2), new(13, 16), new(90, 100)],
        Enumerable.Repeat(-30.0, (int)(seconds * 4)).ToArray(), [], 0.5, [], "Prueba");
    private static Project Build(params MediaRef[] media) => new()
    {
        Id = "proyecto", Name = "Diario", Media = [.. media],
        Sequences = [new Sequence { Id = "principal", Name = "Principal", VideoTracks = [new Track { Id = "v1", Kind = TrackKind.Video }] }],
    };

    [Fact]
    public void LaReaccionDelPublicoConservaElPlanteamientoYUnMargenAntesDelSiguienteChiste()
    {
        var words = Enumerable.Range(0, 66).Select(i =>
        {
            double t = i < 30 ? i * 0.5 : 18 + ((i - 30) * 0.5);
            return new SpeechWord(S(t), S(t + 0.5), i == 29 ? "¿Ahora?»" : i % 10 == 9 ? "fin." : "frase");
        }).ToArray();
        var signal = Signals(36) with
        {
            Sound = Enumerable.Range(0, 144).Select(i => i is >= 60 and < 69 ? -26d : -48d).ToArray(),
            Transcript = [new(S(0), S(36), "Anécdota", words)],
        };
        var setup = new MontageCut(signal, 5, 15, 0.75, "Primera") { PeakTime = 13 };
        var later = new MontageCut(signal, 18, 28, 0.8, "Otra") { PeakTime = 25 };
        var passage = Assert.Single(MontagePlanner.Select(Preset(MontageStyle.Comedy), [signal], [setup, later], 16, []));
        Assert.Equal(0, passage.Start);
        Assert.InRange(passage.End, 16.5, 17.9);
        Assert.EndsWith("¿Ahora?»", MontagePlanner.Excerpt(passage), StringComparison.Ordinal);
    }

    [Fact]
    public void UnCortoHabladoConservaLaFraseEnOrdenYNoParteLosSubtitulosEnCuatroLineas()
    {
        var words = Enumerable.Range(0, 80).Select(i =>
            new SpeechWord(S(i * 0.5), S((i + 1) * 0.5), i % 10 == 9 ? "termina." : "palabra")).ToArray();
        var signal = Signals(40) with { Transcript = [new(S(0), S(40), "Relato", words)] };
        var preset = Preset(MontageStyle.Short);
        var earlier = new MontageCut(signal, 2, 8, 0.5, "A") { PeakTime = 4 };
        var hook = new MontageCut(signal, 21, 27, 0.6, "B") { PeakTime = 23 };
        var cuts = MontagePlanner.Select(preset, [signal], [earlier, hook], 15, [hook, earlier]);
        var passage = Assert.Single(cuts);
        Assert.Equal(20, passage.Start);
        Assert.Equal(35, passage.End);
        var project = Build(signal.Source.Media);
        var sequence = MontageBuilder.Build(project, project.Sequences[0], new(preset, 15, 1, true, true, true) { RaiseCaptions = true },
            cuts, [], CancellationToken.None);
        Assert.All(sequence.VideoTracks.Single(t => t.Role == TrackRoles.Subtitles).Clips, clip =>
            Assert.Equal(0.15 * sequence.Height, clip.Effects.Single(fx => fx.Type == BuiltInEffects.Transform)
                .Parameters[BuiltInEffects.TransformParameters.Y].Value));
        var captions = SubtitleEdits.CuesOf(Assert.Single(sequence.VideoTracks, t => t.Role == TrackRoles.Subtitles));
        Assert.NotEmpty(captions);
        Assert.All(captions, cue =>
        {
            string[] lines = cue.Text.Split('\n');
            Assert.InRange(lines.Length, 1, 2);
            Assert.All(lines, line => Assert.InRange(line.Length, 1, 22));
        });
        Assert.Equal(30, captions.Sum(c => c.Text.Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries).Length));
    }

    [Fact]
    public void UnResumenRespetaLasFrasesSinRepetirPalabrasAlUnirDosMomentos()
    {
        var words = Enumerable.Range(0, 60).Select(i =>
            new SpeechWord(S(i * 0.5), S((i + 1) * 0.5), i % 10 == 9 ? "fin." : "palabra")).ToArray();
        var signal = Signals(30) with { Transcript = [new(S(0), S(30), "Resumen", words)], Speech = [] };
        var a = new MontageCut(signal, 3, 14, 0.7, "Primera") { PeakTime = 8 };
        var b = new MontageCut(signal, 16, 26, 0.6, "Segunda") { PeakTime = 21 };
        var selected = Assert.Single(MontagePlanner.Select(Preset(MontageStyle.Highlights), [signal], [a, b], 21, []));
        Assert.Equal(5, selected.Start);
        Assert.Equal(25, selected.End);
        Assert.Equal(40, MontagePlanner.Excerpt(selected).Split(' ').Length);
    }

    [Fact]
    public void SiLaFraseAnteriorNoCabeElResumenEmpiezaEnLaSiguiente()
    {
        var words = new SpeechWord[]
        {
            new(S(0), S(5), "Uno."), new(S(5), S(13), "Dos."), new(S(13), S(21), "Tres."), new(S(21), S(26), "Cuatro."),
        };
        var input = Signals(26) with { Transcript = [new(S(0), S(26), "Turnos", words)] };
        var cuts = new List<MontageCut> { new(input, 8.9, 18.4, 1, "Voz") { PeakTime = 14 } };
        MontageDialogue.AlignHighlights(cuts, 10);
        Assert.Equal("Tres.", MontagePlanner.Excerpt(Assert.Single(cuts)));
    }

    [Fact]
    public void SiLaPuntuacionSeRetrasaUnPocoElResumenCortaAntesDeLaVozSiguiente()
    {
        var signal = Signals(18) with
        {
            Speech = [new(0, 9.45), new(9.84, 14)],
            Transcript = [new(S(0), S(14), "Uno. Dos.", [new(S(0), S(10), "Uno."), new(S(10), S(14), "Dos.")])],
        };
        var cuts = new List<MontageCut> { new(signal, 0, 10, 1, "Voz") { PeakTime = 5 } };
        MontageDialogue.AlignHighlights(cuts, 10);
        Assert.InRange(cuts[0].End, 9.46, 9.83);
        Assert.Equal("Uno.", MontagePlanner.Excerpt(cuts[0]));
    }

    [Fact]
    public void ViajesPermiteRellenarYSuavizaElMotorSinAmplificarElViento()
    {
        var input = Signals(8) with { Sound = [.. Enumerable.Repeat(-44d, 16), .. Enumerable.Repeat(-19d, 16)] };
        var project = Build(input.Source.Media);
        var original = project.Sequences[0];
        (original.Width, original.Height) = (1080, 1920);
        Sequence Draft(bool fill) => MontageBuilder.Build(project, original, new(Preset(MontageStyle.Travel), 15, 1, false, fill, false),
            [new(input, 0, 4, 1, "Valle"), new(input, 4, 8, 1, "Lancha")], [], CancellationToken.None);
        var result = Draft(true);
        Assert.Empty(ModelValidator.Validate(new Project { Id = "viaje", Media = project.Media, Sequences = [result] }));
        Assert.All(result.VideoTracks[0].Clips, c => Assert.True(Assert.Single(c.Effects).Parameters[BuiltInEffects.TransformParameters.Scale].Value > 3));
        Assert.All(Draft(false).VideoTracks[0].Clips, c => Assert.Empty(c.Effects));
        var sound = result.AudioTracks[0].Clips;
        Assert.Equal(0, sound[0].Effects[0].Parameters[BuiltInEffects.AudioParameters.GainDb].Value);
        Assert.Equal(-7, sound[1].Effects[0].Parameters[BuiltInEffects.AudioParameters.GainDb].Value);
        Assert.Equal(0.14, sound[1].Effects[0].Parameters[BuiltInEffects.AudioParameters.FadeIn].Value);
    }

    [Fact]
    public void UnaJugadaConUnaInterrupcionMuyCortaSeVeSeguida()
    {
        var signal = Signals() with { Speech = [] };
        var a = new MontageCut(signal, 8.55, 23.55, 0.7, "Primera");
        var b = new MontageCut(signal, 25.55, 40.55, 0.8, "Segunda");
        var c = new MontageCut(signal, 108, 119, 0.6, "Última");
        var selected = MontagePlanner.Select(Preset(MontageStyle.Gameplay), [signal], [a, b, c], 45, []);
        Assert.Equal(2, selected.Count);
        Assert.Equal(a.Start, selected[0].Start);
        Assert.Equal(b.End, selected[0].End);
        Assert.Equal(c, selected[1]);
    }

    [Fact]
    public void QwenRecibeElRemateSinRomperEmojis()
    {
        string opening = new('a', 109), ending = new('b', 109);
        string text = opening + "🙂" + ending;
        Assert.Equal(opening, MontageDialogue.Excerpt(text, MontageStyle.Short));
        Assert.Equal(ending, MontageDialogue.Excerpt(text, MontageStyle.Comedy));
    }

    [Fact]
    public void LaRevisionAvisaSiSeConservaSoloLaJugadaSinPalabras()
    {
        var input = Signals() with { Transcript = [new(S(1), S(2), "gol")] };
        var project = Build(input.Source.Media);
        var spoken = new MontageCut(input, 0, 6, 0.5, "Reacción");
        var silent = new MontageCut(input, 25, 31, 0.48, "Jugada");
        var plan = new MontagePlan([spoken, silent], "Transcripción", []);
        Sequence Draft(MontageCut cut) => MontageBuilder.Build(project, project.Sequences[0],
            new(Preset(MontageStyle.Short), 6, 1, true, true, false), [cut], [], CancellationToken.None);
        Sequence draft = Draft(silent);
        Assert.Same(plan, plan.CheckCaptions(draft, requested: false));
        Assert.Same(plan, plan.CheckCaptions(Draft(spoken), requested: true));
        var warning = plan.CheckCaptions(draft, requested: true);
        Assert.Equal(MontagePlan.MissingCaptions, Assert.Single(warning.Warnings));
        Assert.Same(warning, warning.CheckCaptions(draft, requested: true));
    }

    [Fact]
    public void UnCambioEnElSegundoCuatroSeLocalizaDentroDelIntervaloLargo()
    {
        var motion = MontageAnalysis.Measure(14400, false, at => [(byte)(at < 8 ? 10 : 240)], _ => { });
        Assert.True(motion[7] > 0.8);
        Assert.Equal(0, motion[24]);
        var input = Signals(7200) with { Motion = motion, Speech = [] };
        var best = MontagePlanner.Candidates(Preset(MontageStyle.Short), input, 1)[0];
        Assert.InRange(4, best.Start, best.End);
    }

    [Fact]
    public void UnaReaccionCentralDejaContextoAUnLadoYOtro()
    {
        var input = Signals(16) with { Speech = [], Motion = [.. Enumerable.Repeat(0d, 16), 0.9] };
        var cuts = MontagePlanner.Candidates(Preset(MontageStyle.Short), input, 1);
        Assert.Equal(3, cuts.Count);
        Assert.InRange(8, cuts[0].Start, cuts[0].End);
        Assert.Equal(16, cuts.Sum(c => c.Length), 5);
    }

    [Fact]
    public void UnParrafoNoObligaAMantenerUnSilencioYNuncaSeEnvianFrasesDeOtroCorte()
    {
        MontageSignals input = Signals() with
        {
            Speech = [],
            Transcript = [new(S(0), S(31), "hola adiós", [new(S(0), S(1), "hola"), new(S(30), S(31), "adiós")])],
        };
        var candidates = MontagePlanner.Candidates(Preset(MontageStyle.Vlog), input, 1);
        Assert.Equal(2, candidates.Count);
        Assert.Equal("hola", MontagePlanner.Excerpt(candidates[0]));
        Assert.Equal("adiós", MontagePlanner.Excerpt(candidates[1]));
        Assert.InRange(candidates.Sum(c => c.Length), 2, 3);
    }

    [Fact]
    public void UnaJugadaAlFinalDeUnClipCortoCuenta()
    {
        var input = Signals(12) with { Speech = [], Motion = [.. Enumerable.Repeat(0d, 20), 0.4, 0, 0, 0] };
        var cut = Assert.Single(MontagePlanner.Candidates(Preset(MontageStyle.Gameplay), input, 1));
        Assert.True(cut.Score >= 0.5);
        Assert.Equal("Actividad en pantalla", cut.Reason);
    }

    [Fact]
    public void UnaGuiaMantieneLaAccionSinVozEnOrdenYRecortaLaEspera()
    {
        var input = Signals() with { Motion = [.. Enumerable.Repeat(0d, 100), 0.4] };
        var candidates = MontagePlanner.Candidates(Preset(MontageStyle.Walkthrough), input, 1);
        Assert.Contains(candidates, c => c.Start < 50 && c.End > 50);
        Assert.DoesNotContain(candidates, c => c.Start < 70 && c.End > 70);
        Assert.Equal(candidates.OrderBy(c => c.Start), candidates);
        Assert.All(input.Speech, r => Assert.Contains(candidates, c => c.Start <= r.Start && c.End >= r.End));
    }

    [Fact]
    public void LaNarracionSeCubreSinHuecosNiAudioDeApoyoInclusoCuandoElMaterialEsCorto()
    {
        var narration = Source("Locución", 16.037, video: false);
        var city = Source("Ciudad", 1.5);
        var sky = Source("Cielo", 3);
        var project = Build(narration.Media, city.Media, sky.Media);
        var input = Signals(16) with { Source = narration, Transcript = [new(S(0), S(1), "Cielo")] };
        var preset = Preset(MontageStyle.Narration);
        var cuts = MontagePlanner.Candidates(preset, input, 1);
        var result = MontageBuilder.Build(project, project.Sequences[0], new(preset, 0, 1, false, false, false),
            cuts, [city, sky], CancellationToken.None);
        var audio = Assert.Single(result.AudioTracks[0].Clips);
        Assert.Equal(narration.Media.Id, audio.MediaId);
        var video = result.VideoTracks[0].Clips;
        Assert.Equal(sky.Media.Id, video[0].MediaId);
        Assert.Equal(narration.Out, video[^1].End);
        Assert.Equal(narration.Out, audio.End);
        Assert.Equal(video.SkipLast(1).Select(c => c.End), video.Skip(1).Select(c => c.Start));
        Assert.All(video, c => Assert.True(c.SourceOut <= project.GetMedia(c.MediaId).Duration));
        new AddSequenceCommand(result).Apply(project);
        Assert.Empty(ModelValidator.Validate(project));
    }

    [Fact]
    public void ElRankingEligeElInicioVerticalYElResumenConservaLaCronologia()
    {
        var input = Signals() with { Speech = [] };
        var a = new MontageCut(input, 0, 6, 0.5, "Primera");
        var b = new MontageCut(input, 25, 31, 0.48, "Segunda");
        Assert.Equal([25d, 0d], MontagePlanner.Select(Preset(MontageStyle.Short), [input], [a, b], 12, [b, a]).Select(c => c.Start));
        Assert.Equal([0d, 25d], MontagePlanner.Select(Preset(MontageStyle.Highlights), [input], [a, b], 12, [b, a]).Select(c => c.Start));
        Assert.Equal(25, Assert.Single(MontagePlanner.Select(Preset(MontageStyle.Comedy), [input], [a, b], 6, [b, a])).Start);
    }

    [Fact]
    public void SeleccionarAudioYVideoEnlazadosCuentaUnaVezYRespetaLasMarcas()
    {
        var project = Build(Source("Toma", 32).Media);
        var seq = project.Sequences[0];
        var clip = new Clip { Id = "v", MediaId = "Toma", SourceIn = S(5), SourceOut = S(17), LinkId = "par" };
        var sound = clip.Clone();
        sound.Id = "a";
        seq.VideoTracks[0].Clips.Add(clip);
        seq.AudioTracks.Add(new Track { Kind = TrackKind.Audio, Clips = [sound] });
        var selection = MontageInputs.Selected(project, seq, ["v", "a"]);
        Assert.Equal(12, Assert.Single(selection).Seconds);
        Assert.Equal(S(5), selection[0].In);
        var library = MontageInputs.Library(project);
        Assert.Equal(32, library[0].Seconds);
        Assert.Equal(12, MontageInputs.Choices(MontageStyle.Vlog, selection, library)[0].Sources[0].Seconds);
    }

    [Fact]
    public void OchoEstilosCreanSecuenciasValidasReabriblesSinModificarElMontajeBase()
    {
        Assert.Equal(8, MontagePreset.All.Select(p => p.Style).Distinct().Count());
        foreach (var preset in MontagePreset.All)
        {
            var input = Signals();
            var support = Source("Apoyo", 40);
            var project = Build(input.Source.Media, support.Media);
            var original = ProjectSerializer.Serialize(project);
            var cuts = MontagePlanner.Select(preset, [input], MontagePlanner.Candidates(preset, input, 1), preset.TargetSeconds, []);
            Assert.NotEmpty(cuts);
            Sequence sequence = MontageBuilder.Build(project, project.Sequences[0], new(preset, preset.TargetSeconds, 1, false, true, false),
                cuts, [support], CancellationToken.None);
            Assert.Equal(original, ProjectSerializer.Serialize(project));
            var command = new AddSequenceCommand(sequence);
            command.Apply(project);
            Assert.Empty(ModelValidator.Validate(project));
            var reopened = ProjectSerializer.Deserialize(ProjectSerializer.Serialize(project));
            Assert.Equal(sequence.Duration, reopened.GetSequence(sequence.Id).Duration);
            Assert.Equal(sequence.Duration, sequence.AudioTracks[0].Clips[^1].End);
            if (preset.Style == MontageStyle.Short) Assert.Equal((1080, 1920), (sequence.Width, sequence.Height));
            command.Revert(project);
            Assert.Equal(original, ProjectSerializer.Serialize(project));
        }
    }

    [Fact]
    public void NoAceptaUnAnalisisObsoletoYDeshacerVuelveAlOriginal() => UiThread.Run(() =>
    {
        var session = new EditorSession(new FakePlayback(), new FakeProber(), new FakeDialogs(), new SequentialIdGenerator());
        var input = Signals();
        string id = session.SequenceId;
        Assert.True(session.Execute(new AddMediaCommand(input.Source.Media)));
        var original = ProjectSerializer.Serialize(session.Project);
        var preset = Preset(MontageStyle.Vlog);
        var draft = MontageBuilder.Build(session.Project, session.Sequence, new(preset, 0, 1, false, false, false),
            MontagePlanner.Candidates(preset, input, 1), [], CancellationToken.None);
        Assert.False(session.AddMontage(draft, session.EditVersion - 1, id));
        Assert.True(session.AddMontage(draft, session.EditVersion, id));
        Assert.Equal(draft.Id, session.SequenceId);
        Assert.True(session.OpenMontage(id));
        Assert.True(session.OpenMontage(draft.Id));
        Assert.True(session.Undo());
        Assert.Equal(id, session.SequenceId);
        Assert.Equal(original, ProjectSerializer.Serialize(session.Project));
        return Task.CompletedTask;
    });

    [Fact]
    public async Task CancelarAntesDeDecodificarNoCreaUnaSecuencia()
    {
        var input = Signals();
        var project = Build(input.Source.Media);
        var options = new MontageOptions(Preset(MontageStyle.Gameplay), 30, 1, false, false, false);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MontageAnalysis.PlanAsync(project, [input.Source],
            options, null, null, new CancellationToken(true)));
        Assert.Single(project.Sequences);
    }
}

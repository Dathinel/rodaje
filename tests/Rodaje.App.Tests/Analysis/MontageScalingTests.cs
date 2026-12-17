using System.Collections;
using Rodaje.App.Views.Analysis;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.Analysis;

public sealed class MontageScalingTests
{
    private static Time S(double seconds) => Time.FromSeconds(seconds);

    private static MontageSource Source(string id, double seconds, bool video = true) => new(new MediaRef
    {
        Id = id, Name = id, Path = id + (video ? ".mp4" : ".wav"), Duration = S(seconds),
        HasVideo = video, Width = video ? 1280 : 0, Height = video ? 720 : 0, FrameRate = video ? Rational.Fps30 : null,
        HasAudio = true, SampleRate = 48000, AudioChannels = 2,
    }, Time.Zero, S(seconds));

    private static MontageSignals Signals(MontageSource source, IReadOnlyList<SpeechSegment> lines) =>
        new(source, [], [], [], 0.5, lines, "Prueba");

    private static Sequence Build(MontageStyle style, MontageSignals signal, IReadOnlyList<MontageCut> cuts,
        params MontageSource[] support)
    {
        var original = new Sequence { Id = "principal", Name = "Principal", FrameRate = Rational.Fps30 };
        var project = new Project
        {
            Id = "proyecto", Name = "Montaje", Sequences = [original],
            Media = [signal.Source.Media, .. support.Select(s => s.Media)],
        };
        var preset = MontagePreset.All.Single(p => p.Style == style);
        return MontageBuilder.Build(project, original, new(preset, 0, 1, style == MontageStyle.Short, false, false),
            cuts, support, CancellationToken.None);
    }

    [Fact]
    public void SeleccionMasivaRespetaElOrdenDeEmpateYElRecorteDelPrimerEnlace()
    {
        var video = new Track { Id = "v", Kind = TrackKind.Video };
        var audio = new Track { Id = "a", Kind = TrackKind.Audio };
        var sequence = new Sequence { Id = "s", VideoTracks = [video], AudioTracks = [audio] };
        var project = new Project { Sequences = [sequence] };
        const int count = 10_000;
        for (int i = 0; i < count; i++)
        {
            project.Media.Add(Source($"toma{i}", 4).Media);
            video.Clips.Add(new Clip { Id = $"v{i}", MediaId = $"toma{i}", Start = S(i), SourceOut = S(1) });
        }

        video.Clips[0].LinkId = "par";
        video.Clips[^1].Enabled = false;
        audio.Clips.Add(new Clip { Id = "a0", MediaId = "toma0", LinkId = "par", SourceIn = S(2), SourceOut = S(3) });
        string[] ids = ["a0", "ausente", .. video.Clips.Select(c => c.Id).Reverse(), "v3"];
        var selected = MontageInputs.Selected(project, sequence, ids);
        Assert.Equal(S(2), selected[0].In);
        Assert.Equal(project.Media.SkipLast(1), selected.Select(s => s.Media));
        Assert.Equal(MontageInputs.Selected(project, sequence, ["a0", "v0"])[0], selected[0]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CortesFueraDeOrdenSoloRecorrenUnaVezElTextoCompleto(bool oneParagraph)
    {
        const int length = 10_000;
        var data = Enumerable.Range(0, length).Select(i => new SpeechWord(S(i), S(i + 1), $"texto{i}")).ToArray();
        var words = new Counted<SpeechWord>(data);
        var lines = new Counted<SpeechSegment>(oneParagraph
            ? [new(Time.Zero, S(length), "Párrafo", words)]
            : [.. data.Select(w => new SpeechSegment(w.Start, w.End, w.Text, [w]))]);
        var input = Signals(Source("entrevista", length), lines);
        int[] order = [.. Enumerable.Range(0, 40).Select(i => i % 2 == 0 ? length - 1 - i : i)];
        var cuts = order.Select(i => new MontageCut(input, i, i + 1, 1, "Corte")).ToList();
        Sequence result = Build(MontageStyle.Short, input, cuts);
        var subtitles = Assert.Single(result.VideoTracks, t => t.Role == TrackRoles.Subtitles);
        Assert.Equal(order.Select(i => data[i].Text), subtitles.Clips.Select(c => c.Generator!.Text));
        Assert.Equal(S(cuts.Count), result.Duration);
        // Cuenta accesos en vez de medir el reloj de la máquina de pruebas.
        Assert.InRange(lines.Reads + words.Reads, 0, length + cuts.Count * 5);
    }

    [Fact]
    public void UnFinalLargoSeConservaAunqueLasPalabrasSiguientesTerminenAntes()
    {
        SpeechWord[] words = [new(S(0), S(30), "sigue"), .. Enumerable.Range(1, 20)
            .Select(i => new SpeechWord(S(i), S(i + 1), "antes"))];
        var input = Signals(Source("solape", 30), [new(S(0), S(30), "Párrafo", words)]);
        Sequence result = Build(MontageStyle.Short, input, [new(input, 25, 27, 1, "Final")]);
        var subtitles = Assert.Single(result.VideoTracks, t => t.Role == TrackRoles.Subtitles);
        Assert.Equal("sigue", Assert.Single(subtitles.Clips).Generator!.Text);
    }

    [Theory]
    [InlineData(6.01, false)]
    [InlineData(6.02, true)]
    public void ElAjusteAlFotogramaNoRepiteLaPalabraDelCorteVecino(double boundary, bool reverse)
    {
        // A 30 fps, 6,01 s se redondea hacia atrás y 6,02 s hacia delante.
        var input = Signals(Source("charla", 12), [new(S(5.7), S(6.4), "uno dos",
            [new(S(5.7), S(boundary), "uno"), new(S(boundary), S(6.4), "dos")])]);
        MontageCut[] cuts = [new(input, 0, boundary, 1, "Inicio"), new(input, boundary, 12, 1, "Final")];
        if (reverse) Array.Reverse(cuts);
        Sequence result = Build(MontageStyle.Short, input, cuts);
        var subtitles = Assert.Single(result.VideoTracks, t => t.Role == TrackRoles.Subtitles);
        string[] expected = reverse ? ["dos", "uno"] : ["uno", "dos"];
        Assert.Equal(expected, subtitles.Clips.Select(c => c.Generator!.Text));
        Assert.Equal(expected, subtitles.Clips.SelectMany(c => c.Generator!.Words!).Select(w => w.Text));
        Assert.Equal(S(12), result.Duration);
    }

    [Fact]
    public void LaNarracionSoloPremiaLosApoyosQueSeMencionanEnEseTramo()
    {
        var input = Signals(Source("voz", 9.017, video: false),
            [new(S(0), S(9), "bosque ciudad", [new(S(0), S(2), "bosque"), new(S(6), S(9), "ciudad")])]);
        Sequence result = Build(MontageStyle.Narration, input, [new(input, 0, 9.017, 1, "Voz")],
            Source("01-Ciudad", 12), Source("02_Bosque", 12), Source("Costa", 12));
        var clips = result.VideoTracks[0].Clips;
        Assert.Equal(["02_Bosque", "01-Ciudad"], clips.Select(c => c.MediaId));
        Assert.Equal(clips[0].End, clips[1].Start);
        Assert.Equal(input.Source.Out, clips[^1].End);
    }

    [Theory]
    [InlineData(0.001, 1)]
    [InlineData(2500, 5000)]
    public void LaCoberturaLlegaHastaElUltimoTickYRespetaElLimiteDePlanos(double seconds, int count)
    {
        var input = Signals(Source("voz", seconds, video: false), []);
        Sequence result = Build(MontageStyle.Narration, input, [new(input, 0, seconds, 1, "Voz")], Source("apoyo", 0.5));
        var clips = result.VideoTracks[0].Clips;
        Assert.Equal(count, clips.Count);
        Assert.Equal(input.Source.Out, clips[^1].End);
        Assert.Equal(input.Source.Out, Assert.Single(result.AudioTracks[0].Clips).End);
    }

    [Fact]
    public void SinTranscripcionRotaApoyosCortosYRecortaSoloElUltimo()
    {
        var input = Signals(Source("voz", 5.2, video: false), []);
        Sequence result = Build(MontageStyle.Narration, input, [new(input, 0, 5.2, 1, "Voz")],
            Source("A", 1), Source("B", 1), Source("C", 1));
        var clips = result.VideoTracks[0].Clips;
        Assert.Equal(["A", "B", "C", "A", "B", "C"], clips.Select(c => c.MediaId));
        Assert.Equal(S(0.2), clips[^1].SourceOut);
        Assert.Equal(input.Source.Out, clips[^1].End);
    }

    [Fact]
    public void UnaNarracionQueNecesitaMasDeCincoMilPlanosSeRechazaSinTruncarla()
    {
        var input = Signals(Source("voz", 2500.001, video: false), []);
        Assert.Throws<EditException>(() => Build(MontageStyle.Narration, input,
            [new(input, 0, 2500.001, 1, "Voz")], Source("apoyo", 0.5)));
    }

    private sealed class Counted<T>(T[] values) : IReadOnlyList<T>
    {
        public int Reads { get; private set; }
        public int Count => values.Length;
        public T this[int index]
        {
            get
            {
                Reads++;
                return values[index];
            }
        }

        public IEnumerator<T> GetEnumerator()
        {
            for (int i = 0; i < Count; i++) yield return this[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

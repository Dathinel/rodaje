using System.Diagnostics;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Engine.Tests.Support;
using Rodaje.Engine.Timeline;
using Xunit.Abstractions;
using static Rodaje.Engine.Tests.Support.Seconds;

namespace Rodaje.Engine.Tests.Timeline;

/// <summary>Coste de una edición en secuencias largas. No abre decodificadores ni necesita archivos.</summary>
public sealed class TimelineScalingTests(ITestOutputHelper output)
{
    private static TimelineBuilder SequenceOf(int count, bool transitions)
    {
        var builder = new TimelineBuilder(1, 1);
        for (int i = 0; i < count; i++)
        {
            string media = $"m{i}";
            builder.AddMedia(media, Rational.Fps30, 150);
            foreach (Track track in builder.Sequence.AllTracks)
            {
                string id = $"{track.Id}-{i}";
                if (transitions && i > 0)
                {
                    track.Transitions.Add(new TransitionInstance
                    {
                        Id = $"t-{id}", Type = BuiltInTransitions.Crossfade, From = track.Clips[^1].Id, To = id, Duration = S(0.5),
                    });
                }

                track.Clips.Add(new Clip { Id = id, Start = S(i), SourceIn = S(1), SourceOut = S(2), MediaId = media });
            }
        }

        return builder;
    }

    [Fact]
    public void Un_mismo_corte_en_imagen_y_sonido_aun_con_transiciones_fuera_de_orden()
    {
        TimelineBuilder b = SequenceOf(6, transitions: true);
        foreach (Track track in b.Sequence.AllTracks)
        {
            track.Clips[3].Enabled = false;
            track.Transitions[0].Alignment = TransitionAlignment.After;
            track.Transitions[0].Duration = S(0.75);
            track.Transitions[1].Alignment = TransitionAlignment.Before;
            track.Transitions[1].Duration = S(0.75); // Solo cabe 0,25 tras la anterior.
            track.Transitions.Reverse();
            track.Clips.Reverse();
            TransitionInstance invalid = track.Transitions[^1].Clone();
            invalid.To = "ausente";
            track.Transitions.Insert(0, invalid);
            TransitionInstance duplicate = track.Transitions[^1].Clone();
            duplicate.Duration = S(0.1);
            track.Transitions.Add(duplicate);
        }

        TimelinePlan plan = b.Plan();
        VideoLayerPlan video = plan.Layers[0];
        IReadOnlyList<AudioClipPlan> audio = plan.Audio.Tracks[0].Clips;
        Assert.Equal(5, video.Clips.Count);
        Assert.Equal(5, audio.Count);
        Assert.Equal(3, video.Companion!.Clips.Count);
        Assert.Null(video.Clips[2].Outgoing);
        Assert.True(audio[2].Gain!.CrossOut.IsNone);
        Assert.True(audio[3].Gain!.CrossIn.IsNone);
        CheckCut(0, 0, S(1), S(1.75));
        CheckCut(1, 1, S(1.75), S(2));
        CheckCut(3, 2, S(4.75), S(5.25));

        void CheckCut(int from, int incoming, Time start, Time end)
        {
            TransitionPlan transition = video.Clips[from].Outgoing!;
            Assert.Equal((start, end), (transition.Start, transition.End));
            VideoClipPlan other = video.Companion.Clips[incoming];
            Assert.Equal((start, end, transition.ToClipId), (other.Start, other.End, other.ClipId));
            Fade fade = audio[from].Gain!.CrossOut;
            Assert.Equal((start.ToSamples(48_000), end.ToSamples(48_000)), (fade.Start, fade.End));
            Assert.Equal(fade with { Out = false }, audio[from + 1].Gain!.CrossIn);
        }
    }

    [Fact]
    public void La_validacion_detecta_el_solape_y_actualiza_los_medios_tras_una_edicion()
    {
        TimelineBuilder b = SequenceOf(3, transitions: true);
        Track track = b.Sequence.VideoTracks[0];
        track.Transitions[0].Alignment = TransitionAlignment.After;
        track.Transitions[0].Duration = S(0.9);
        track.Transitions.Reverse();
        Assert.Contains("se pisa", Assert.Single(ModelValidator.Validate(b.Project)), StringComparison.Ordinal);
        track.Transitions[1].Duration = S(0.75);
        Assert.Empty(ModelValidator.Validate(b.Project));
        b.Project.Media[0].HasAudio = false;
        Assert.Contains("sonido", Assert.Single(ModelValidator.ValidateSequence(b.Project, b.Sequence)), StringComparison.Ordinal);
    }

    [Trait("Categoria", "Rendimiento")]
    [Theory]
    [InlineData(200)]
    [InlineData(2000)]
    public void Medir_aplicar_duracion_a_la_pista(int count)
    {
        TimelineBuilder b = SequenceOf(count, transitions: true);
        var ctx = new EditContext(b.Project, b.Sequence, new SequentialIdGenerator());
        Track track = b.Sequence.VideoTracks[0];
        string[] ids = [.. track.Transitions.Select(t => t.Id)];
        Time duration = S(0.25);
        TransitionEdits.SetDurations(ctx, ids, duration);
        Measure("Cambiar duración de pista", () =>
        {
            duration = duration == S(0.25) ? S(0.5) : S(0.25);
            TransitionEdits.SetDurations(ctx, ids, duration);
        });
        Assert.Equal(count - 1, track.Transitions.Count);
        Assert.All(track.Transitions, t => Assert.Equal(duration, t.Duration));
    }

    [Trait("Categoria", "Rendimiento")]
    [Theory]
    [InlineData(200, false)]
    [InlineData(200, true)]
    [InlineData(2000, false)]
    [InlineData(2000, true)]
    public void Medir_validacion_y_plan(int count, bool transitions)
    {
        TimelineBuilder b = SequenceOf(count, transitions);
        Assert.Empty(ModelValidator.Validate(b.Project));
        TimelinePlan plan = b.Plan();
        Assert.Equal(count, plan.Layers[0].Clips.Count);
        Assert.Equal(count, plan.Audio.Tracks[0].Clips.Count);
        Assert.Equal(transitions ? count - 1 : 0, plan.Layers[0].Companion?.Clips.Count ?? 0);
        Measure("Validar secuencia", () => ModelValidator.ValidateSequence(b.Project, b.Sequence));
        Measure("Reconstruir plan", () => b.Plan());
    }

    private void Measure(string name, Action action)
    {
        const int Runs = 11;
        double[] times = new double[Runs];
        long[] bytes = new long[Runs];
        for (int i = 0; i < Runs; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            action();
            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            bytes[i] = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        Array.Sort(times);
        Array.Sort(bytes);
        output.WriteLine($"{name}: mediana de {Runs} pasadas, {times[Runs / 2]:F3} ms, {bytes[Runs / 2]:N0} B");
    }
}

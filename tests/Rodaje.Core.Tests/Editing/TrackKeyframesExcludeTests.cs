// Proyecto: tests/Rodaje.Core.Tests (p. ej. tests/Rodaje.Core.Tests/Editing/TrackKeyframesExcludeTests.cs)
using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using static Rodaje.Core.Tests.Commands.CommandFixtures;

namespace Rodaje.Core.Tests.Editing;

public class TrackKeyframesExcludeTests
{
    private const string Gain = BuiltInEffects.AudioParameters.GainDb;

    [Theory]
    [InlineData(Interpolation.EaseIn, false)]
    [InlineData(Interpolation.EaseOut, false)]
    [InlineData(Interpolation.EaseInOut, false)]
    [InlineData(Interpolation.Bezier, false)]
    [InlineData(Interpolation.Bezier, true)]
    [InlineData(Interpolation.Bounce, false)]
    public void RippleTrim_keeps_the_curve_inside_the_excluded_clip(Interpolation interpolation, bool customEase)
    {
        Project project = Create();
        Track audioTrack = Seq(project).AudioTracks[0];
        Clip audio = audioTrack.Clips.Single();
        audio.Start = S(10);
        audio.SourceIn = S(0);
        audio.SourceOut = S(10);
        var curve = new Parameter
        {
            Keyframes =
            [
                new Keyframe(S(0), 0, interpolation) { Ease = customEase ? new BezierEase(0.2, 0.1, 0.7, 0.9) : null },
                new Keyframe(S(20), -20),
            ],
        };
        audioTrack.Effects.Add(new EffectInstance { Id = "vol", Type = BuiltInEffects.Audio, Parameters = { [Gain] = curve } });
        Parameter before = curve.Clone();

        new UndoStack(project).Execute(Edits.RippleTrim(SequenceId, "clip-1", TrimEdge.Out, S(-4), RippleScope.AllTracks));

        Assert.Equal((S(10), S(16)), (audio.Start, audio.End));
        foreach (double time in new[] { 0, 0.5, 0.99, 10, 10.5, 12, 14, 15.99 })
        {
            Assert.Equal(before.Evaluate(S(time)), curve.Evaluate(S(time)), 1e-8);
        }

        for (double time = 16; time <= 19; time += 0.25)
        {
            Assert.Equal(before.Evaluate(S(time + 4)), curve.Evaluate(S(time)), 1e-8);
        }

        Assert.Empty(ModelValidator.Validate(project));
    }

    [Fact]
    public void RippleTrim_all_tracks_deja_dentro_de_su_clip_los_keyframes_de_un_enlazado_excluido()
    {
        Project project = Create();
        Sequence seq = Seq(project);
        Track v1 = seq.VideoTracks[0];
        Track a1 = seq.AudioTracks[0];
        Clip video = v1.Clips.Single(c => c.Id == "clip-1"); // [0, 5], link-a
        Clip audio = a1.Clips.Single(c => c.Id == "clip-4"); // enlazado con link-a
        audio.Start = S(10);
        audio.SourceIn = S(0);
        audio.SourceOut = S(10); // [10, 20]
        a1.Effects.Add(new EffectInstance
        {
            Id = "vol",
            Type = BuiltInEffects.Audio,
            Parameters =
            {
                [Gain] = new Parameter
                {
                    Keyframes =
                    [
                        new Keyframe(S(10), 0),
                        new Keyframe(S(11), -6),
                        new Keyframe(S(15), 0),
                    ],
                },
            },
        });
        Assert.Empty(ModelValidator.Validate(project));
        var stack = new UndoStack(project);

        // Recorte ripple de salida de A (−4 s) con alcance de todas las pistas:
        // A [0,5]→[0,1] y B [10,20]→[10,16]; B está en «exclude» y su inicio no se mueve.
        stack.Execute(Edits.RippleTrim(SequenceId, "clip-1", TrimEdge.Out, S(-4), RippleScope.AllTracks));

        Assert.Equal((S(0), S(1)), (video.Start, video.End));
        Assert.Equal((S(10), S(16)), (audio.Start, audio.End));
        Parameter curve = a1.Effects.Single(e => e.Id == "vol").Parameters[Gain];
        Assert.Equal([S(10), S(11), S(15)], curve.Keyframes.Select(k => k.Time));
        Assert.All(curve.Keyframes, k => Assert.InRange(k.Time.Ticks, audio.Start.Ticks, audio.End.Ticks));
    }
}

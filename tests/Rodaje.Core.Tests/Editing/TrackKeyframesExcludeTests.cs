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

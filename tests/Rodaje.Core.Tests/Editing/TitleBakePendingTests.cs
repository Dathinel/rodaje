using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Tests.Editing.Trimming;
using Rodaje.Core.Timing;

namespace Rodaje.Core.Tests.Editing;

public class TitleBakeAxisInterpolationTests
{
    [Fact]
    public void La_posicion_horneada_sigue_el_giro_y_la_escala_animados()
    {
        TrimFixture f = new TrimFixture().AddTitle("v2", "t", 0, 125, 0);
        Clip clip = f.Clip("t");
        clip.Generator!.Edges.Out = false;
        clip.Generator.Style!.In = new StyleAnimation
        {
            DurationSeconds = 1,
            Curves = { ["x"] = [new StyleKey(0, 10), new StyleKey(1, 10)] },
        };
        clip.Effects.Add(new EffectInstance
        {
            Id = "fx", Type = BuiltInEffects.Transform,
            Parameters =
            {
                ["rotation"] = new Parameter { Keyframes = [new Keyframe(Time.Zero, 0), new Keyframe(Time.FromSeconds(1), 90)] },
                ["scale"] = new Parameter { Keyframes = [new Keyframe(Time.Zero, 1), new Keyframe(Time.FromSeconds(1), 2)] },
            },
        });
        TitleEdits.ConvertAnimationToKeyframes(f.Ctx, "t");
        var transform = Assert.Single(clip.Effects);
        foreach (double seconds in new[] { 0.1, 0.5, 0.9 })
        {
            Time at = Time.FromSeconds(seconds);
            var expected = TitleMotion.Compose(0, 0, 1 + seconds, 90 * seconds, 1, 10, 0, 1, 0, 1);
            Assert.InRange(Math.Abs(expected.X - transform.Parameters["x"].Evaluate(at)), 0, 0.01);
            Assert.InRange(Math.Abs(expected.Y - transform.Parameters["y"].Evaluate(at)), 0, 0.01);
        }
        f.AssertValid();
    }

    [Fact]
    public void ConvertAnimation_UsesEachAxisInterpolation_WhenTheXCurveIsHold()
    {
        TrimFixture f = new TrimFixture().AddTitle("v2", "t", 0, 125, 0);
        Clip clip = f.Clip("t");
        clip.Generator!.Edges.Out = false;
        clip.Generator.Style!.In = new StyleAnimation
        {
            DurationSeconds = 1,
            Curves =
            {
                ["x"] = [new StyleKey(0, 0, Interpolation.Hold)],
                ["y"] = [new StyleKey(0, 0, Interpolation.Linear), new StyleKey(1, 100, Interpolation.Linear)],
            },
        };

        TitleEdits.ConvertAnimationToKeyframes(f.Ctx, "t");

        Parameter y = Assert.Single(f.Clip("t").Effects).Parameters["y"];
        Assert.Equal(Interpolation.Linear, y.Keyframes[0].Interpolation);
        Assert.Equal(50, y.Evaluate(Time.FromSeconds(0.5)), 9);
        Assert.Equal(100, y.Evaluate(Time.FromSeconds(1)), 9);
        f.AssertValid();
    }

    [Fact]
    public void La_clave_de_otra_curva_no_parte_el_suavizado_de_la_posicion()
    {
        TrimFixture f = new TrimFixture().AddTitle("v2", "t", 0, 125, 0);
        Clip clip = f.Clip("t");
        clip.Generator!.Edges.Out = false;
        clip.Generator.Style!.In = new StyleAnimation
        {
            DurationSeconds = 0.5,
            Curves =
            {
                ["y"] = [new StyleKey(0, 60, Interpolation.EaseOut), new StyleKey(0.5, 0)],
                ["opacity"] = [new StyleKey(0, 0, Interpolation.EaseOut), new StyleKey(0.3, 1)],
            },
        };
        var curve = new Parameter { Keyframes = [new Keyframe(Time.Zero, 1, Interpolation.EaseOut), new Keyframe(Time.FromSeconds(0.5), 0)] };

        TitleEdits.ConvertAnimationToKeyframes(f.Ctx, "t");

        Parameter y = Assert.Single(clip.Effects).Parameters["y"];
        Assert.Equal(2, y.Keyframes.Count);
        foreach (double seconds in new[] { 0.15, 0.4 })
        {
            Time at = Time.FromSeconds(seconds);
            Assert.Equal(curve.Evaluate(at) * y.Keyframes[0].Value, y.Evaluate(at), 3);
        }
        f.AssertValid();
    }

    [Fact]
    public void Un_eje_que_solo_se_aparta_a_mitad_del_giro_tambien_se_hornea()
    {
        TrimFixture f = new TrimFixture().AddTitle("v2", "t", 0, 125, 0);
        Clip clip = f.Clip("t");
        clip.Generator!.Edges.Out = false;
        clip.Generator.Style!.In = new StyleAnimation
        {
            DurationSeconds = 1,
            Curves =
            {
                ["x"] = [new StyleKey(0, 100), new StyleKey(1, 100)],
                ["opacity"] = [new StyleKey(0, 0), new StyleKey(0.5, 1)],
            },
        };
        clip.Effects.Add(new EffectInstance
        {
            Id = "fx", Type = BuiltInEffects.Transform,
            Parameters = { ["rotation"] = new Parameter { Keyframes = [new Keyframe(Time.Zero, 0), new Keyframe(Time.FromSeconds(1), 180)] } },
        });

        TitleEdits.ConvertAnimationToKeyframes(f.Ctx, "t");

        EffectInstance transform = Assert.Single(clip.Effects);
        foreach (double seconds in new[] { 0.25, 0.5, 0.75 })
        {
            double expected = TitleMotion.Compose(0, 0, 1, 180 * seconds, 1, 100, 0, 1, 0, 1).Y;
            Assert.True(Math.Abs(expected) > 50);
            Assert.InRange(transform.Parameters["y"].Evaluate(Time.FromSeconds(seconds)), expected - 0.05, expected + 0.05);
        }
        f.AssertValid();
    }
}

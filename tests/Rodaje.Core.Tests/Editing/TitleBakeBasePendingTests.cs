using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Tests.Editing.Trimming;
using Rodaje.Core.Timing;

namespace Rodaje.Core.Tests.Editing;

public class TitleBakeBaseInterpolationTests
{
    [Fact]
    public void ConvertAnimation_KeepsTheBaseInterpolation_WhenTheAnimationCurveHolds()
    {
        TrimFixture f = new TrimFixture().AddTitle("v2", "t", 0, 125, 0);
        Clip clip = f.Clip("t");
        clip.Generator!.Edges.Out = false;
        clip.Generator.Style!.In = new StyleAnimation
        {
            DurationSeconds = 1,
            Curves = { ["x"] = [new StyleKey(0, 10, Interpolation.Hold)] },
        };
        clip.Effects.Add(new EffectInstance
        {
            Id = "fx",
            Type = BuiltInEffects.Transform,
            Parameters =
            {
                ["x"] = new Parameter
                {
                    Value = 20,
                    Keyframes =
                    [
                        new Keyframe(Time.FromSeconds(0.2), 20, Interpolation.Linear),
                        new Keyframe(Time.FromSeconds(0.8), 80, Interpolation.Linear),
                    ],
                },
            },
        });

        TitleEdits.ConvertAnimationToKeyframes(f.Ctx, "t");

        Parameter x = Assert.Single(f.Clip("t").Effects).Parameters["x"];
        Assert.Equal(60, x.Evaluate(Time.FromSeconds(0.5)), 9);
        Assert.Equal(90, x.Evaluate(Time.FromSeconds(0.8)), 9);
        f.AssertValid();
    }
}

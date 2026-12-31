using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Tests.Editing.Trimming;
using Rodaje.Core.Timing;
using static Rodaje.Core.Tests.Editing.Trimming.TrimFixture;

namespace Rodaje.Core.Tests.CloseControls;

public sealed class TimelineCoreCloseControlsTests
{
    [Fact]
    public void SetReverse_single_keyframe_keeps_metadata_through_double_inverse()
    {
        var f = new TrimFixture().Add("v1", "c", "m1", 10, 50, 0);
        f.Clip("c").Effects.Add(new EffectInstance
        {
            Id = "fx",
            Type = BuiltInEffects.Transform,
            Parameters =
            {
                [BuiltInEffects.TransformParameters.X] = new Parameter
                {
                    Keyframes =
                    [
                        new(F(20), 10, Interpolation.Bezier)
                        {
                            Ease = new BezierEase(0.25, 0.5, 0.75, 1),
                            SpatialIn = 3,
                            SpatialOut = -2,
                        },
                    ],
                },
            },
        });
        string original = ProjectSerializer.Serialize(f.Project);

        TimelineEdits.SetReverse(f.Ctx, "c", true);
        f.AssertValid();

        Keyframe reversed = f.Clip("c").Effects[0].Parameters[BuiltInEffects.TransformParameters.X].Keyframes.Single();
        Assert.Equal(F(40), reversed.Time);
        Assert.Equal(10.0, reversed.Value);
        Assert.Equal(Interpolation.Bezier, reversed.Interpolation);
        Assert.Equal(new BezierEase(0.25, 0, 0.75, 0.5), reversed.Ease);
        Assert.Equal(-2.0, reversed.SpatialIn!.Value);
        Assert.Equal(3.0, reversed.SpatialOut!.Value);

        TimelineEdits.SetReverse(f.Ctx, "c", false);
        Assert.Equal(original, ProjectSerializer.Serialize(f.Project));
    }

    [Fact]
    public void SetReverse_last_keyframe_ease_is_mirrored_and_restored()
    {
        var f = new TrimFixture().Add("v1", "c", "m1", 10, 50, 0);
        f.Clip("c").Effects.Add(new EffectInstance
        {
            Id = "fx",
            Type = BuiltInEffects.Transform,
            Parameters =
            {
                [BuiltInEffects.TransformParameters.X] = new Parameter
                {
                    Keyframes =
                    [
                        new(F(10), 0, Interpolation.Linear),
                        new(F(50), 100, Interpolation.Bezier) { Ease = new BezierEase(0.5, 0.25, 0.75, 0.5) },
                    ],
                },
            },
        });
        string original = ProjectSerializer.Serialize(f.Project);

        TimelineEdits.SetReverse(f.Ctx, "c", true);
        f.AssertValid();

        List<Keyframe> keys = f.Clip("c").Effects[0].Parameters[BuiltInEffects.TransformParameters.X].Keyframes;
        Assert.Equal(new[] { F(10), F(50) }, keys.Select(k => k.Time));
        Assert.Equal(new[] { 100.0, 0.0 }, keys.Select(k => k.Value));
        Assert.Equal(Interpolation.Linear, keys[0].Interpolation);
        Assert.Null(keys[0].Ease);
        Assert.Equal(Interpolation.Bezier, keys[1].Interpolation);
        Assert.Equal(new BezierEase(0.25, 0.5, 0.5, 0.75), keys[1].Ease);

        TimelineEdits.SetReverse(f.Ctx, "c", false);
        Assert.Equal(original, ProjectSerializer.Serialize(f.Project));
    }

    [Fact]
    public void SetReverse_non_binary_ease_keeps_animation_within_tolerance()
    {
        var f = new TrimFixture().Add("v1", "c", "m1", 10, 50, 0);
        var ease = new BezierEase(0.1, 0.2, 0.3, 0.4);
        f.Clip("c").Effects.Add(new EffectInstance
        {
            Id = "fx",
            Type = BuiltInEffects.Transform,
            Parameters =
            {
                [BuiltInEffects.TransformParameters.Opacity] = new Parameter
                {
                    Keyframes =
                    [
                        new(F(10), 0, Interpolation.Bezier) { Ease = ease },
                        new(F(50), 1),
                    ],
                },
            },
        });
        Clip clip = f.Clip("c");
        double before = clip.Effects[0].Parameters[BuiltInEffects.TransformParameters.Opacity].Evaluate(clip.ToEffectTime(F(20)));

        TimelineEdits.SetReverse(f.Ctx, "c", true);
        f.AssertValid();

        Clip reversed = f.Clip("c");
        Parameter opacity = reversed.Effects[0].Parameters[BuiltInEffects.TransformParameters.Opacity];
        BezierEase mirrored = opacity.Keyframes[0].Ease!;
        Assert.Equal(1 - ease.X2, mirrored.X1, 12);
        Assert.Equal(1 - ease.Y2, mirrored.Y1, 12);
        Assert.Equal(1 - ease.X1, mirrored.X2, 12);
        Assert.Equal(1 - ease.Y1, mirrored.Y2, 12);
        Assert.Equal(before, opacity.Evaluate(reversed.ToEffectTime(F(20))), 3);

        TimelineEdits.SetReverse(f.Ctx, "c", false);
        f.AssertValid();
        Clip restored = f.Clip("c");
        double after = restored.Effects[0].Parameters[BuiltInEffects.TransformParameters.Opacity].Evaluate(restored.ToEffectTime(F(20)));
        Assert.Equal(before, after, 3);
    }

    [Fact]
    public void FromSeconds_accepts_range_boundary_and_rejects_beyond_it()
    {
        Assert.True(Time.FromSeconds(13_000_000_000).Ticks > 0);
        Assert.True(Time.FromSeconds(-13_000_000_000).Ticks < 0);
        Assert.Throws<OverflowException>(() => Time.FromSeconds(14_000_000_000));
        Assert.Throws<OverflowException>(() => Time.FromSeconds(-14_000_000_000));
    }
}

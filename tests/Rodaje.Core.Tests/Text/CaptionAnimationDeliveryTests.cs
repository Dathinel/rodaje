using Rodaje.Core.Model;
using Rodaje.Core.Text;
using Transform = Rodaje.Core.Model.BuiltInEffects.TransformParameters;

namespace Rodaje.Core.Tests.Text;

public sealed class CaptionAnimationDeliveryTests
{
    [Fact]
    public void A_one_word_subtitle_always_starts_immediately_and_uses_the_last_curve_segment()
    {
        var animation = new StyleAnimation
        {
            Unit = TextUnit.Word, Order = UnitOrder.Random, DurationSeconds = 2, Stagger = 0.5,
            Curves = new(StringComparer.Ordinal)
            {
                [Transform.Y] = [new(0, 70), new(0.5, 40), new(1, 24), new(2, 0)],
                [Transform.Opacity] = [new(0, 0), new(1, 1)],
            },
        };
        TextAnimator animator = TextAnimator.From(animation)!;
        Assert.Equal(TextUnit.Word, animator.Unit);
        Assert.Equal(UnitOrder.Random, animator.Order);
        TextAnimator.Delays(animator.Order, Span<double>.Empty);
        double[] delays = [double.NaN];
        TextAnimator.Delays(animator.Order, delays);
        Assert.Equal(0, delays[0]);
        // Con desfase 0,5, la primera unidad tarda la mitad de la fase en alcanzar el reposo.
        UnitPose[] poses = new UnitPose[1];
        animator.Evaluate(0.375, delays, poses);
        Assert.Equal(12, poses[0].Y, 8);
        Assert.Equal(1, poses[0].Opacity);
        animator.Evaluate(0.5, delays, poses);
        Assert.Equal(UnitPose.Rest, poses[0]);
    }

    [Theory]
    [InlineData(Interpolation.EaseOut)]
    [InlineData(Interpolation.Bounce)]
    [InlineData(Interpolation.Elastic)]
    public void Reversed_entry_keeps_the_rest_period_and_accelerates_the_exit(Interpolation interpolation)
    {
        var entry = new StyleAnimation
        {
            Unit = TextUnit.Line, Order = UnitOrder.Backward, Stagger = 0.25, DurationSeconds = 2,
            Curves = new(StringComparer.Ordinal) { [Transform.Scale] = [new(0, 0.25, interpolation), new(1, 1)] },
        };
        StyleAnimation exit = TextAnimationPresets.Reverse(entry);
        Assert.Equal(TextUnit.Line, exit.Unit);
        Assert.Equal(UnitOrder.Backward, exit.Order);
        Assert.Equal(0.25, exit.Stagger);
        Assert.Equal([new StyleKey(0, 1, Interpolation.Hold), new StyleKey(1, 1, Interpolation.EaseIn), new StyleKey(2, 0.25)],
            exit.Curves[Transform.Scale]);
        Assert.Equal(interpolation, entry.Curves[Transform.Scale][0].Interp);
        Assert.Equal(2, entry.Curves[Transform.Scale].Count);
    }

    [Fact]
    public void Simultaneous_style_changes_remove_zero_length_spans_and_merge_equivalent_neighbors()
    {
        TextSpan[] incoming =
        [
            new() { Start = 2, Length = 6, Italic = true },
            new() { Start = 2, Length = 3, Weight = 700 },
            new() { Start = 5, Length = 10, Weight = 700 },
        ];
        TextSpan combined = Assert.Single(TextSpans.Normalize(incoming, 8)!);
        Assert.Equal(new TextSpan { Start = 2, Length = 6, Weight = 700 }, combined);
        Assert.True(incoming[0].Italic);
        Assert.Null(TextSpans.At([combined], 8));
    }

    [Fact]
    public void Unknown_loop_is_static_and_a_legacy_float_has_the_same_pose_one_period_later()
    {
        var loop = new StyleLoop { Kind = (TextLoopKind)999, Amount = 1, Speed = 0.5 };
        Assert.Equal(UnitPose.Rest, TextLoops.Delta(loop, 0.5));
        loop.Kind = TextLoopKind.Float;
        Assert.Equal(10, TextLoops.Delta(loop, 0.5).Y, 8);
        Assert.Equal(TextLoops.Delta(loop, 0.5), TextLoops.Delta(loop, 2.5));
    }
}

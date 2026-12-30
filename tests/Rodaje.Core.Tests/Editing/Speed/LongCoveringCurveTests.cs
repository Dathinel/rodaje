using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Tests.Editing.Trimming;
using Rodaje.Core.Timing;

namespace Rodaje.Core.Tests.Editing.Speed;

public sealed class LongCoveringCurveTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_long_curve_preserves_material_or_rejects_before_editing(int multiple)
    {
        var f = new TrimFixture().Add("v1", "long", "m2", 0, 50, 0);
        Time material = Time.FromTicks(multiple * RetimeMath.MaxExtent);
        f.Project.Media[1].Duration = material;
        f.Clip("long").SourceOut = material;
        f.AssertValid();
        var curve = new SpeedCurve
        {
            Span = Time.FromSeconds(1),
            Points = [new(0, 390), new(4990, 390), new(5010, 10), new(10000, 10)],
        };
        if (multiple == 2)
        {
            Assert.Throws<EditException>(() => TimelineEdits.SetCurve(f.Ctx, "long", curve));
            Assert.Null(f.Clip("long").Speed);
        }
        else
        {
            TimelineEdits.SetCurve(f.Ctx, "long", curve);
        }
        Assert.Equal(material, f.Clip("long").SourceDuration);
        f.AssertValid();
    }
}

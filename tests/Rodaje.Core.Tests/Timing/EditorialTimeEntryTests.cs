using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.Core.Tests.Timing;

public sealed class EditorialTimeEntryTests
{
    [Theory]
    [InlineData("+f")]
    [InlineData("12,5.3m")]
    [InlineData("- 1:23h")]
    [InlineData("1000000001f")]
    [InlineData("3e5s")]
    public void Invalid_unit_entry_does_not_produce_a_jump(string text)
    {
        Assert.False(TimeInput.TryParse(text, Rational.Ntsc30, Time.FromSeconds(20), out Time result));
        Assert.Equal(Time.Zero, result);
    }

    [Fact]
    public void A_long_pasted_decimal_still_snaps_to_the_requested_frame()
    {
        string pasted = new string('0', 150_000) + "1,25s";
        Assert.True(TimeInput.TryParse(pasted, Rational.Fps24, Time.FromSeconds(10), out Time result));
        Assert.Equal(Time.FromFrames(30, Rational.Fps24), result);
    }

    [Fact]
    public void Frame_jumps_cross_the_drop_frame_minute_without_skipping_recorded_material()
    {
        Rational rate = Rational.Ntsc30;
        Time before = SmpteTimecode.Parse("00:00:59;29", rate).ToTime(rate);
        Assert.True(TimeInput.TryParse("+ 1F", rate, before, out Time after));
        Assert.Equal("00:01:00;02", SmpteTimecode.FromTime(after, rate, true).Format());
        Assert.True(TimeInput.TryParse("-1f", rate, after, out Time returned));
        Assert.Equal(before, returned);
    }

    [Fact]
    public void A_rate_rounding_to_61_is_not_mislabeled_as_60_fps()
    {
        Rational unsupported = new(121, 2);
        Assert.False(SmpteTimecode.TryParse("00:00:00:00", unsupported, out SmpteTimecode invalid));
        Assert.Throws<InvalidOperationException>(() => invalid.Format());
        Assert.Equal(60, SmpteTimecode.NominalBase(new Rational(6049, 100)));
    }

    [Fact]
    public void Speed_ramp_inverse_locates_the_earliest_tick_even_at_the_peak_and_after_the_end()
    {
        Time length = Time.FromSeconds(10);
        RetimeMath ramp = RetimeMath.FromCurve(new SpeedCurve
        {
            Span = length,
            Points = [new(0, 25), new(5000, 800), new(10000, 10)],
        });
        long peak = ramp.Floor(length.Ticks / 2);
        long end = ramp.Floor(length.Ticks);
        foreach (long target in new[] { -1, 0, 1, peak - 1, peak, peak + 1, end - 1, end, end + 1 })
        {
            long at = ramp.Inverse(target);
            Assert.True(ramp.Floor(at) >= target);
            Assert.True(ramp.Floor(at - 1) < target);
        }
    }
}

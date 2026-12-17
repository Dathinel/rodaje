using Rodaje.Core.Interchange;
using Rodaje.Core.Interchange.Fcpxml;
using Rodaje.Core.Interchange.Xml;
using Rodaje.Core.Timing;

namespace Rodaje.Core.Tests.Interchange;

public sealed class FcpxmlTimeExchangeTests
{
    [Theory]
    [InlineData("  -1.25S ", -882_000_000L)]
    [InlineData("0.001s", 705_600L)]
    [InlineData("1001/24000s", 29_429_400L)]
    [InlineData("1/48000s", 14_700L)]
    [InlineData("1/1411200000s", 1L)]
    [InlineData("-1/1411200000s", -1L)]
    [InlineData("1/-1411200000s", -1L)]
    [InlineData("1/1411200001s", 0L)]
    [InlineData("9223372036854775807/705600000s", long.MaxValue)]
    [InlineData("-9223372036854775808/705600000s", long.MinValue)]
    [InlineData("13000000000/9223372036854775807s", 1L)]
    public void Camera_and_audio_timestamps_round_trip_to_the_nearest_tick(string text, long ticks)
    {
        Time parsed = FcpxmlTime.ParseTime(text);
        Assert.Equal(Time.FromTicks(ticks), parsed);
        Assert.Equal(parsed, FcpxmlTime.ParseTime(FcpxmlTime.FormatTime(parsed)));
    }

    [Theory]
    [InlineData("1/")]
    [InlineData("?/24s")]
    [InlineData("1/24/2s")]
    [InlineData("1/0s")]
    [InlineData("1.2.3s")]
    [InlineData("1.0e999s")]
    [InlineData("1.0e24s")]
    [InlineData("01:30:00:00")]
    [InlineData("9223372036854775807s")]
    [InlineData("9223372036854775807/2s")]
    public void Broken_times_report_the_value_without_leaking_runtime_exceptions(string text)
    {
        var error = Assert.Throws<InterchangeException>(() => FcpxmlTime.ParseTime(text));
        Assert.Contains(text, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, 30, 1)]
    [InlineData(" ", 30, 1)]
    [InlineData("0.040s", 25, 1)]
    [InlineData("0.0416666666667s", 24, 1)]
    [InlineData("0.0333333333333s", 30, 1)]
    [InlineData("0.016666666667s", 60, 1)]
    [InlineData("100000000/3000000001s", 3_000_000_001L, 100_000_000L)]
    [InlineData("0.041708333s", 24000, 1001)]
    [InlineData("0.0333666667S", 30000, 1001)]
    [InlineData("0.016683333s", 60000, 1001)]
    [InlineData("0.08s", 25, 2)]
    [InlineData("2s", 1, 2)]
    [InlineData(" 2002/48000s ", 24000, 1001)]
    public void Frame_duration_preserves_the_intended_rate(string? duration, long numerator, long denominator)
    {
        var expected = new Rational(numerator, denominator);
        Assert.Equal(expected, FcpxmlTime.ParseFrameDuration(duration));
        Assert.Equal(expected, FcpxmlTime.ParseFrameDuration(FcpxmlTime.FormatFrameDuration(expected)));
    }

    [Theory]
    [InlineData("0s")]
    [InlineData("-1.5s")]
    [InlineData("-1/24s")]
    [InlineData("1/0s")]
    [InlineData("drop/30s")]
    [InlineData("1/2.0s")]
    [InlineData("NaN")]
    [InlineData("1.0e-300s")]
    [InlineData("1.0e+300s")]
    public void Broken_frame_durations_are_rejected(string text) =>
        Assert.Throws<InterchangeException>(() => FcpxmlTime.ParseFrameDuration(text));

    [Fact]
    public void Scaling_signed_offsets_rounds_symmetrically_and_handles_large_products()
    {
        Assert.Equal(Time.FromTicks(-2), FcpxmlTime.Scale(Time.FromTicks(3), 1, -2));
        Assert.Equal(Time.FromTicks(2), FcpxmlTime.Scale(Time.FromTicks(-3), -1, 2));
        var max = Time.FromTicks(long.MaxValue);
        Assert.Equal(max, FcpxmlTime.Scale(max, long.MaxValue, long.MaxValue));
        Assert.Throws<InterchangeException>(() => FcpxmlTime.Scale(max, 2, 1));
        Assert.Throws<InterchangeException>(() => FcpxmlTime.Scale(max, 1, 0));
        Assert.Throws<InterchangeException>(() => FcpxmlTime.RationalFromTicks(1, 0));
        Assert.Equal(new Rational(3, 2), FcpxmlTime.RationalFromTicks(-9, -6));
        Assert.Equal("1/30s", FcpxmlTime.FormatFrameDuration(default));
    }

    [Fact]
    public void Frozen_intervals_do_not_fabricate_an_inverse_offset_and_the_next_leg_still_maps()
    {
        var clip = XmlLite.Parse("""
            <asset-clip start="10s">
              <timeMap>
                <timept time="10s" value="90s"/>
                <timept time="12s" value="90s"/>
                <timept time="15s" value="84s"/>
              </timeMap>
            </asset-clip>
            """, InterchangeLimits.Default);
        Assert.Equal(Time.FromSeconds(90), FcpxmlTime.MapSource(clip, Time.FromSeconds(11)));
        Assert.Equal(Time.Zero, FcpxmlTime.ParentElapsed(clip, Time.FromSeconds(90)));
        Assert.Equal(Time.FromSeconds(88), FcpxmlTime.MapSource(clip, Time.FromSeconds(13)));
        Assert.Equal(Time.FromSeconds(3), FcpxmlTime.ParentElapsed(clip, Time.FromSeconds(88)));
        Assert.Equal(Time.FromSeconds(1), FcpxmlTime.ParentElapsed(clip, Time.FromSeconds(11), contained: true));
    }

    [Fact]
    public void An_entirely_frozen_source_anchors_even_off_frame_markers_to_the_clip_origin()
    {
        var clip = XmlLite.Parse("""
            <asset-clip start="5s"><timeMap>
              <timept time="5s" value="20s"/><timept time="7s" value="20s"/>
            </timeMap></asset-clip>
            """, InterchangeLimits.Default);
        Assert.Equal(Time.Zero, FcpxmlTime.ParentElapsed(clip, Time.FromSeconds(21)));
    }
}

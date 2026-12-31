using Rodaje.Core.Timing;
using Rodaje.Playback.Tests.Support;

namespace Rodaje.Playback.Tests.Caza;

public sealed class PlaybackCloseControlsTests
{
    private static readonly ClipTiming Clip25 =
        new(Time.FromSeconds(0.5), Time.FromSeconds(2), Time.FromSeconds(12), Rational.Fps25);

    [Fact]
    public void Current_error_is_reported_once_and_previous_valid_frames_remain_cached()
    {
        using var h = new PlaybackHarness(Clip25);
        Assert.True(h.Cache.Contains(50));
        h.Source.Override = i => i == 100
            ? throw new InvalidOperationException("fallo actual")
            : Frames.Make(i, Rational.Fps25, h.Payloads);

        h.Scheduler.SeekToFrame(100);

        Assert.Equal(100, Assert.Single(h.Failures).FrameIndex);
        Assert.Equal("fallo actual", h.Failures[0].Error.Message);
        Assert.Equal(1, h.Scheduler.Stats.DecodeErrors);
        Assert.False(h.Cache.Contains(100));
        Assert.True(h.Cache.Contains(50));

        h.Scheduler.SeekToFrame(53);
        Assert.Equal([53], h.ExactReady);
        Assert.True(h.Cache.Contains(50));
        Assert.Equal(53, h.Scheduler.Tick().Frame!.Index);
    }
}

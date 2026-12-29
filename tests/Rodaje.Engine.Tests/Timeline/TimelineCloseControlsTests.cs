using Rodaje.Core.Timing;
using Rodaje.Engine.Tests.Support;
using Rodaje.Engine.Timeline;
using Rodaje.Playback.Composition;
using static Rodaje.Engine.Tests.Support.Seconds;

namespace Rodaje.Engine.Tests.Timeline;

public sealed class TimelineCloseControlsTests
{
    [Fact]
    public void Current_error_is_reported_counted_and_previous_frame_remains_cached()
    {
        string path = TimelineBuilder.PathOf("m");
        var backend = new FakeTimelineBackend { ManualDecoding = true };
        var b = new TimelineBuilder(1, 0);
        b.AddMedia("m", Rational.Fps30, 900, backend: backend);
        b.AddVideo(0, "m", Time.Zero, Time.Zero, S(10));
        using TimelineSession session = TimelineSessionTests.Open(b, backend);
        var failures = new List<TimelineDecodeFailedEventArgs>();
        session.DecodeFailed += (_, e) => failures.Add(e);
        session.Tick().Dispose();
        backend.RunDecoders();
        using (CompositionFrame first = session.Tick())
        {
            Assert.Equal(0L, Assert.Single(first.Layers).Frame.Index);
        }

        int zeroRequests = backend.Videos.Sum(v => v.Requests.Count(i => i == 0));
        Assert.True(zeroRequests > 0);
        backend.FailFrames.Add((path, 60));
        session.Seek(F(60, Rational.Fps30));
        backend.RunDecoders();

        TimelineDecodeFailedEventArgs failure = Assert.Single(failures);
        Assert.Equal(("m", 60L), (failure.MediaId, failure.FrameIndex));
        Assert.Contains("60", failure.Error.Message, StringComparison.Ordinal);
        Assert.Equal(1, session.Stats.DecodeErrors);

        session.SeekToFrame(0);
        backend.RunDecoders();
        using (CompositionFrame again = session.Tick())
        {
            Assert.Equal(0L, Assert.Single(again.Layers).Frame.Index);
        }

        Assert.Equal(zeroRequests, backend.Videos.Sum(v => v.Requests.Count(i => i == 0)));
        Assert.Single(failures);
        Assert.Equal(1, session.Stats.DecodeErrors);
    }
}

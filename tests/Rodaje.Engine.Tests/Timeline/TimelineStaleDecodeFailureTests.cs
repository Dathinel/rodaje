using Rodaje.Core.Timing;
using Rodaje.Engine.Tests.Support;
using Rodaje.Engine.Timeline;
using Rodaje.Media;
using static Rodaje.Engine.Tests.Support.Seconds;

namespace Rodaje.Engine.Tests.Timeline;

public sealed class TimelineStaleDecodeFailureTests
{
    private static readonly TimeSpan AntiHang = TimeSpan.FromMinutes(5);

    [Fact]
    public void A_stale_epoch_decode_failure_after_a_seek_is_not_counted()
    {
        string path = TimelineBuilder.PathOf("m");
        var backend = new FakeTimelineBackend
        {
            ManualDecoding = true,
            HangFrame = (candidate, index) => candidate == path && index == 100,
            HangFailure = () => new MediaException("Cuadro de una época vieja."),
        };
        var b = new TimelineBuilder(1, 0);
        b.AddMedia("m", Rational.Fps30, 900, backend: backend);
        b.AddVideo(0, "m", Time.Zero, Time.Zero, S(10));
        using TimelineSession session = TimelineSessionTests.Open(b, backend);
        session.Tick().Dispose();
        backend.RunDecoders();

        using var delivered = new ManualResetEventSlim();
        session.FrameDelivered += (_, _) => delivered.Set();

        session.Seek(F(100, Rational.Fps30));
        backend.RunDecoders();
        Assert.Equal(1, backend.HungFrames);

        delivered.Reset();
        session.Seek(Time.Zero);
        Assert.True(delivered.Wait(AntiHang), "La continuación del cuadro viejo no terminó.");
        Assert.Equal(0, session.Stats.DecodeErrors);

        backend.RunDecoders();
        session.Tick().Dispose();
    }
}

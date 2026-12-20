using Rodaje.Core.Timing;
using Rodaje.Engine.Tests.Support;
using Rodaje.Engine.Timeline;
using Rodaje.Playback.Composition;

namespace Rodaje.Engine.Tests.Timeline;

public sealed class PreviewCadenceTests
{
    private static TimelineSession Open(FakeTimelineBackend backend, Rational rate, bool stabilize = true, int count = 640)
    {
        var builder = new TimelineBuilder(2, 0, rate);
        builder.AddMedia("v", rate, count, backend: backend);
        Time duration = Time.FromFrames(count, rate);
        builder.AddVideo(0, "v", Time.Zero, Time.Zero, duration);
        builder.AddTitle(1, Time.Zero, duration, "Rótulo");
        var options = new TimelineSessionOptions { StabilizePreviewCadence = stabilize };
        return TimelineSessionTests.Open(builder, backend, options);
    }

    private static void CheckFrame(TimelineSession session, Rational rate, long expected)
    {
        using CompositionFrame frame = session.Tick();
        Assert.Equal(Time.FromFrames(expected, rate), frame.TimelineTime);
        Assert.Equal(2, frame.Layers.Count);
        Assert.Equal(expected, frame.Layers[0].Frame.Index);
        Assert.Equal("Rótulo", frame.Layers[1].Generated!.Text);
    }

    [Theory]
    [InlineData(60, 1)]
    [InlineData(60000, 1001)]
    [InlineData(30, 1)]
    public void Small_variations_do_not_duplicate_and_then_skip_or_move_the_clock(int numerator, int denominator)
    {
        var backend = new FakeTimelineBackend();
        var rate = new Rational(numerator, denominator);
        using TimelineSession session = Open(backend, rate);
        session.Tick().Dispose();
        session.Play();
        CheckFrame(session, rate, 0);
        for (int i = 1; i <= 600; i++)
        {
            Time sample = Time.FromFrames(i, rate) + Time.FromSeconds(i % 2 == 0 ? 0.0007 : -0.0008);
            backend.Clock.Advance(sample - session.Position);
            CheckFrame(session, rate, i);
            Assert.Equal(sample, session.Position);
            if (i % 7 == 0)
            {
                CheckFrame(session, rate, i);
            }
        }

        Assert.Equal(0, session.Stats.FramesDropped);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("seek")]
    [InlineData("reload")]
    public void An_early_refresh_is_exact_again_after_a_transport_or_project_change(string operation)
    {
        var backend = new FakeTimelineBackend();
        Rational rate = Rational.Fps60;
        using TimelineSession session = Open(backend, rate);
        session.Tick().Dispose();
        session.Play();
        CheckFrame(session, rate, 0);
        Time early = Time.FromFrames(1, rate) - Time.FromSeconds(0.001);
        backend.Clock.Advance(early);
        CheckFrame(session, rate, 1);
        switch (operation)
        {
            case "pause":
                session.Pause();
                break;
            case "seek":
                session.Seek(early);
                break;
            case "reload":
                session.Invalidate();
                break;
        }

        CheckFrame(session, rate, 0);
        CheckFrame(session, rate, 0);
        Assert.Equal(early, session.Position);
    }

    [Fact]
    public void Faster_display_and_a_real_stall_preserve_the_due_frame_and_loss_count()
    {
        var backend = new FakeTimelineBackend();
        Rational rate = Rational.Fps30;
        using TimelineSession session = Open(backend, rate);
        session.Tick().Dispose();
        session.Play();
        CheckFrame(session, rate, 0);
        Time half = Time.FromFrames(1, Rational.Fps60);
        backend.Clock.Advance(half);
        CheckFrame(session, rate, 0);
        backend.Clock.Advance(half - Time.FromSeconds(0.0002));
        CheckFrame(session, rate, 0);
        backend.Clock.Advance(half);
        CheckFrame(session, rate, 1);
        backend.Clock.Advance(Time.FromFrames(3, rate));
        CheckFrame(session, rate, 4);
        Assert.Equal(2, session.Stats.FramesDropped);
    }

    [Theory]
    [InlineData(false, 0.0001, 4)]
    [InlineData(true, 0.0021, 4)]
    [InlineData(true, 0.0001, 1)]
    public void Default_policy_large_gaps_and_end_of_sequence_never_advance(bool stabilize, double gap, int count)
    {
        var backend = new FakeTimelineBackend();
        Rational rate = Rational.Fps60;
        using TimelineSession session = Open(backend, rate, stabilize, count);
        session.Tick().Dispose();
        session.Play();
        CheckFrame(session, rate, 0);
        backend.Clock.Advance(Time.FromFrames(1, rate) - Time.FromSeconds(gap));
        CheckFrame(session, rate, 0);
    }
}

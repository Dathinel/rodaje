using System.Numerics;
using Rodaje.Core.Effects;
using Rodaje.Core.Timing;

namespace Rodaje.Core.Tests.Effects;

public sealed class PointTrackEditingTests
{
    private static Time At(int ticks) => Time.FromTicks(ticks);

    private static PointTrack Pair() => new([At(4), At(12), At(24)],
    [
        [new(Vector2.Zero, 0.5f), new(Vector2.One, 1)],
        [new(Vector2.UnitX, 0), new(Vector2.UnitY, 0.75f)],
        [new(Vector2.One, 1), new(Vector2.Zero, 0.5f)],
    ]);

    [Fact]
    public void Interpolates_each_point_in_source_time_and_holds_both_ends()
    {
        PointTrack track = Pair();
        Assert.Equal([Vector2.Zero, Vector2.One], track.PositionsAt(Time.Zero));
        Assert.Equal([Vector2.UnitX, Vector2.UnitY], track.PositionsAt(At(12)));
        Assert.Equal([new Vector2(1, 0.25f), new Vector2(0, 0.75f)], track.PositionsAt(At(15)));
        Assert.Equal([Vector2.One, Vector2.Zero], track.PositionsAt(At(25)));
        Assert.Equal(~2, track.IndexOf(At(15)));
        Assert.Equal(At(12), track.TimeAt(1));
        Assert.True(track.FrameAt(1)[0].IsLost);
        Assert.False(track.FrameAt(1)[1].IsLost);
        Assert.Equal(0f, track.ConfidenceAt(1));
    }

    [Fact]
    public void Correcting_a_lost_point_preserves_its_neighbor_and_pins_it_through_smoothing()
    {
        PointTrack track = Pair();
        Vector2 fixedPoint = new(0.25f, 0.875f);
        PointTrack corrected = track.WithPoint(At(12), 0, fixedPoint);
        Assert.Equal(new TrackSample(fixedPoint, 1), corrected.FrameAt(1)[0]);
        Assert.Equal(track.FrameAt(1)[1], corrected.FrameAt(1)[1]);
        Assert.Equal(0.75f, corrected.ConfidenceAt(1));
        Assert.True(track.FrameAt(1)[0].IsLost);
        Assert.Equal(fixedPoint, corrected.Smooth(2, 0.3f).PositionsAt(At(12))[0]);
        Assert.Same(corrected, corrected.Smooth(0, 0.3f));
    }

    [Fact]
    public void Inserting_a_correction_interpolates_other_points_and_slicing_keeps_exact_boundaries()
    {
        PointTrack inserted = Pair().WithPoint(At(6), 1, Vector2.UnitX);
        Assert.Equal([At(4), At(6), At(12), At(24)], inserted.Frames().Select(f => f.Time));
        PointTrack slice = Assert.IsType<PointTrack>(inserted.Slice(At(6), At(12)));
        Assert.Equal(At(6), slice.First);
        Assert.Equal(At(12), slice.Last);
        Assert.Equal([new Vector2(0.25f, 0), Vector2.UnitX], slice.PositionsAt(slice.First));
        Assert.Equal(2, slice.Count);
        Assert.Equal(4, inserted.Count);
        Assert.Null(inserted.Slice(At(7), At(9)));
        Assert.Null(inserted.Slice(At(25), At(30)));
    }

    [Fact]
    public void Cached_playback_never_returns_a_previous_edit_for_invalid_or_changed_text()
    {
        string text = Pair().Format();
        PointTrack first = Assert.IsType<PointTrack>(PointTrack.ParseCached(text));
        Assert.Equal(text, first.Format());
        Assert.Equal(text, PointTrack.ParseCached(text)!.Format());
        Assert.Null(PointTrack.ParseCached(null));
        Assert.Null(PointTrack.ParseCached("1@0,0,bad"));
        Assert.Null(PointTrack.Parse(""));
        Assert.Null(PointTrack.Parse(new string('1', PointTrack.MaxTextLength + 1)));
        string changed = first.WithPoint(At(12), 0, Vector2.Zero).Format();
        Assert.Equal(Vector2.Zero, PointTrack.ParseCached(changed)!.PositionsAt(At(12))[0]);
        Assert.Equal(Vector2.UnitX, first.PositionsAt(At(12))[0]);
    }

    [Theory]
    [InlineData("point", PointTrackKind.Point, 1)]
    [InlineData("two", PointTrackKind.Two, 2)]
    [InlineData("region", PointTrackKind.Region, 4)]
    [InlineData("corners", PointTrackKind.Corners, 4)]
    public void Kinds_round_trip_with_their_required_number_of_points(string name, PointTrackKind kind, int count)
    {
        Assert.Equal(kind, PointTrack.ParseKind(name));
        Assert.Equal(name, PointTrack.KindName(kind));
        Assert.Equal(count, PointTrack.PointsOf(kind));
    }

    [Fact]
    public void Rejects_partial_frames_unsorted_updates_and_non_finite_tracking_windows()
    {
        TrackSample[] single = [new(Vector2.Zero, 1)];
        Assert.Throws<ArgumentException>(() => new PointTrack([], []));
        Assert.Throws<ArgumentException>(() => new PointTrack([At(1)], []));
        Assert.Throws<ArgumentException>(() => new PointTrack([At(1)], [[]]));
        Assert.Throws<ArgumentException>(() => new PointTrack([At(2), At(1)], [single, single]));
        Assert.Throws<ArgumentException>(() => new PointTrack([At(1), At(2)], [single, [.. single, .. single]]));
        Assert.Throws<ArgumentException>(() => Pair().Merge(new PointTrack([At(1)], [single])));
        Assert.Empty(PointTrack.ParsePoints(null));
        Assert.Empty(PointTrack.ParsePoints("0,0,1,1,2,2;0,0,1,1,2,NaN"));
        Assert.Empty(PointTrack.ParsePoints("0,0,1,1,Infinity,1"));
    }
}

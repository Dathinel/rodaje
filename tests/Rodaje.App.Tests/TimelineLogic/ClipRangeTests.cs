using Rodaje.App.Views.Timeline;
using Rodaje.Core.Model;

namespace Rodaje.App.Tests.TimelineLogic;

/// <summary>Mayús+clic: qué clips entran entre el ancla y el clip pulsado.</summary>
public class ClipRangeTests
{
    private static Sequence Sample() => new()
    {
        Id = "s",
        VideoTracks =
        [
            new Track { Id = "v1", Kind = TrackKind.Video, Clips = [new Clip { Id = "a" }, new Clip { Id = "b" }, new Clip { Id = "c" }, new Clip { Id = "d" }] },
            new Track { Id = "v2", Kind = TrackKind.Video, Clips = [new Clip { Id = "x" }] },
        ],
    };

    [Theory]
    [InlineData("a", "c", "a,b,c")]
    [InlineData("d", "b", "b,c,d")]
    [InlineData("b", "b", "b")]
    public void Between_SameTrack_TakesBothEndsInTrackOrder(string anchor, string clicked, string expected) =>
        Assert.Equal(expected.Split(','), ClipRange.Between(Sample(), anchor, clicked));

    [Theory]
    [InlineData(null, "c")]
    [InlineData("x", "c")]
    [InlineData("borrado", "c")]
    [InlineData("a", "borrado")]
    public void Between_NoAnchorOrOtherTrack_IsNull(string? anchor, string clicked) =>
        Assert.Null(ClipRange.Between(Sample(), anchor, clicked));
}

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

    /// <summary>
    /// Mayús+clic en otra pista vale por un clic normal, pero dejaba el ancla en la pista anterior: el siguiente Mayús+clic
    /// en la pista nueva tampoco hacía rango. Ahora solo un Mayús+clic que hace rango deja el ancla quieta.
    /// </summary>
    [Theory]
    [InlineData("a", "c", false, "c")]
    [InlineData("a", "c", true, "a")]
    [InlineData(null, "c", true, "c")]
    [InlineData("a", "x", true, "x")]
    [InlineData("borrado", "c", true, "c")]
    public void AnchorAfter_ShiftKeepsItOnlyWhenThereIsARange(string? anchor, string clicked, bool shift, string expected) =>
        Assert.Equal(expected, ClipRange.AnchorAfter(Sample(), anchor, clicked, shift));
}

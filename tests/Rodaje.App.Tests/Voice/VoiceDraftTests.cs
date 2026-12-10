using Rodaje.App.Services.Voice;
using Rodaje.App.Views.Voice;
using Rodaje.Core.Model;

namespace Rodaje.App.Tests.Voice;

public sealed class VoiceDraftTests
{
    [Fact]
    public void ClosingKeepsTheScriptAndControlsWithoutRequiringAnInsertion()
    {
        var current = new VoiceSettings("Guion largo", "es", "voz", 1.5, -2, 0.5, 0.2);
        Assert.Equal(current, VoiceDraft.Remember(null, current));
        VoiceSettings empty = current with { Text = "  ", Speed = 0.8 };
        Assert.Equal(empty with { Text = "Guion largo" }, VoiceDraft.Remember(current, empty));
    }

    [Fact]
    public void TrackChoiceHonorsExplicitThenPreviousThenAnUnlockedVoiceTrack()
    {
        Track[] tracks =
        [
            new() { Id = "locked", Name = "Voz en off", Locked = true },
            new() { Id = "voice", Name = "Voz en off 2" },
            new() { Id = "previous", Name = "Narración" },
            new() { Id = "armed", Name = "Armada" },
        ];
        Assert.Equal("armed", VoiceOverTracks.Choose(tracks, "armed", "previous"));
        Assert.Equal("previous", VoiceOverTracks.Choose(tracks, null, "previous"));
        Assert.Equal("voice", VoiceOverTracks.Choose(tracks, null, "deleted"));
        Assert.Equal("voice", VoiceOverTracks.Choose(tracks, null, "locked"));
        Assert.Null(VoiceOverTracks.Choose([tracks[0]], null, "locked"));
    }
}

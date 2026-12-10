using Rodaje.App.Services;
using Rodaje.Core.Model;

namespace Rodaje.App.Views.Voice;

internal static class VoiceOverTracks
{
    public static string? Choose(IReadOnlyList<Track> tracks, string? requested, string? remembered) =>
        tracks.FirstOrDefault(t => !t.Locked && t.Id == (requested ?? remembered))?.Id
        ?? tracks.FirstOrDefault(t => !t.Locked && t.Name.StartsWith(EditorSession.VoiceOverTrackName, StringComparison.Ordinal))?.Id;
}

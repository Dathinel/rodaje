using Rodaje.App.Services.Voice;

namespace Rodaje.App.Views.Voice;

internal static class VoiceDraft
{
    public static VoiceSettings Remember(VoiceSettings? previous, VoiceSettings current) =>
        string.IsNullOrWhiteSpace(current.Text) ? current with { Text = previous?.Text ?? "" } : current;
}

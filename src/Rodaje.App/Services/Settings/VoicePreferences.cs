using Rodaje.App.Services.Voice;

namespace Rodaje.App.Services.Settings;

/// <summary>Preferencias de voz sin el texto privado del guion.</summary>
public sealed class VoicePreferences
{
    public string Language { get; set; } = "es-419";
    public string Voice { get; set; } = "ef_dora";
    public double Speed { get; set; } = 1;
    public double Pitch { get; set; }
    public double SentencePause { get; set; } = 0.4;
    public double CommaPause { get; set; } = 0.15;

    public VoiceSettings ToSettings(string text) => new(text, Language, Voice, Speed, Pitch, SentencePause, CommaPause);

    public void CopyFrom(VoiceSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Language = settings.Language;
        Voice = settings.Voice;
        Speed = settings.Speed;
        Pitch = settings.Pitch;
        SentencePause = settings.SentencePause;
        CommaPause = settings.CommaPause;
        Normalize();
    }

    public void Normalize()
    {
        Language = string.IsNullOrWhiteSpace(Language) ? "es-419" : Language;
        Voice = string.IsNullOrWhiteSpace(Voice) ? "ef_dora" : Voice;
        VoiceSettings clamped = ToSettings("").Clamped();
        Speed = clamped.Speed;
        Pitch = clamped.Pitch;
        SentencePause = Math.Min(2, clamped.SentencePause);
        CommaPause = Math.Min(1, clamped.CommaPause);
    }
}

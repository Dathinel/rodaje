using Rodaje.App.Views.Subtitles;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Services.Transcripts;

/// <summary>
/// La transcripción de un medio entero (D-061): lo que devuelve <c>subtitulos</c> sobre todo el audio, pasado a una
/// <see cref="MediaTranscript"/> en tiempo del origen para guardarla en el proyecto y reutilizarla en cualquier clip.
/// </summary>
internal static class MediaTranscriber
{
    /// <summary>Lo que se transcribe: el medio entero, para que valga para todos sus clips.</summary>
    public static (Time Start, Time End) Window(MediaRef media)
    {
        ArgumentNullException.ThrowIfNull(media);
        return (Time.Zero, media.Duration);
    }

    /// <summary>
    /// La transcripción ya guardada del medio, si sirve para <paramref name="language"/> («auto» acepta cualquiera) y el
    /// medio dura lo mismo que al transcribirlo (a un cuadro: reenlazado a otro archivo, sus tiempos ya no valen); así los
    /// subtítulos salen sin otra pasada de Whisper.
    /// </summary>
    public static MediaTranscript? Reusable(Project project, string mediaId, string language)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (project.FindTranscript(mediaId) is not { Words.Count: > 0 } stored || project.FindMedia(mediaId) is not { } media
            || (language != "auto" && stored.Language != language))
        {
            return null;
        }

        return SameDuration(stored, media) ? stored : null;
    }

    /// <summary>El medio dura, a un cuadro, lo mismo que al transcribirlo.</summary>
    public static bool SameDuration(MediaTranscript transcript, MediaRef media)
    {
        Time frame = Time.FromFrames(1, media.FrameRate is { } rate && Sequence.IsValidFrameRate(rate) ? rate : Rational.Fps25);
        return Math.Abs((transcript.MediaDuration - media.Duration).Ticks) <= frame.Ticks;
    }

    /// <summary>
    /// Pasa el resultado del módulo (segundos desde el inicio del medio) a una transcripción del medio: palabras partidas en
    /// los espacios, acotadas a la duración y en orden; la primera de cada segmento abre párrafo.
    /// </summary>
    public static MediaTranscript FromTranscript(Transcript transcript, MediaRef media, string id, string language, string model, DateTime created)
    {
        ArgumentNullException.ThrowIfNull(transcript);
        ArgumentNullException.ThrowIfNull(media);
        Time duration = media.Duration;
        var words = new List<SpokenWord>();
        foreach (TranscriptSegment segment in transcript.Segments.OrderBy(s => s.Start))
        {
            bool first = true;
            foreach ((double start, double end, string text, double confidence) in AutoSubtitles.WordsOf(segment))
            {
                Time s = Clamp(Time.FromSeconds(Math.Max(0, start)), duration);
                words.Add(new SpokenWord
                {
                    Start = s,
                    End = Clamp(Time.Max(s, Time.FromSeconds(Math.Max(0, end))), duration),
                    Text = text,
                    Confidence = double.IsFinite(confidence) ? Math.Clamp(confidence, 0, 1) : 1,
                    ParagraphStart = first,
                });
                first = false;
            }
        }

        return new MediaTranscript
        {
            Id = id,
            MediaId = media.Id,
            Language = transcript.Language is { Length: > 0 } found ? found : language,
            Model = model,
            Created = created,
            MediaDuration = duration,
            Words = [.. words.OrderBy(w => w.Start)],
        };
    }

    private static Time Clamp(Time t, Time duration) => t > duration ? duration : t;
}

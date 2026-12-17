using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Services.Voice;

internal sealed record DubbingCue(string ClipId, Time Start, Time End, string Text, string? Speaker)
{
    public Time Duration => End - Start;
}

/// <summary>Las frases y sus tiempos quedan fijos mientras trabaja el módulo. No se escribe en los subtítulos.</summary>
internal sealed record DubbingSource(string ProjectId, string SequenceId, string TrackId, IReadOnlyList<DubbingCue> Cues, int Skipped)
{
    public static bool HasSubtitles(Sequence sequence) => sequence.VideoTracks.Exists(IsSource);

    public static bool IsSource(Track track) => track.Kind == TrackKind.Video && track.Role == TrackRoles.Subtitles
        && track.Clips.Exists(IsReadable);

    private static bool IsReadable(Clip clip) => clip.Enabled && clip.Generator is { Kind: GeneratorKinds.Text } generator
        && !string.IsNullOrWhiteSpace(generator.Text);

    public static DubbingSource Capture(Project project, Sequence sequence, Track track)
    {
        if (!IsSource(track))
        {
            throw new VoiceException("La pista no tiene subtítulos activados con texto.");
        }

        // Los subtítulos traducidos conservan tiempos pero cambian de palabras. Se compara solo el tiempo hablado.
        List<SpeechSpan> speech = SpokenIntervals(project, sequence);
        var cues = new List<DubbingCue>(track.Clips.Count);
        int first = 0;
        foreach (Clip clip in track.Clips)
        {
            if (!IsReadable(clip)) continue;
            while (first < speech.Count && speech[first].End <= clip.Start) first++;
            string text = string.Join(' ', clip.Generator!.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            cues.Add(new DubbingCue(clip.Id, clip.Start, clip.End, text, Speaker(clip)));
        }

        return new DubbingSource(project.Id, sequence.Id, track.Id, cues, track.Clips.Count - cues.Count);

        string? Speaker(Clip clip)
        {
            if (first >= speech.Count || speech[first].Start >= clip.End) return null;
            var durations = new Dictionary<string, long>(StringComparer.Ordinal);
            Time through = clip.Start;
            string? speaking = null;
            for (int i = first; i < speech.Count && speech[i].Start < clip.End; i++)
            {
                SpeechSpan span = speech[i];
                Time start = Time.Max(span.Start, clip.Start), end = Time.Min(span.End, clip.End);
                if (end <= start) continue;
                // Dos voces simultáneas no identifican una intervención. Una misma voz en dos canales solo suma una vez.
                if (start < through && span.Name != speaking) return null;
                if (end <= through) continue;
                durations[span.Name] = durations.GetValueOrDefault(span.Name) + (end - Time.Max(start, through)).Ticks;
                through = end;
                speaking = span.Name;
            }

            // En un empate se deja la voz general.
            if (durations.Count == 0) return null;
            KeyValuePair<string, long> best = durations.MaxBy(p => p.Value);
            return durations.Count(p => p.Value == best.Value) == 1 ? best.Key : null;
        }
    }

    private readonly record struct SpeechSpan(Time Start, Time End, string Name);

    private static List<SpeechSpan> SpokenIntervals(Project project, Sequence sequence)
    {
        if (project.Transcripts.Count == 0) return [];
        Dictionary<string, MediaRef> index = project.IndexMedia();
        var names = new Dictionary<(string Transcript, string Speaker), string>();
        var media = new HashSet<string>(StringComparer.Ordinal);
        foreach (MediaTranscript transcript in project.Transcripts)
        {
            if (transcript.Speakers.Count == 0 || index.GetValueOrDefault(transcript.MediaId) is not { HasAudio: true }) continue;
            foreach (TranscriptSpeaker speaker in transcript.Speakers)
            {
                if (string.IsNullOrWhiteSpace(speaker.Name)) continue;
                names[(transcript.Id, speaker.Id)] = speaker.Name;
                media.Add(transcript.MediaId);
            }
        }

        if (names.Count == 0) return [];
        // La imagen enlazada nunca sustituye a su audio, ni siquiera cuando se silenció o se desplazó ese audio.
        var links = sequence.AudioTracks.SelectMany(t => t.Clips).Select(c => c.LinkId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        bool solo = sequence.AudioTracks.Exists(t => t.Solo && !t.Muted && !t.Hidden) || sequence.AudioBuses.Exists(b => b.Solo);
        var spans = new List<SpeechSpan>();
        foreach (Track track in sequence.AudioTracks.Concat(sequence.VideoTracks))
        {
            if (track.Muted || track.Hidden || !Audible(track)) continue;
            var enabled = track.Clips.Where(c => c.Enabled && media.Contains(c.MediaId)
                && (track.Kind == TrackKind.Audio || c.LinkId is null || !links.Contains(c.LinkId)))
                .Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
            if (enabled.Count == 0) continue;
            foreach (DocWord word in TranscriptDocument.Build(project, sequence, track.Id).Words)
            {
                if (word.SpeakerId is { } speaker && enabled.Contains(word.ClipId)
                    && names.TryGetValue((word.TranscriptId, speaker), out string? name))
                    spans.Add(new(word.SeqStart, word.SeqEnd, name));
            }
        }

        spans.Sort(static (a, b) => a.Start.CompareTo(b.Start));
        return spans;

        bool Audible(Track track)
        {
            if (track.Kind == TrackKind.Video) return !solo;
            AudioBus? output = track.Output is { } id ? sequence.FindBus(id) : null;
            bool open = !solo || track.Solo;
            if ((open || output?.Solo == true) && output?.Muted != true) return true;
            return track.Sends.Exists(send => !send.Muted && send.GainDb > AudioSend.MinGainDb
                && sequence.FindBus(send.BusId) is { Muted: false } bus && (open || bus.Solo));
        }
    }

    public bool IsCurrent(Project project, Sequence sequence) =>
        ProjectId == project.Id && SequenceId == sequence.Id && sequence.FindTrack(TrackId) is { } track
        && IsSource(track) && Capture(project, sequence, track).Cues.SequenceEqual(Cues);
}

/// <summary>Preferencias de este doblaje. Una excepción de frase prevalece sobre el reparto por hablante.</summary>
internal sealed class DubbingCast
{
    public Dictionary<string, string> Speakers { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Voices { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Texts { get; } = new(StringComparer.Ordinal);

    public VoiceSettings Resolve(DubbingCue cue, VoiceSettings defaults)
    {
        string voice = cue.Speaker is { } speaker ? Speakers.GetValueOrDefault(speaker, defaults.Voice) : defaults.Voice;
        return defaults with
        {
            Voice = Voices.GetValueOrDefault(cue.ClipId, voice),
            Text = Texts.GetValueOrDefault(cue.ClipId, cue.Text).Trim(),
        };
    }

    public DubbingRequest Prepare(DubbingSource source, VoiceSettings defaults, bool fit) =>
        new(source, [.. source.Cues.Select(cue => Resolve(cue, defaults))], fit);
}

internal sealed record DubbingRequest(DubbingSource Source, IReadOnlyList<VoiceSettings> Lines, bool Fit);

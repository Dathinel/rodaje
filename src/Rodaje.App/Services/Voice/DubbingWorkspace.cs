using System.Runtime.InteropServices;
using Rodaje.Core.Timing;

namespace Rodaje.App.Services.Voice;

internal sealed record DubbedAudio(string Path, VoiceSettings Settings, int Frames, int SampleRate)
{
    public Time Duration => Time.FromSamples(Frames, SampleRate);

    // Solo para los WAV mono f32 de VoiceFiles.SaveAt de este borrador, cuya cabecera ocupa 44 bytes.
    public SynthesizedVoice Load()
    {
        using FileStream stream = File.OpenRead(Path);
        if (stream.Length != 44 + (long)Frames * sizeof(float)) throw new VoiceException("Cambió el audio de esta frase. Genera el doblaje de nuevo.");
        stream.Position = 44;
        var samples = new float[Frames];
        stream.ReadExactly(MemoryMarshal.AsBytes(samples.AsSpan()));
        return new SynthesizedVoice(samples, SampleRate, [], []);
    }
}

internal sealed record DubbedLine(DubbingCue Cue, DubbedAudio Audio, int Lane, bool Adjusted)
{
    public Time Overrun => Time.Max(Time.Zero, Audio.Duration - Cue.Duration);
}

internal sealed record DubbingReview(DubbingSource Source, IReadOnlyList<DubbedLine> Lines, int Tracks)
{
    public int Overruns => Lines.Count(line => line.Overrun > Time.Zero);
    public int Adjusted => Lines.Count(line => line.Adjusted);
}

internal delegate Task<SynthesizedVoice> DubSpeech(VoiceSettings settings, double from, double to);

/// <summary>
/// Un borrador por diálogo. Solo quedan en memoria las rutas, los tiempos y los ajustes. Al corregir una frase se
/// reutilizan las demás. Cancelar o fallar no deja archivos en la biblioteca ni borra archivos ajenos.
/// </summary>
internal sealed partial class DubbingWorkspace(string root) : IDisposable
{
    private readonly string _directory = Path.Combine(root, "Doblaje-" + Guid.NewGuid().ToString("N")[..12]);
    private readonly Dictionary<VoiceSettings, DubbedAudio> _cache = [];
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
    private int _index;
    private bool _disposed;

    public string Root { get; } = root;

    public async Task<DubbingReview> GenerateAsync(DubbingRequest request, DubSpeech speak, Action<double, string> report,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int count = request.Source.Cues.Count;
        if (count == 0 || request.Lines.Count != count) throw new VoiceException("No hay una voz para cada subtítulo.");
        for (int i = 0; i < count; i++)
        {
            if (string.IsNullOrWhiteSpace(request.Lines[i].Text)) throw new VoiceException($"La frase {i + 1} está vacía.");
            if (request.Lines[i].Text.Length > 20_000) throw new VoiceException($"La frase {i + 1} supera los 20 000 caracteres. Divide el subtítulo.");
        }

        var lines = new List<DubbedLine>(count);
        var ends = new List<Time>();
        for (int i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DubbingCue cue = request.Source.Cues[i];
            VoiceSettings settings = request.Lines[i].Clamped();
            double from = (double)i / count, to = (i + 1.0) / count;
            double mid = request.Fit ? from + ((to - from) * 0.65) : to;
            report(from, $"Generando frase {i + 1} de {count}…");
            DubbedAudio audio = await MakeAsync(settings, from, mid).ConfigureAwait(false);
            if (request.Fit && audio.Duration > cue.Duration && settings.Speed < VoiceSettings.MaxSpeed)
            {
                // Se pide una segunda lectura algo más rápida, sin cortar fonemas ni deformar el tono.
                double factor = Math.Min(1.35, 1.02 * audio.Duration.Ticks / cue.Duration.Ticks);
                double speed = Math.Round(Math.Min(VoiceSettings.MaxSpeed, settings.Speed * factor), 3);
                report(mid, $"Ajustando frase {i + 1} de {count}…");
                DubbedAudio faster = await MakeAsync(settings with { Speed = speed }, mid, to).ConfigureAwait(false);
                if (faster.Duration < audio.Duration) audio = faster;
            }

            // Un exceso puede ocupar el silencio siguiente. Solo al solaparse dos frases hace falta otra pista.
            int lane = ends.FindIndex(end => end <= cue.Start);
            if (lane < 0)
            {
                lane = ends.Count;
                ends.Add(Time.Zero);
            }

            ends[lane] = cue.Start + audio.Duration;
            lines.Add(new DubbedLine(cue, audio, lane, audio.Settings.Speed != settings.Speed));
        }

        cancellationToken.ThrowIfCancellationRequested();
        report(1, "Doblaje listo para revisar.");
        return new DubbingReview(request.Source, lines, ends.Count);

        async Task<DubbedAudio> MakeAsync(VoiceSettings settings, double from, double to)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_cache.TryGetValue(settings, out DubbedAudio? saved)) return saved;
            SynthesizedVoice voice = await speak(settings, from, to).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (voice.Samples.Length == 0 || voice.SampleRate is < 8000 or > 192000)
                throw new VoiceException("El módulo no generó audio válido para la frase.");

            Directory.CreateDirectory(_directory);
            string path = Path.Combine(_directory, FormattableString.Invariant($"{++_index:0000} - ") + VoiceFiles.FileName(settings));
            _pending.Add(path);
            VoiceFiles.SaveAt(path, settings, voice);
            cancellationToken.ThrowIfCancellationRequested();
            var audio = new DubbedAudio(path, settings, voice.Samples.Length, voice.SampleRate);
            _cache.Add(settings, audio);
            return audio;
        }
    }

    /// <summary>Solo el audio incorporado al proyecto sobrevive al cierre, también para rehacer.</summary>
    public void Keep(DubbingReview review)
    {
        foreach (DubbedLine line in review.Lines) _pending.Remove(line.Audio.Path);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (string path in _pending)
        {
            string sidecar = VoiceFiles.SidecarOf(path);
            Delete(path);
            Delete(sidecar);
            Delete(path + ".tmp");
            Delete(sidecar + ".tmp");
        }

        try
        {
            if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: false);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        static void Delete(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}

using Rodaje.Analysis;
using Rodaje.Analysis.Ducking;
using Rodaje.Analysis.Silence;
using Rodaje.App.Services.Modules;
using Rodaje.App.Views.Subtitles;
using Rodaje.App.Views.Vision;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Media.Video;
using Rodaje.Modules.Protocol;

namespace Rodaje.App.Views.Analysis;

internal sealed record MontageOptions(MontagePreset Preset, int Seconds, double Pace, bool Captions, bool Fill, bool LanguageModel)
{
    public bool RaiseCaptions { get; init; }
}

internal sealed record MontagePlan(IReadOnlyList<MontageCut> Cuts, string Method, IReadOnlyList<string> Warnings)
{
    internal const string MissingCaptions = "No hay palabras para subtitular en la selección.";

    // En la revisión se pueden descartar precisamente los cortes que contenían voz.
    internal MontagePlan CheckCaptions(Sequence draft, bool requested) =>
        !requested || draft.VideoTracks.Exists(t => t.Role == TrackRoles.Subtitles && t.Clips.Count > 0) || Warnings.Contains(MissingCaptions)
            ? this : this with { Warnings = [.. Warnings, MissingCaptions] };
}

internal static class MontageAnalysis
{
    // Acota la memoria de Silero y Whisper incluso con sesiones de juego largas.
    private const int BlockSeconds = 300;

    internal static async Task<MontagePlan> PlanAsync(Project snapshot, IReadOnlyList<MontageSource> inputs, MontageOptions options,
        ModuleManager? modules, IProgress<(double Fraction, string Message)>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var signals = new List<MontageSignals>();
        var candidates = new List<MontageCut>();
        var warnings = new HashSet<string>(StringComparer.Ordinal);
        var preset = options.Preset;
        var methods = new HashSet<string>(StringComparer.Ordinal);
        bool rank = preset.Ranked && options.LanguageModel && modules is not null && StoryRanker.Available(modules);
        for (int i = 0; i < inputs.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            MontageSource source = inputs[i];
            var media = source.Media;
            bool useMotion = source.Moving && preset.Style is not (MontageStyle.Vlog or MontageStyle.Narration);
            var voice = new List<TimeRange>();
            var speech = new List<SpeechSegment>();
            var levels = new List<double>();
            string method = "";
            void Report(double p, string what) => progress?.Report(((i + p) / inputs.Count * 0.93, $"{what} · {i + 1}/{inputs.Count} · {media.Name}"));
            if (media.HasAudio)
            {
                var stored = snapshot.FindTranscript(media.Id);
                if (stored is not null)
                {
                    speech.AddRange(AutoSubtitles.ToSequence(new Clip { SourceIn = source.In, SourceOut = source.Out }, stored));
                    methods.Add("Transcripción del proyecto");
                }

                bool needText = (options.Captions || rank) && speech.Count == 0;
                var whisper = needText ? modules?.FindByFunction(AutoSubtitles.Function) : null;
                if (needText && whisper is null)
                {
                    warnings.Add("Sin transcripción disponible. Instala Subtítulos automáticos para generar texto.");
                }

                IVoiceActivityDetector detector = modules is null ? new EnergyVoiceDetector() : new ModuleVoiceDetector(modules, new EnergyVoiceDetector());
                for (Time at = source.In; at < source.Out;)
                {
                    token.ThrowIfCancellationRequested();
                    Time end = Time.Min(at + Time.FromSeconds(BlockSeconds), source.Out);
                    Time offset = at - source.In;
                    double fraction = offset.ToSeconds() / source.Seconds * (useMotion ? 0.5 : 1);
                    Report(fraction, "Analizando voz y sonido");
                    var envelope = new LevelEnvelope(ClipAudioSource.SampleRate, ClipAudioSource.Channels, MontagePlanner.SoundStep);
                    var vad = detector.Begin(envelope.SampleRate, envelope.Channels);
                    await Task.Run(() => ClipAudioSource.Decode(media.Path, at, end, new AudioFanOut(envelope, vad), null, token), token).ConfigureAwait(false);
                    levels.AddRange(envelope.Levels);
                    var ranges = await vad.FinishAsync(token).ConfigureAwait(false);
                    method = vad.MethodName;
                    methods.Add(method);
                    voice.AddRange(ranges.Select(r => new TimeRange(offset.ToSeconds() + r.Start, offset.ToSeconds() + r.End)));
                    if (whisper is not null)
                    {
                        try
                        {
                            Report(fraction, "Transcribiendo en el equipo");
                            var transcript = await AutoSubtitles.RunAsync(modules!, whisper, media.Path, (at, end), "auto", "Montaje · transcribir", token).ConfigureAwait(false);
                            speech.AddRange(AutoSubtitles.ToSequence(new Clip { SourceIn = at, SourceOut = end, Start = offset }, transcript));
                            methods.Add("Whisper");
                        }
                        catch (ModuleException ex)
                        {
                            token.ThrowIfCancellationRequested();
                            warnings.Add(ModuleManager.Friendly(whisper, ex));
                            whisper = null;
                        }
                    }

                    at = end;
                }
            }

            double step = Math.Max(0.5, source.Seconds / 43200);
            IReadOnlyList<double> motion = [];
            if (useMotion)
            {
                double start = media.HasAudio ? 0.5 : 0;
                Report(start, "Buscando cambios de imagen");
                motion = await Task.Run(() => Motion(source, step, preset.Style, p => Report(start + (p * (1 - start)), "Analizando movimiento"), token), token).ConfigureAwait(false);
                methods.Add("Movimiento");
            }

            var signal = new MontageSignals(source, voice, levels, motion, step, speech, method);
            signals.Add(signal);
            candidates.AddRange(MontagePlanner.Candidates(preset, signal, options.Pace));
        }

        var ranked = new List<MontageCut>();
        if (rank)
        {
            // El modelo recibe solo extractos de momentos diferentes, con índices relativos a esta tanda.
            var windows = new MontageBuilder.TranscriptWindows();
            var excerpts = candidates.OrderByDescending(c => c.Score).Select(c => (Cut: c, Text: MontagePlanner.Excerpt(c, windows)))
                .Where(e => e.Text.Length > 0).Take(6).ToArray();
            if (excerpts.Length > 1)
            {
                progress?.Report((0.94, "Qwen está comparando los momentos de la transcripción"));
                var order = await StoryRanker.RankAsync(modules!, preset.RankingName,
                    [.. excerpts.Select(e => MontageDialogue.Excerpt(e.Text, preset.Style))], token).ConfigureAwait(false);
                ranked.AddRange(order.Distinct().Where(i => (uint)i < (uint)excerpts.Length).Select(i => excerpts[i].Cut));
                if (ranked.Count > 0)
                {
                    methods.Add("Qwen");
                }
                else
                {
                    warnings.Add("Qwen no devolvió una selección utilizable. Se usó el análisis audiovisual.");
                }
            }
        }

        token.ThrowIfCancellationRequested();
        var cuts = MontagePlanner.Select(preset, signals, candidates, options.Seconds, ranked);
        if (options.Captions && !cuts.Any(c => c.Input.Transcript.Count > 0))
        {
            warnings.Add(MontagePlan.MissingCaptions);
        }

        progress?.Report((1, "Montaje preparado"));
        return new MontagePlan(cuts, string.Join(" · ", methods), [.. warnings]);
    }

    /// <summary>Solo se pide a Visión que analice los cortes que realmente van a usarse. Cada toma puede tener otro protagonista.</summary>
    internal static async Task<string> FollowFacesAsync(Project project, Sequence draft, ModuleManager modules,
        IProgress<(double Fraction, string Message)>? progress, CancellationToken token)
    {
        if (modules.FindByFunction(VisionTools.ReframeFunction) is not { } module)
            return "Visión no está disponible. Se usó un recorte central.";
        var context = new EditContext(project, draft, GuidIdGenerator.Instance);
        var clips = draft.VideoTracks.SelectMany(t => t.Clips).Where(c => c.Generator is null).ToArray();
        int centered = 0;
        for (int i = 0; i < clips.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            Clip clip = clips[i];
            MediaRef media = project.GetMedia(clip.MediaId);
            progress?.Report(((double)i / clips.Length, $"Encuadrando rostros · {i + 1}/{clips.Length}"));
            try
            {
                var path = await VisionTools.ReframeAsync(modules, module, media.Path, clip, (double)draft.Width / draft.Height,
                    true, 0.5, "Montaje · encuadrar rostros", token).ConfigureAwait(false);
                if (path.DetectedFrames * 4 < path.Frames)
                {
                    centered++;
                    continue;
                }

                MaskEdits.SetTransformKeys(context, clip.Id,
                    [.. path.Keys.Select(k => VisionTools.ToTransform(k, media.Width, media.Height, draft.Width, draft.Height))]);
            }
            catch (Exception ex) when (ex is ModuleException or IOException or Rodaje.Media.MediaException)
            {
                token.ThrowIfCancellationRequested();
                return "Se conservó el centro en los planos pendientes. " + (ex is ModuleException error ? ModuleManager.Friendly(module, error) : ex.Message);
            }
        }

        return centered == 0 ? "" : $"Recorte central en {centered} de {clips.Length} planos sin rostro claro.";
    }

    internal static double[] Motion(MontageSource source, double step, MontageStyle style, Action<double> report, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int count = (int)Math.Ceiling(source.Seconds / step);
        if (count <= 0) return [];
        bool guide = style == MontageStyle.Walkthrough;
        int stride = Stride(count, guide);
        int spacing = MontageMotion.Spacing(stride, step, guide);
        bool refine = !guide && spacing > 1;
        var samples = MontageMotion.Read(source, count, step, spacing, p => report(refine ? p * 0.6 : p), token);
        // En una sesión larga faltan solo los interiores de los mejores intervalos. Sus extremos ya están leídos.
        ThumbnailDecoder? extra = null;
        try
        {
            byte[]? Sample(int index)
            {
                token.ThrowIfCancellationRequested();
                if (index % spacing == 0 || index == count - 1) return samples[index];
                extra ??= ThumbnailDecoder.Open(source.Media.Path);
                return MontageMotion.Sample(extra, source.In + Time.FromSeconds(index * step), token);
            }

            double[] changes = Measure(count, guide, Sample, p =>
            {
                if (refine && p > 0.6) report(p);
            });
            token.ThrowIfCancellationRequested();
            return changes;
        }
        finally
        {
            extra?.Dispose();
        }
    }

    private static int Stride(int count, bool guide) => Math.Max(1, (int)Math.Ceiling(count / (guide ? 2400.0 : 600.0)));

    /// <summary>Compara miniaturas entre dos instantes y sitúa cada cambio dentro de ese intervalo.
    /// En tomas largas vuelve a medir con más detalle los intervalos más activos.</summary>
    internal static double[] Measure(int count, bool guide, Func<int, byte[]?> sample, Action<double> report)
    {
        var changes = new double[count];
        int stride = Stride(count, guide);
        static double Delta(byte[]? a, byte[]? b)
        {
            if (a is null || b is null || a.Length == 0 || a.Length != b.Length) return 0;
            int sum = 0;
            for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
            return sum / (255.0 * a.Length);
        }

        var intervals = new List<(int Start, int End, double Score)>();
        byte[]? previous = sample(0);
        int last = 0;
        while (last < count - 1)
        {
            int next = Math.Min(count - 1, last + stride);
            byte[]? current = sample(next);
            double delta = Delta(previous, current);
            if (guide)
            {
                // En una guía se conserva el paso completo aunque no haya voz.
                Array.Fill(changes, delta, last, next - last);
            }
            else if (stride == 1)
            {
                changes[last] = delta;
            }
            else if (delta > 0)
            {
                intervals.Add((last, next, delta));
                changes[(last + next) / 2] = delta * 0.35;
            }

            previous = current;
            last = next;
            if (last % 8 == 0) report((double)last / count * (guide || stride == 1 ? 1 : 0.6));
        }

        int inspected = 0;
        int limit = Math.Min(intervals.Count, Math.Max(8, 900 / stride));
        if (limit == 0 && !guide && stride > 1) report(1);
        foreach (var span in intervals.OrderByDescending(s => s.Score).Take(limit).OrderBy(s => s.Start))
        {
            previous = sample(span.Start);
            for (int i = span.Start; i < span.End; i++)
            {
                var current = sample(i + 1);
                changes[i] = Delta(previous, current);
                previous = current;
            }

            report(0.6 + (0.4 * ++inspected / limit));
        }

        return changes;
    }
}

using Rodaje.Analysis;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Views.Analysis;

internal enum MontageStyle
{
    Vlog, Narration, Gameplay, Walkthrough, Short, Highlights, Comedy, Travel,
}

internal sealed record MontagePreset(MontageStyle Style, string Label, string Help, int TargetSeconds = 0)
{
    public static IReadOnlyList<MontagePreset> All { get; } =
    [
        new(MontageStyle.Vlog, "Vlog y entrevistas", "Conserva las intervenciones en orden y acorta pausas largas. Deja aire antes y después de cada frase."),
        new(MontageStyle.Narration, "Voz en off con material", "Mantiene la narración completa. Alterna planos de apoyo sin su audio y busca cortes en las pausas."),
        new(MontageStyle.Gameplay, "Gameplay", "Busca acción, cambios de imagen y reacciones. Deja tiempo para ver la jugada y su resultado.", 90),
        new(MontageStyle.Walkthrough, "Guía paso a paso · walkthrough", "Respeta el orden y conserva tanto explicaciones como actividad en pantalla. Recorta esperas largas."),
        new(MontageStyle.Short, "TikTok · Reels · Shorts", "Monta en vertical 9:16, busca una idea completa o un momento destacado y deja los subtítulos en una pista editable.", 30),
        new(MontageStyle.Highlights, "Mejores momentos", "Elige momentos distintos con cambios de ritmo, voz o imagen y los ordena como en la grabación.", 60),
        new(MontageStyle.Comedy, "Humor", "Busca posibles remates y deja contexto para entender el chiste. Con una transcripción puede conservar una anécdota entera.", 45),
        new(MontageStyle.Travel, "Viajes y recuerdos", "Elige un tramo activo de cada toma y alterna planos cortos en orden. También admite fotos.", 30),
    ];

    public bool Ranked => Style is MontageStyle.Gameplay or MontageStyle.Short or MontageStyle.Highlights or MontageStyle.Comedy;
    public string RankingName => Style == MontageStyle.Short ? "TikTok" : Label;
}

/// <summary>Tiempos de análisis relativos a la entrada. Solo se transportan niveles y muestras reducidas entre etapas.</summary>
internal sealed record MontageSource(MediaRef Media, Time In, Time Out)
{
    public double Seconds => (Out - In).ToSeconds();
    public bool Moving => Media.HasVideo && !Media.IsStillImage;
}

internal sealed record MontageSignals(MontageSource Source, IReadOnlyList<TimeRange> Speech, IReadOnlyList<double> Sound,
    IReadOnlyList<double> Motion, double MotionStep, IReadOnlyList<SpeechSegment> Transcript, string Method);

internal sealed record MontageCut(MontageSignals Input, double Start, double End, double Score, string Reason)
{
    public double Length => End - Start;
    public double? PeakTime { get; init; }
}

internal static class MontagePlanner
{
    public const double SoundStep = 0.25;

    /// <summary>Una pausa normal o un cambio de locutor breve no provoca un salto de imagen.</summary>
    internal static List<MontageCut> Candidates(MontagePreset preset, MontageSignals input, double pace)
    {
        double duration = input.Source.Seconds;
        if (duration <= 0)
        {
            return [];
        }

        if (preset.Style == MontageStyle.Narration)
        {
            return [new(input, 0, duration, 1, "Narración completa")];
        }

        if (preset.Style is MontageStyle.Vlog or MontageStyle.Walkthrough)
        {
            bool guide = preset.Style == MontageStyle.Walkthrough;
            var keep = new List<TimeRange>(input.Speech);
            foreach (SpeechSegment phrase in input.Transcript)
            {
                if (phrase.Words is { Count: > 0 } words)
                {
                    keep.AddRange(words.Select(w => new TimeRange(w.Start.ToSeconds(), w.End.ToSeconds())));
                }
                else
                {
                    keep.Add(new TimeRange(phrase.Start.ToSeconds(), phrase.End.ToSeconds()));
                }
            }
            if (guide)
            {
                for (int i = 0; i < input.Motion.Count; i++)
                {
                    if (input.Motion[i] > 0.026)
                    {
                        keep.Add(new TimeRange(Math.Max(0, (i - 1) * input.MotionStep), (i + 1) * input.MotionStep));
                    }
                }
            }

            double padding = (guide ? 1.15 : 0.22) / pace;
            double pause = (guide ? 3.75 : 0.85) / pace;
            var spans = new List<MontageCut>();
            foreach (TimeRange range in keep.OrderBy(r => r.Start))
            {
                double start = Math.Max(range.Start - padding, 0), end = Math.Min(range.End + padding, duration);
                if (end <= start)
                {
                    continue;
                }

                if (spans.Count != 0 && spans[^1].End + pause - (2 * padding) >= start)
                {
                    spans[^1] = spans[^1] with { End = Math.Max(spans[^1].End, end) };
                }
                else
                {
                    spans.Add(new(input, start, end, 1, guide ? "Paso o explicación" : "Intervención"));
                }
            }

            if (spans.Count == 0)
            {
                spans.Add(new(input, 0, duration, 0, "Sin actividad clara, se conserva la toma"));
            }

            return spans;
        }

        double length = preset.Style switch
        {
            MontageStyle.Comedy => 10,
            MontageStyle.Short => 6,
            MontageStyle.Gameplay => 15,
            MontageStyle.Travel => 4,
            _ => 9,
        };
        length = Math.Min(duration, length / pace);
        double pre = preset.Style == MontageStyle.Comedy ? 0.72 : 0.48;
        double floor = Percentile(input.Sound, 0.30), peak = Percentile(input.Sound, 0.95);
        double motionPeak = Math.Max(0.05, Percentile(input.Motion, 0.90));
        var candidates = new List<MontageCut>();
        int speech = 0;
        double step = Math.Max(0.5, duration / 36000);
        // Primero se mide la actividad relativa de la propia toma. Un juego con música fuerte no gana por su volumen absoluto.
        for (double at = Math.Min(step / 2, duration / 2); at < duration; at += step)
        {
            while (speech < input.Speech.Count && input.Speech[speech].End < at - 0.25)
            {
                speech++;
            }

            bool speaking = speech < input.Speech.Count && input.Speech[speech].Start < at + 0.25;
            double level = MaxAt(input.Sound, at, SoundStep, step, -120);
            double before = MaxAt(input.Sound, at - 1.5, SoundStep, 0.75, floor);
            double loudness = Math.Clamp((level - floor) / Math.Max(9, peak - floor), 0, 1);
            double reaction = Math.Clamp((level - before) / 15, 0, 1);
            double movement = Math.Clamp(MaxAt(input.Motion, at, input.MotionStep, step, 0) / motionPeak, 0, 1);
            double score = preset.Style switch
            {
                MontageStyle.Comedy => (reaction * 0.52) + (speaking ? 0.27 : 0) + (loudness * 0.16) + (movement * 0.05),
                MontageStyle.Gameplay => (movement * 0.54) + (loudness * 0.2) + (reaction * 0.18) + (speaking ? 0.08 : 0),
                MontageStyle.Short => (reaction * 0.26) + (speaking ? 0.3 : 0) + (movement * 0.24) + (loudness * 0.2),
                MontageStyle.Travel => (movement * 0.85) + (loudness * 0.15),
                _ => (loudness * 0.3) + (reaction * 0.3) + (movement * 0.3) + (speaking ? 0.1 : 0),
            };
            double from = Math.Clamp(at - (length * pre), 0, duration - length);
            string reason = input.Source.Media.IsStillImage ? "Foto" : score < 0.04 ? "Muestra de la toma"
                : preset.Style == MontageStyle.Comedy && reaction > 0.4 ? "Posible reacción"
                : movement > Math.Max(loudness, reaction) ? "Actividad en pantalla" : speaking ? "Voz y ritmo" : "Cambio de sonido";
            if (candidates.Count == 0 || candidates[^1].Start != from)
            {
                candidates.Add(new(input, from, Math.Min(from + length, duration), score, reason) { PeakTime = at });
            }
            else if (score > candidates[^1].Score)
            {
                candidates[^1] = candidates[^1] with { Score = score, Reason = reason, PeakTime = at };
            }
        }

        // Suprimir máximos vecinos antes de consultar el modelo de lenguaje, evitando versiones del mismo momento.
        var selected = new List<MontageCut>();
        foreach (MontageCut cut in candidates.OrderByDescending(c => c.Score).ThenBy(c => Math.Min(c.Start, duration - c.End)))
        {
            double start = cut.Start, end = cut.End;
            foreach (MontageCut existing in selected)
            {
                if (existing.Start >= end || existing.End <= start) continue;
                if (existing.Start - start > end - existing.End) end = existing.Start;
                else start = existing.End;
            }

            // Un máximo en el centro de una toma breve puede dejar dos buenos fragmentos algo más cortos a sus lados.
            if (end - start < cut.Length * 0.60 || cut.PeakTime < start || cut.PeakTime >= end) continue;
            selected.Add(cut with { Start = start, End = end, Score = cut.Score * (end - start) / cut.Length });
            if (preset.Style == MontageStyle.Travel || selected.Count == 48)
            {
                break;
            }
        }

        return selected;
    }

    internal static string Excerpt(MontageCut cut, MontageBuilder.TranscriptWindows? windows = null) =>
        string.Join(" ", (windows ?? new MontageBuilder.TranscriptWindows()).Text(cut.Input.Transcript,
            Time.FromSeconds(cut.Start), Time.FromSeconds(cut.End))).Trim();

    internal static List<MontageCut> Select(MontagePreset preset, IReadOnlyList<MontageSignals> sources, List<MontageCut> candidates,
        double seconds, IReadOnlyList<MontageCut> ranked)
    {
        if (preset.TargetSeconds == 0)
        {
            return candidates;
        }

        var scores = new Dictionary<MontageCut, double>();
        for (int i = 0; i < ranked.Count; i++)
        {
            scores[ranked[i]] = 0.7 * (ranked.Count - i) / ranked.Count;
        }

        if (sources.Count == 1 && MontageDialogue.Passage(preset.Style, sources[0], seconds, candidates, scores) is { } story)
        {
            return [story];
        }

        var chosen = new List<MontageCut>();
        double remaining = seconds;
        foreach (MontageCut cut in candidates.OrderByDescending(c => c.Score + scores.GetValueOrDefault(c)))
        {
            if (remaining < Math.Min(2, seconds) || (remaining < cut.Length * 0.6 && chosen.Count > 0))
            {
                continue;
            }

            double start = cut.Start, end = cut.End;
            if (cut.Length > remaining)
            {
                double fraction = preset.Style == MontageStyle.Comedy ? 0.72 : 0.48;
                start = Math.Clamp((cut.PeakTime ?? (cut.Start + (fraction * cut.Length))) - (remaining * fraction), start, end - remaining);
                end = start + remaining;
            }

            // Respetar palabras y respiraciones cercanas al corte. La duración elegida es un objetivo aproximado.
            foreach (TimeRange span in cut.Input.Speech)
            {
                if (span.Start > end)
                {
                    break;
                }

                if (span.Start < start && span.End > start && start - span.Start < 0.8)
                {
                    start = Math.Max(0, span.Start - 0.08);
                }

                if (span.Start < end && span.End > end && span.End - end < 0.8)
                {
                    end = Math.Min(cut.Input.Source.Seconds, span.End + 0.08);
                }
            }

            foreach (SpeechSegment phrase in cut.Input.Transcript)
            {
                if (phrase.Start.ToSeconds() > end)
                {
                    break;
                }

                foreach (SpeechWord word in phrase.Words ?? [])
                {
                    double a = word.Start.ToSeconds(), b = word.End.ToSeconds();
                    if (a < start && start < b)
                    {
                        start = a;
                    }

                    if (a < end && end < b)
                    {
                        end = b;
                    }
                }
            }

            foreach (MontageCut taken in chosen.Where(c => ReferenceEquals(c.Input, cut.Input)))
            {
                if (taken.Start < cut.Start)
                {
                    start = Math.Max(start, taken.End);
                }
                else
                {
                    end = Math.Min(end, taken.Start);
                }
            }

            if (end <= start)
            {
                continue;
            }

            chosen.Add(cut with { Start = start, End = end, Reason = scores.ContainsKey(cut) ? "Qwen · " + cut.Reason : cut.Reason });
            remaining -= end - start;
        }

        if (preset.Style == MontageStyle.Short)
        {
            return chosen;
        }

        var order = new Dictionary<MontageSignals, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < sources.Count; i++)
        {
            order[sources[i]] = i;
        }

        var chronological = chosen.OrderBy(c => order[c.Input]).ThenBy(c => c.Start).ToList();
        if (preset.Style == MontageStyle.Highlights) MontageDialogue.AlignHighlights(chronological, seconds);
        var timeline = new List<MontageCut>();
        foreach (var current in chronological)
        {
            if (timeline.Count > 0 && ReferenceEquals(timeline[^1].Input, current.Input))
            {
                MontageCut previous = timeline[^1];
                double gap = current.Start - previous.End;
                // Un salto de uno o dos segundos durante una jugada desorienta más de lo que ahorra.
                if (gap <= 0.001 || (preset.Style == MontageStyle.Gameplay && gap <= 2.25 && gap <= remaining + Math.Min(3, seconds * 0.06)))
                {
                    timeline[^1] = previous with { End = current.End };
                    remaining -= gap;
                    continue;
                }
            }

            timeline.Add(current);
        }

        return timeline;
    }

    private static double Percentile(IReadOnlyList<double> samples, double fraction) =>
        samples.Count == 0 ? -120 : samples.Order().ElementAt((int)((samples.Count - 1) * fraction));

    private static double MaxAt(IReadOnlyList<double> samples, double at, double step, double span, double empty)
    {
        int first = Math.Max(0, (int)Math.Floor(at / step)), last = Math.Min(samples.Count, (int)Math.Ceiling((at + span) / step));
        if (first >= last)
        {
            return empty;
        }

        double highest = samples[first];
        for (int i = first + 1; i < last; i++)
        {
            highest = Math.Max(highest, samples[i]);
        }

        return highest;
    }
}

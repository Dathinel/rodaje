using Rodaje.Core.Editing;

namespace Rodaje.App.Views.Analysis;

/// <summary>Busca un pasaje completo alrededor de los momentos elegidos sin reordenar una conversación.</summary>
internal static class MontageDialogue
{
    private readonly record struct Break(double End, double Next, bool Period, int Words);

    // Un monólogo o una entrevista breve pierden el hilo si se concatenan frases de seis segundos.
    // Si faltan palabras, puntuación o continuidad, queda disponible el montaje por actividad.
    internal static MontageCut? Passage(MontageStyle style, MontageSignals input, double seconds,
        List<MontageCut> candidates, Dictionary<MontageCut, double> scores)
    {
        if (style is not (MontageStyle.Comedy or MontageStyle.Short) || seconds is < 15 or > 60
            || input.Transcript.Count == 0 || input.Source.Seconds <= seconds || candidates.Count == 0) return null;

        bool comedy = style == MontageStyle.Comedy;
        var breaks = Boundaries(input);
        if (breaks.Count < 3) return null;
        double best = double.NegativeInfinity;
        MontageCut? result = null;
        double reference = input.Sound.Count == 0 ? 0 : input.Sound.Order().ElementAt(input.Sound.Count / 2);
        int first = 0;
        double tolerance = Math.Min(3, seconds * 0.11);
        for (int i = 1; i < breaks.Count; i++)
        {
            Break last = breaks[i];
            double gap = last.Next - last.End;
            // El sonido sostenido justo después de la intervención suele ser una reacción del público.
            double reaction = comedy ? Reaction(input.Sound, last.End, gap, reference) : 0;
            double end = last.End + Math.Min(gap, reaction > 0.35 ? 2.4 : 0.26);
            while (first < i && breaks[first].Next < end - seconds - tolerance) first++;
            for (int j = first; j < i; j++)
            {
                Break before = breaks[j];
                double start = Math.Max(before.End, before.Next - 0.16);
                double length = end - start;
                if (length < seconds * 0.76) break;
                if (length > seconds + tolerance || last.Words - before.Words < length * 0.72) continue;
                double value = double.NegativeInfinity;
                MontageCut? anchor = null;
                foreach (MontageCut c in candidates)
                {
                    double peak = c.PeakTime ?? ((c.Start + c.End) / 2);
                    if (peak < start || peak >= end) continue;
                    double placement = (peak - start) / length;
                    double interest = c.Score + scores.GetValueOrDefault(c)
                        - (comedy ? Math.Abs(0.82 - placement) : placement) * 0.35;
                    if (interest <= value) continue;
                    anchor = c;
                    value = interest;
                }

                if (anchor is null) continue;
                value += (last.Period ? 0.8 : 0) + (before.Period ? 0.6 : 0) + reaction * 1.6
                    - Math.Abs(seconds - length) / seconds * 2.2;
                if (value <= best) continue;
                best = value;
                string reason = comedy ? (reaction > 0.35 ? "Contexto y posible reacción" : "Relato con contexto") : "Intervención completa";
                result = anchor with { Start = start, End = end, Reason = scores.ContainsKey(anchor) ? "Qwen · " + reason : reason };
            }
        }

        return result;
    }

    // Para valorar un remate interesa la última frase. Evitar cortar una pareja UTF-16.
    internal static string Excerpt(string text, MontageStyle style)
    {
        const int limit = 110;
        if (text.Length <= limit) return text;
        if (style == MontageStyle.Comedy)
        {
            int start = text.Length - limit;
            return text[(char.IsLowSurrogate(text[start]) ? start + 1 : start)..];
        }

        return text[..(char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit)];
    }

    // Ajustar los extremos del resumen después de repartir el tiempo. Así una frase larga
    // no desplaza otros momentos de la selección. No se atraviesa un pico ni otro corte.
    internal static void AlignHighlights(List<MontageCut> sorted, double seconds)
    {
        double total = sorted.Sum(c => c.Length);
        MontageSignals? previous = null;
        List<Break> boundaries = [];
        int first = 0;
        for (int i = 0; i < sorted.Count; i++)
        {
            MontageCut cut = sorted[i];
            if (cut.Input.Transcript.Count == 0 || cut.PeakTime is not double peak) continue;
            if (!ReferenceEquals(previous, cut.Input))
            {
                boundaries = Boundaries(cut.Input);
                previous = cut.Input;
                first = 0;
            }

            double min = i > 0 && ReferenceEquals(sorted[i - 1].Input, cut.Input) ? sorted[i - 1].End : 0;
            double max = i + 1 < sorted.Count && ReferenceEquals(sorted[i + 1].Input, cut.Input)
                ? sorted[i + 1].Start : cut.Input.Source.Seconds;
            double start = cut.Start, end = cut.End;
            double range = Math.Min(4.5, cut.Length * 0.48);
            double left = range, right = range;
            double? laterStart = null, earlierEnd = null;
            while (first < boundaries.Count && boundaries[first].Next < cut.Start - range) first++;
            for (int j = first; j < boundaries.Count && boundaries[j].End <= cut.End + range; j++)
            {
                var b = boundaries[j];
                if (!b.Period) continue;
                double from = Math.Max(b.End, b.Next - 0.16);
                double to = Math.Min(b.Next, b.End + 0.22);
                if (from >= cut.Start && from <= Math.Min(cut.Start + range, peak - 0.1)) laterStart ??= from;
                if (to <= cut.End && to >= Math.Max(cut.End - range, peak + 0.1)) earlierEnd = to;
                if (from >= min && from <= peak - 0.1 && Math.Abs(from - cut.Start) < left)
                {
                    start = from;
                    left = Math.Abs(from - cut.Start);
                }

                if (to <= max && to >= peak + 0.1 && Math.Abs(to - cut.End) < right)
                {
                    end = to;
                    right = Math.Abs(to - cut.End);
                }
            }

            // Si al expandir a ambos lados nos pasamos del presupuesto, probar los límites
            // interiores antes de renunciar a la puntuación y dejar la frase partida.
            double allowed = cut.Length + Math.Max(0, seconds * 1.12 - total);
            if (end - start > allowed && laterStart is double inside && end - inside >= cut.Length * 0.55)
                start = inside;
            if (end - start > allowed && earlierEnd is double stop) end = stop;
            if (end - start < cut.Length * 0.55 || end - start > allowed + 1e-6) continue;
            // Whisper puede colocar el punto tras el comienzo audible de la frase siguiente.
            // Aprovechar una pausa comprobada sin tocar el cuerpo de la última palabra.
            if (end < cut.Input.Source.Seconds && (i + 1 == sorted.Count || max - end > 0.5))
            {
                var speech = cut.Input.Speech;
                for (int k = 1; k < speech.Count && speech[k].Start <= end; k++)
                {
                    double next = speech[k].Start, priorEnd = speech[k - 1].End;
                    if (end - next > 0.28 || next - priorEnd < 0.22 || next - 0.1 <= peak) continue;
                    end = next - 0.1;
                    break;
                }
            }

            double change = end - start - cut.Length;
            sorted[i] = cut with { Start = start, End = end };
            total += change;
        }
    }

    private static List<Break> Boundaries(MontageSignals input)
    {
        var boundaries = new List<Break>();
        double end = 0;
        int count = 0;
        bool period = true;
        foreach (SpeechSegment segment in input.Transcript)
        {
            foreach (SpeechWord word in segment.Words ?? [])
            {
                double next = Math.Clamp(word.Start.ToSeconds(), 0, input.Source.Seconds);
                if (next >= end && (period || next - end >= 0.55))
                    boundaries.Add(new(end, next, period, count));
                end = Math.Clamp(word.End.ToSeconds(), end, input.Source.Seconds);
                period = EndsSentence(word.Text) && !word.Text.EndsWith("...", StringComparison.Ordinal);
                count++;
            }
        }

        if (count > 0) boundaries.Add(new(end, input.Source.Seconds, period, count));
        return boundaries;
    }

    private static bool EndsSentence(string text)
    {
        for (int i = text.Length - 1; i >= 0; i--)
        {
            if (text[i] is '"' or '\'' or '”' or '’' or '»' or ')' or ' ') continue;
            return text[i] is '.' or '?' or '!' or '…' or '。' or '！' or '？';
        }

        return false;
    }

    private static double Reaction(IReadOnlyList<double> sound, double end, double gap, double reference)
    {
        if (gap < 0.9 || sound.Count == 0) return 0;
        int first = (int)Math.Ceiling(end / MontagePlanner.SoundStep);
        int limit = Math.Min(sound.Count, (int)((end + Math.Min(2.4, gap)) / MontagePlanner.SoundStep));
        int active = 0;
        for (int i = first; i < limit; i++)
        {
            if (sound[i] > Math.Max(-58, reference + 1)) active++;
        }

        return Math.Min(active / 6d, 1);
    }
}

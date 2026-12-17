namespace Rodaje.Analysis.Speech;

internal sealed record VoiceSample(int First, int Count, double[] Features, int Frames);

/// <summary>Agrupación determinista con centros ponderados por la cantidad de voz. Nunca compara todos los pares de tramos.</summary>
internal static class SpeakerClusters
{
    public static SpeakerSpan[] Group(List<VoiceSample> samples, int requested, CancellationToken cancellationToken)
    {
        if (samples.Count == 0) return [];
        // Los fragmentos muy cortos se clasifican al final: una interjección no debe crear otra voz por sí sola.
        VoiceSample[] reliable = [.. samples.Where(s => s.Frames >= 18)];
        if (reliable.Length < Math.Max(2, requested)) reliable = [.. samples];
        double[][] centers = Fit(reliable, requested == 0 ? 1 : Math.Min(requested, reliable.Length), cancellationToken);
        if (requested == 0)
        {
            for (int k = 2; k <= Math.Min(4, reliable.Length); k++)
            {
                double[][] candidate = Fit(reliable, k, cancellationToken);
                if (candidate.Length < k || !Distinct(reliable, candidate)) break;
                centers = candidate;
            }
        }

        var spans = new SpeakerSpan[samples.Count];
        var names = new Dictionary<int, int>();
        for (int i = 0; i < samples.Count; i++)
        {
            if ((i & 255) == 0) cancellationToken.ThrowIfCancellationRequested();
            VoiceSample sample = samples[i];
            int nearest = Nearest(sample.Features, centers, out double distance, out double next);
            names.TryAdd(nearest, names.Count + 1);
            bool uncertain = sample.Frames < 18 || distance > next * 0.62 || distance > 36;
            spans[i] = new SpeakerSpan(sample.First, sample.Count, names[nearest], uncertain);
        }

        // Evitar que una sola sílaba dudosa entre dos tramos de la misma voz corte una frase.
        for (int i = 1; i + 1 < spans.Length; i++)
        {
            if (spans[i].NeedsReview && spans[i].Count <= 2 && spans[i - 1].Group == spans[i + 1].Group
                && spans[i - 1].FirstWord + spans[i - 1].Count == spans[i].FirstWord
                && spans[i].FirstWord + spans[i].Count == spans[i + 1].FirstWord)
            {
                spans[i] = spans[i] with { Group = spans[i - 1].Group };
            }
        }

        return spans;
    }

    private static double[][] Fit(VoiceSample[] samples, int count, CancellationToken cancellationToken)
    {
        int size = samples[0].Features.Length;
        var average = new double[size];
        foreach (VoiceSample sample in samples)
        {
            for (int c = 0; c < size; c++) average[c] += sample.Features[c] / samples.Length;
        }

        if (count == 1) return [average];
        var centers = new double[count][];
        var distances = new double[samples.Length];
        for (int k = 0; k < count; k++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int farthest = 0;
            for (int i = 0; i < samples.Length; i++)
            {
                double[] features = samples[i].Features;
                distances[i] = k switch
                {
                    0 => Distance(features, average),
                    1 => Distance(features, centers[0]),
                    _ => Math.Min(distances[i], Distance(features, centers[k - 1])),
                };
                if (distances[i] > distances[farthest]) farthest = i;
            }

            if (distances[farthest] < 1e-8) return k == 0 ? [average] : centers[..k];
            centers[k] = samples[farthest].Features;
        }

        int[] assigned = new int[samples.Length];
        for (int pass = 0; pass < 20; pass++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sums = new double[count][];
            var weights = new double[count];
            for (int k = 0; k < count; k++) sums[k] = new double[size];
            bool changed = false;
            for (int i = 0; i < samples.Length; i++)
            {
                double[] features = samples[i].Features;
                int label = Nearest(features, centers, out _, out _);
                changed |= assigned[i] != label;
                assigned[i] = label;
                double weight = Math.Min(samples[i].Frames, 80);
                weights[label] += weight;
                for (int c = 0; c < size; c++) sums[label][c] += features[c] * weight;
            }

            for (int k = 0; k < count; k++)
            {
                if (weights[k] == 0) continue;
                for (int c = 0; c < size; c++) sums[k][c] /= weights[k];
                centers[k] = sums[k];
            }

            if (!changed) break;
        }

        return centers;
    }

    private static bool Distinct(VoiceSample[] samples, double[][] centers)
    {
        var counts = new int[centers.Length];
        var scatter = new double[centers.Length];
        foreach (VoiceSample sample in samples)
        {
            int nearest = Nearest(sample.Features, centers, out double distance, out _);
            counts[nearest]++;
            scatter[nearest] += distance;
        }

        for (int i = 0; i < centers.Length; i++)
        {
            if (counts[i] == 0) return false;
            for (int j = 0; j < i; j++)
            {
                // Exigir más separación cuando solo hay un ejemplo de una de las voces.
                double minimum = Math.Min(counts[i], counts[j]) < 2 ? 64 : 28;
                double variance = scatter[i] / counts[i] + scatter[j] / counts[j];
                if (Distance(centers[i], centers[j]) < Math.Max(minimum, 1.4 * variance)) return false;
            }
        }

        return true;
    }

    private static int Nearest(double[] x, double[][] centers, out double distance, out double next)
    {
        int nearest = 0;
        distance = next = double.PositiveInfinity;
        for (int k = 0; k < centers.Length; k++)
        {
            double d = Distance(x, centers[k]);
            if (d < distance)
            {
                next = distance;
                distance = d;
                nearest = k;
            }
            else if (d < next)
            {
                next = d;
            }
        }

        return nearest;
    }

    private static double Distance(double[] x, double[] y)
    {
        double distance = 0;
        for (int i = 0; i < x.Length; i++)
        {
            double delta = x[i] - y[i];
            distance += delta * delta;
        }

        return distance;
    }
}

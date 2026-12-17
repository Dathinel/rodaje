using Rodaje.App.Services.Format;
using Rodaje.App.Services.Modules;
using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Views.Vision;

/// <summary>Referencia efímera de color de ropa. Cada plano empieza sin posición previa. Una ausencia o
/// una coincidencia ambigua deja el cuadro sin detecciones en lugar de cambiar de sujeto.</summary>
internal sealed class ShotContinuity
{
    private double[]? _reference;
    private DetectedBox? _previous;
    private int _missed;

    public int Matches { get; private set; }

    public void StartShot()
    {
        Matches = 0;
        _previous = null;
        _missed = 0;
    }

    internal IReadOnlyList<DetectedBox> Choose(ReadOnlySpan<byte> pixels, int width, int height, bool faces, IReadOnlyList<DetectedBox> detections)
    {
        double best = double.NegativeInfinity, second = double.NegativeInfinity;
        DetectedBox picked = default;
        double[]? selected = null;
        foreach (DetectedBox b in detections)
        {
            if (b.Width <= 0 || b.Height <= 0 || b.Width > 1.1 || b.Height > 1.1 || b.X >= 1 || b.Y >= 1
                || b.X + b.Width <= 0 || b.Y + b.Height <= 0 || b.Score < 0.35)
            {
                continue;
            }

            double[]? histogram = Sample(pixels, width, height, b, faces);
            if (histogram is null)
            {
                continue;
            }

            double score = b.Width * b.Height * b.Score;
            if (_reference is not null)
            {
                // Intersección de histogramas normalizados. La cercanía solo sirve para desempatar dentro del plano.
                double similarity = 0;
                for (int i = 0; i < histogram.Length; i++)
                {
                    similarity += Math.Min(histogram[i], _reference[i]);
                }

                double near = _previous is { } prev
                    ? Math.Max(0, 1 - (Math.Abs(prev.X - b.X) + Math.Abs(prev.Y - b.Y)) / Math.Max(0.1, prev.Height)) : 0;
                if (similarity < 0.48 - (0.12 * near))
                {
                    continue;
                }

                score = similarity + (0.2 * near) + (0.04 * b.Score);
            }

            if (score > best)
            {
                second = best;
                (best, picked, selected) = (score, b, histogram);
            }
            else
            {
                second = Math.Max(second, score);
            }
        }

        if (selected is null || (_reference is not null && best - second < 0.06))
        {
            if (++_missed >= 3)
            {
                _previous = null;
            }

            return [];
        }

        _reference ??= selected;
        _previous = picked;
        _missed = 0;
        Matches++;
        return [picked];
    }

    private static double[]? Sample(ReadOnlySpan<byte> pixels, int width, int height, DetectedBox b, bool faces)
    {
        // En el modo rostro se busca la prenda justo debajo de la cara. Un primerísimo primer plano puede no mostrarla.
        double cx = b.X + (0.5 * b.Width);
        double radius = (faces ? 0.52 : 0.27) * b.Width;
        int left = Math.Clamp((int)((cx - radius) * width), 0, width);
        int right = Math.Clamp((int)((cx + radius) * width), 0, width);
        int top = Math.Clamp((int)((b.Y + ((faces ? 1.15 : 0.24) * b.Height)) * height), 0, height);
        int bottom = Math.Clamp((int)((b.Y + ((faces ? 1.95 : 0.60) * b.Height)) * height), 0, height);
        if (right - left < 3 || bottom - top < 3)
        {
            return null;
        }

        double[] bins = new double[68];
        int count = 0;
        for (int y = top; y < bottom; y += Math.Max(1, (bottom - top) / 16))
        {
            for (int x = left; x < right; x += Math.Max(1, (right - left) / 16))
            {
                int i = ((y * width) + x) * 4;
                int blue = pixels[i], green = pixels[i + 1], red = pixels[i + 2];
                int sum = red + green + blue;
                int bin = Math.Max(red, Math.Max(green, blue)) - Math.Min(red, Math.Min(green, blue)) < 24
                    ? 64 + (sum / 192) : (Math.Min(7, (8 * red) / sum) * 8) + Math.Min(7, (8 * green) / sum);
                bins[bin]++;
                count++;
            }
        }

        for (int i = 0; i < bins.Length; i++)
        {
            bins[i] /= count;
        }

        return bins;
    }
}

internal sealed record FramedShot(Clip Clip, MediaRef Media, ReframePlan Plan)
{
    /// <summary>Una instantánea para todos los planos, independientemente de cuántos clips se seleccionaron.</summary>
    internal static ModuleProposal Proposal(Sequence sequence, int width, int height, IReadOnlyList<FramedShot> shots)
    {
        const string title = "Reencuadre automático";
        string id = sequence.Id;
        Rational rate = sequence.FrameRate;
        bool resize = width != sequence.Width || height != sequence.Height;
        var edits = new List<(string Id, TransformKey[] Keys)>();
        var marks = new List<PreviewMark>();
        foreach (FramedShot shot in shots)
        {
            TransformKey[] keys = [.. shot.Plan.Keys.Select(k => VisionTools.ToTransform(k, shot.Media.Width, shot.Media.Height, width, height))];
            edits.Add((shot.Clip.Id, keys));
            var map = shot.Clip.TimeMap;
            foreach (TransformKey key in keys)
            {
                Time time = map.TimelineOf(key.Time);
                marks.Add(new PreviewMark(PreviewMarkKind.Keyframe, time, time));
            }
        }

        return new ModuleProposal(title, id, marks, _ =>
        {
            var command = new SequenceEditCommand(title, id, ctx =>
            {
                foreach ((string clipId, TransformKey[] keys) in edits)
                {
                    MaskEdits.SetTransformKeys(ctx, clipId, keys);
                }
            });
            return resize ? [SequenceFormatEdit.Command(id, width, height, rate, ClipFit.Fit), command] : [command];
        });
    }
}

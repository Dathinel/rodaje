using Rodaje.Core.Effects;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using static Rodaje.Core.Model.KeyframeMath;

namespace Rodaje.Core.Editing;

/// <summary>
/// Mantiene los keyframes de los efectos de pista (en tiempo de la secuencia) pegados al contenido cuando una edición lo
/// corre: ripple, insertar con ripple, cerrar huecos y reordenar la principal.
/// </summary>
/// <remarks>
/// Cada tramo que se mueve se lleva sus keyframes y gana uno en cada borde con el valor que tenía ahí, así la curva no
/// cambia dentro de él aunque cambien sus vecinos; lo que cae en un tramo borrado o tapado se pierde. Los bordes que no
/// hacen falta se quitan. Un tramo con suavizado cortado por un borde conserva la parte correspondiente de su curva.
/// </remarks>
public static class TrackKeyframes
{
    private const long Open = long.MaxValue;
    private const long Unbounded = long.MinValue;

    /// <summary>Fin de un tramo que llega hasta el final de la secuencia.</summary>
    public static Time ToTheEnd { get; } = Time.FromTicks(Open);

    /// <summary>Tramo <c>[Start, End)</c> de la secuencia que se corre <c>Delta</c> ticks; <c>End</c> puede ser <see cref="ToTheEnd"/>.</summary>
    public readonly record struct Piece(Time Start, Time End, Time Delta);

    /// <summary>Corre en <paramref name="delta"/> lo que hay desde <paramref name="from"/>; si se cierra, lo que había entre medio se borra.</summary>
    public static void Shift(Track track, Time from, Time delta, IReadOnlySet<Clip>? exclude = null)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (delta != Time.Zero && HasKeyframes(track))
        {
            List<(long Start, long End, long Delta)> pieces = [(from.Ticks, Open, delta.Ticks)];
            foreach (Clip clip in track.Clips.Where(c => exclude?.Contains(c) == true))
            {
                // Ni el origen ni el destino de un tramo móvil pueden pisar automatización excluida.
                Cut(clip.Start.Ticks, clip.End.Ticks);
                Cut(clip.Start.Ticks - delta.Ticks, clip.End.Ticks - delta.Ticks);
            }

            Remap(track, pieces);

            void Cut(long start, long end)
            {
                var remaining = new List<(long Start, long End, long Delta)>();
                foreach (var piece in pieces)
                {
                    if (end <= piece.Start || start >= piece.End) remaining.Add(piece);
                    else
                    {
                        if (piece.Start < start) remaining.Add((piece.Start, start, piece.Delta));
                        if (piece.End > end) remaining.Add((end, piece.End, piece.Delta));
                    }
                }

                pieces = remaining;
            }
        }
    }

    /// <summary>Mueve cada tramo con sus keyframes; lo que no se mueve ni recibe un tramo queda igual y lo tapado se pierde.</summary>
    /// <remarks>Los destinos no pueden solaparse entre sí.</remarks>
    public static void Move(Track track, IEnumerable<Piece> pieces)
    {
        ArgumentNullException.ThrowIfNull(track);
        ArgumentNullException.ThrowIfNull(pieces);
        if (HasKeyframes(track))
        {
            Remap(track, [.. pieces.Select(p => (p.Start.Ticks, p.End.Ticks, p.Delta.Ticks))]);
        }
    }

    private static bool HasKeyframes(Track track) =>
        track.Effects.Exists(e => e.Parameters.Values.Any(p => p.Keyframes.Count > 0));

    private static void Remap(Track track, List<(long Start, long End, long Delta)> moved)
    {
        List<(long Start, long End, long Delta)> pieces = [.. moved, .. Untouched(moved)];
        foreach (EffectInstance effect in track.Effects)
        {
            EffectDefinition? definition = EffectRegistry.Find(effect.Type);
            foreach ((string name, Parameter parameter) in effect.Parameters)
            {
                if (parameter.Keyframes.Count > 0)
                {
                    Remap(parameter, pieces, definition?.FindParameter(name));
                }
            }
        }
    }

    /// <summary>Lo que no es origen ni destino de ningún tramo: se queda donde está.</summary>
    private static IEnumerable<(long Start, long End, long Delta)> Untouched(List<(long Start, long End, long Delta)> moved)
    {
        List<(long Start, long End)> covered =
        [
            .. moved.Select(p => (p.Start, p.End)),
            .. moved.Select(p => (p.Start + p.Delta, p.End == Open ? Open : p.End + p.Delta)),
        ];
        covered.Sort();
        long cursor = Unbounded;
        foreach ((long start, long end) in covered)
        {
            if (start > cursor)
            {
                yield return (cursor, start, 0);
            }

            cursor = Math.Max(cursor, end);
        }

        if (cursor != Open)
        {
            yield return (cursor, Open, 0);
        }
    }

    private static void Remap(Parameter parameter, List<(long Start, long End, long Delta)> pieces, ParameterDefinition? definition)
    {
        List<Keyframe> old = parameter.Keyframes;
        var result = new List<(Keyframe Key, bool Added)>();
        foreach ((long start, long end, long delta) in pieces)
        {
            int first = result.Count;
            int source = start == Unbounded ? 0 : Parameter.FirstAtOrAfter(old, Time.FromTicks(start));
            if (start != Unbounded && start + delta >= 0 && (source == old.Count || old[source].Time.Ticks != start))
            {
                result.Add((Boundary(start), true));
            }

            while (source < old.Count && (end == Open || old[source].Time.Ticks < end))
            {
                result.Add((old[source++], false));
            }

            long last = end == Open ? Unbounded : end - 1;
            if (last != Unbounded && last > start && last + delta >= 0
                && (result.Count == first || result[^1].Key.Time.Ticks != last))
            {
                result.Add((Boundary(last), true));
            }

            for (int i = first; i + 1 < result.Count; i++)
            {
                (Keyframe startKey, bool addedFrom) = result[i];
                (Keyframe endKey, bool addedTo) = result[i + 1];
                if (!addedFrom && !addedTo)
                {
                    continue;
                }

                int right = Parameter.FirstAfter(old, startKey.Time);
                if (right == 0 || right == old.Count)
                {
                    result[i] = (startKey with { SpatialOut = null }, addedFrom);
                    result[i + 1] = (endKey with { SpatialIn = null }, addedTo);
                    continue;
                }

                Keyframe a = old[right - 1];
                Keyframe b = old[right];
                if (FirstBreak(a, b, startKey.Time.Ticks, endKey.Time.Ticks) is { } split)
                {
                    endKey = Boundary(split);
                    addedTo = true;
                    result.Insert(i + 1, (endKey, true));
                }

                if (Slice(a, b, startKey, endKey) is { } sliced)
                {
                    result[i] = (sliced.From, addedFrom);
                    result[i + 1] = (sliced.To, addedTo);
                }
                else
                {
                    // Una curva válida puede necesitar más de un tramo para conservar sus controles normalizados.
                    result.Insert(i + 1, (Boundary(startKey.Time.Ticks + ((endKey.Time - startKey.Time).Ticks / 2)), true));
                    i--;
                }
            }

            for (int i = first; delta != 0 && i < result.Count; i++)
            {
                (Keyframe key, bool added) = result[i];
                result[i] = (key with { Time = key.Time + Time.FromTicks(delta) }, added);
            }
        }

        result.Sort((a, b) => a.Key.Time.CompareTo(b.Key.Time));
        // Nunca queda vacía: el tramo que empieza donde termina lo borrado siempre lleva su borde.
        Prune(result);
        old.Clear();
        old.AddRange(result.Select(r => r.Key));

        Keyframe Boundary(long at)
        {
            Time time = Time.FromTicks(at);
            double value = parameter.Evaluate(time);
            return new Keyframe(time, definition?.Clamp(value) ?? value);
        }
    }

    // Las uniones no siempre caen en un tick. Se usan los dos vecinos, sin puntos que interpolar entre ellos.
    private static long? FirstBreak(Keyframe a, Keyframe b, long from, long to)
    {
        ReadOnlySpan<int> breaks = a.Interpolation switch
        {
            Interpolation.EaseInOut => [1],
            Interpolation.Bezier when a.Ease is null => [1],
            Interpolation.Bounce => [4, 8, 10],
            Interpolation.Elastic => [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15],
            _ => [],
        };
        int denominator = a.Interpolation == Interpolation.Bounce ? 11 : a.Interpolation == Interpolation.Elastic ? 16 : 2;
        foreach (int numerator in breaks)
        {
            Int128 scaled = (Int128)(b.Time - a.Time).Ticks * numerator;
            long floor = a.Time.Ticks + (long)(scaled / denominator);
            long ceiling = floor + (scaled % denominator == 0 ? 0 : 1);
            if (floor > from && floor < to) return floor;
            if (ceiling > from && ceiling < to) return ceiling;
        }

        return null;
    }

    private static (Keyframe From, Keyframe To)? Slice(Keyframe a, Keyframe b, Keyframe startKey, Keyframe endKey)
    {
        if (a.Interpolation == Interpolation.Hold)
        {
            return (startKey with { Interpolation = Interpolation.Hold, Ease = a.Ease }, endKey);
        }

        long ticks = (endKey.Time - startKey.Time).Ticks;
        bool canSplit = ticks > 1;
        double span = (b.Time - a.Time).Ticks;
        double lo = (startKey.Time - a.Time).Ticks / span;
        double hi = (endKey.Time - a.Time).Ticks / span;
        double x1 = 1.0 / 3, x2 = 2.0 / 3;
        BezierEase? custom = a.Interpolation == Interpolation.Bezier ? a.Ease : null;
        if (custom is not null)
        {
            double u0 = lo == 0 ? 0 : SolveX(custom.X1, custom.X2, lo);
            double u1 = hi == 1 ? 1 : SolveX(custom.X1, custom.X2, hi);
            double scale = (u1 - u0) / (3 * (ticks / span));
            x1 = CubicSlope(0, custom.X1, custom.X2, 1, u0) * scale;
            x2 = 1 - (CubicSlope(0, custom.X1, custom.X2, 1, u1) * scale);
            if (canSplit && (x1 > 1 + 1e-12 || x2 < -1e-12))
            {
                return null;
            }

            x1 = Math.Clamp(x1, 0, 1);
            x2 = Math.Clamp(x2, 0, 1);
            (lo, hi) = (u0, u1);
        }

        double Progress(double u) => custom is null ? Ease(a.Interpolation, null, u) : Cubic(0, custom.Y1, custom.Y2, 1, u);
        double y0 = Progress(lo), y3 = Progress(hi);
        double uThird = lo + ((hi - lo) / 3);
        double uTwoThirds = hi - ((hi - lo) / 3);
        (double y1, double y2) = Controls(y0, Progress(uThird), Progress(uTwoThirds), y3);
        double dy = y3 - y0;
        var ease = new BezierEase(x1, (y1 - y0) / dy, x2, (y2 - y0) / dy);
        bool spatial = a.SpatialOut is not null || b.SpatialIn is not null;
        bool exactEnds = (startKey.Time == a.Time || startKey.Value == Segment(a, b, y0))
            && (endKey.Time == b.Time || endKey.Value == Segment(a, b, y3));
        if (canSplit && spatial && !ease.IsValid && exactEnds && a.Interpolation != Interpolation.Elastic)
        {
            return null;
        }

        if (ease.IsValid && exactEnds)
        {
            Interpolation interpolation = a.Interpolation == Interpolation.Linear ? Interpolation.Linear : Interpolation.Bezier;
            startKey = startKey with { Interpolation = interpolation, Ease = interpolation == Interpolation.Bezier ? ease : null };
            if (!spatial)
            {
                return (startKey, endKey);
            }

            double c1 = MotionPath.Control(a.Value, a.SpatialOut, b.Value);
            double c2 = MotionPath.Control(b.Value, b.SpatialIn, a.Value);
            return (startKey with { SpatialOut = CubicSlope(a.Value, c1, c2, b.Value, y0) * dy / 3 },
                endKey with { SpatialIn = -CubicSlope(a.Value, c1, c2, b.Value, y3) * dy / 3 });
        }

        // Si Y no cabe al normalizarse, las tangentes guardan la cúbica en unidades del propio parámetro.
        // shortcut: con tangentes originales y una Y no representable, se ajusta la composición a una sola cúbica.
        (double cOut, double cIn) = Controls(Segment(a, b, y0), Segment(a, b, Progress(uThird)),
            Segment(a, b, Progress(uTwoThirds)), Segment(a, b, y3));
        bool linearTime = custom is null;
        return (startKey with
        {
            Interpolation = linearTime ? Interpolation.Linear : Interpolation.Bezier,
            Ease = linearTime ? null : new BezierEase(x1, 1.0 / 3, x2, 2.0 / 3),
            SpatialOut = cOut - startKey.Value,
        }, endKey with { SpatialIn = cIn - endKey.Value });
    }

    // Los controles de la cúbica que pasa por las muestras en 0, 1/3, 2/3 y 1.
    private static (double First, double Second) Controls(double start, double third, double twoThirds, double end)
    {
        double left = (27 * (third - start)) - (end - start);
        double right = (27 * (twoThirds - start)) - (8 * (end - start));
        return (start + (((2 * left) - right) / 18), start + (((2 * right) - left) / 18));
    }

    /// <summary>Quita los bordes añadidos que no cambian la curva: los que valen lo mismo que sus vecinos.</summary>
    private static void Prune(List<(Keyframe Key, bool Added)> keys)
    {
        for (int i = keys.Count - 1; i >= 0 && keys.Count > 1; i--)
        {
            if (!keys[i].Added)
            {
                continue;
            }

            Keyframe key = keys[i].Key;
            Keyframe? previous = i > 0 ? keys[i - 1].Key : null;
            Keyframe? next = i + 1 < keys.Count ? keys[i + 1].Key : null;
            if ((previous is null || Flat(previous, key)) && (next is null || Flat(key, next))
                && (previous is null || next is null || Flat(previous, next)))
            {
                keys.RemoveAt(i);
                i = Math.Min(i + 1, keys.Count);
            }
        }
    }

    private static bool Flat(Keyframe from, Keyframe to) => from.Value.Equals(to.Value)
        && (from.Interpolation == Interpolation.Hold || (from.SpatialOut.GetValueOrDefault() == 0 && to.SpatialIn.GetValueOrDefault() == 0));
}

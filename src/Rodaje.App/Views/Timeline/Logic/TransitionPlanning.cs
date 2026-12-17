using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Effects;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Packages;

namespace Rodaje.App.Views.Timeline;

public enum TransitionHitKind
{
    None,

    /// <summary>El bloque de la transición: un clic la selecciona.</summary>
    Body,

    /// <summary>La manija izquierda: arrastrarla cambia la duración, siempre centrada en el corte.</summary>
    StartHandle,

    EndHandle,

    /// <summary>El símbolo de fundido cruzado de un corte sin transición de la pista principal: un clic lo crea.</summary>
    AutoCrossfade,
}

/// <param name="From">El clip que termina en el corte.</param>
/// <param name="Transition">La transición, salvo en <see cref="TransitionHitKind.AutoCrossfade"/>.</param>
public readonly record struct TransitionHit(TransitionHitKind Kind, TrackRow? Row, Clip? From, TransitionInstance? Transition, Time Cut)
{
    public static readonly TransitionHit None = new(TransitionHitKind.None, null, null, null, Time.Zero);
}

/// <summary>Dónde se dibujan las transiciones, qué hay bajo el puntero y qué comando crea soltar una.</summary>
public static class TransitionPlanning
{
    /// <summary>
    /// Formato del arrastre de una transición desde la biblioteca: el texto es el tipo del motor (<c>rodaje.wipe</c>) o la
    /// referencia <c>paquete@versión/elemento</c> de un preajuste. Con <c>rodaje/elemento</c> solo se aceptan los tipos
    /// del motor, porque una referencia de paquete ahí puede ser un filtro.
    /// </summary>
    public const string DragFormat = "rodaje/transicion";

    public const double BlockHeight = 18;
    public const double MinBlockWidth = 12;
    public const double HandleGrab = 5;
    public const double SymbolRadius = 8;

    /// <summary>Hasta qué distancia de un corte, en píxeles, cae una transición soltada.</summary>
    public const double DropReachPixels = 28;

    /// <summary>Los cortes entre clips pegados que todavía no tienen transición.</summary>
    public static List<(Clip From, Time Cut)> OpenCuts(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);
        return [.. OpenCuts(track, Time.Zero, Sequence.MaxTime)];
    }

    /// <summary>Solo los símbolos en la ventana visible o en el radio del puntero, incluidos ambos extremos.</summary>
    internal static IEnumerable<(Clip From, Time Cut)> OpenCuts(Track track, Time start, Time end)
    {
        // Retroceder uno para incluir también un corte justo en «start».
        int first = Math.Max(0, TimelineHitTest.FirstEndingAfter(track.Clips, start) - 1);
        HashSet<string>? occupied = null;
        bool queried = false;
        for (int i = first; i + 1 < track.Clips.Count && track.Clips[i + 1].Start <= end; i++)
        {
            Clip from = track.Clips[i];
            Time cut = track.Clips[i + 1].Start;
            if (cut < start || from.End != cut)
            {
                continue;
            }

            // Bajo el puntero suele caber a lo sumo un corte. Al mirar varios, indexar una vez los ocupados.
            if (track.Transitions.Count > 0)
            {
                if (queried)
                {
                    occupied ??= track.Transitions.Select(t => t.From).ToHashSet(StringComparer.Ordinal);
                }

                queried = true;
                if (occupied?.Contains(from.Id) ?? (track.TransitionFrom(from.Id) is not null))
                {
                    continue;
                }
            }

            yield return (from, cut);
        }
    }

    /// <summary>Los bloques en orden de dibujo y de puntero. Las dos listas se recorren una sola vez.</summary>
    internal static IEnumerable<(Clip From, TransitionInstance Transition)> Blocks(Track track)
    {
        int i = 0;
        Dictionary<string, Clip>? byId = null;
        foreach (TransitionInstance transition in track.Transitions)
        {
            if (byId is null)
            {
                while (i < track.Clips.Count && track.Clips[i].Id != transition.From)
                {
                    i++;
                }

                if (i < track.Clips.Count)
                {
                    yield return (track.Clips[i], transition);
                    continue;
                }

                // Archivo con transiciones fuera de orden o con un clip ausente. Se respeta igualmente su prioridad.
                byId = new Dictionary<string, Clip>(track.Clips.Count, StringComparer.Ordinal);
                foreach (Clip clip in track.Clips)
                {
                    byId.TryAdd(clip.Id, clip);
                }
            }

            if (byId.TryGetValue(transition.From, out Clip? from))
            {
                yield return (from, transition);
            }
        }
    }

    /// <summary>El instante del corte de la transición; <c>null</c> si su clip ya no está.</summary>
    public static Time? CutOf(Track track, TransitionInstance transition)
    {
        ArgumentNullException.ThrowIfNull(track);
        ArgumentNullException.ThrowIfNull(transition);
        return track.Clips.Find(c => c.Id == transition.From)?.End;
    }

    /// <summary>Franja vertical del bloque, en el contenido: centrada en la fila.</summary>
    public static (double Top, double Bottom) Band(TrackRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        double height = Math.Min(BlockHeight, row.Height - 8);
        double top = row.Top + ((row.Height - height) / 2);
        return (top, top + height);
    }

    /// <summary>Bordes del bloque en x del área visible; con poco zoom se ensancha alrededor del corte para poder agarrarlo.</summary>
    public static (double Left, double Right) Span(TimelineViewport viewport, Time cut, TransitionInstance transition)
    {
        ArgumentNullException.ThrowIfNull(viewport);
        ArgumentNullException.ThrowIfNull(transition);
        double left = viewport.TimeToX(cut - transition.Before);
        double right = viewport.TimeToX(cut + transition.After);
        if (right - left < MinBlockWidth)
        {
            double center = viewport.TimeToX(cut);
            return (center - (MinBlockWidth / 2), center + (MinBlockWidth / 2));
        }

        return (left, right);
    }

    /// <param name="x">X en el área visible.</param>
    /// <param name="contentY">Y en el contenido.</param>
    /// <param name="symbolTrack">La pista con los símbolos de fundido automático, o <c>null</c> si están apagados.</param>
    public static TransitionHit Hit(TrackLayout layout, TimelineViewport viewport, double x, double contentY, Track? symbolTrack)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(viewport);
        if (layout.RowStrictlyAt(contentY) is not { } row)
        {
            return TransitionHit.None;
        }

        Track track = row.Track;
        (double top, double bottom) = Band(row);
        if (track.Transitions.Count > 0 && contentY >= top && contentY < bottom)
        {
            foreach ((Clip from, TransitionInstance transition) in Blocks(track))
            {
                Time cut = from.End;
                (double left, double right) = Span(viewport, cut, transition);
                if (x < left - 2 || x > right + 2)
                {
                    continue;
                }

                // Alineada a un lado, la manija del corte no se arrastra: la duración se cambia desde la otra.
                double grab = Math.Min(HandleGrab, (right - left) / 3);
                TransitionHitKind kind = x - left <= grab && transition.Alignment != TransitionAlignment.After ? TransitionHitKind.StartHandle
                    : right - x <= grab && transition.Alignment != TransitionAlignment.Before ? TransitionHitKind.EndHandle
                    : TransitionHitKind.Body;
                return new TransitionHit(kind, row, from, transition, cut);
            }
        }

        if (ReferenceEquals(track, symbolTrack))
        {
            double centerY = row.Top + (row.Height / 2);
            double reach = SymbolRadius + 1 - Math.Abs(contentY - centerY);
            if (reach < 0)
            {
                return TransitionHit.None;
            }

            foreach ((Clip from, Time cut) in OpenCuts(track, viewport.XToTime(x - reach), viewport.XToTime(x + reach)))
            {
                double cx = viewport.TimeToX(cut);
                if (Math.Abs(x - cx) + Math.Abs(contentY - centerY) <= SymbolRadius + 1)
                {
                    return new TransitionHit(TransitionHitKind.AutoCrossfade, row, from, null, cut);
                }
            }
        }

        return TransitionHit.None;
    }

    /// <summary>
    /// Duración al arrastrar una manija hasta <paramref name="handleTime"/>: centrada, el doble de la distancia al corte (alineada
    /// a un lado, la distancia), en cuadros
    /// enteros por lado, de un cuadro como mínimo y sin pasar <see cref="TransitionOps.MaxDuration(Track, TransitionInstance, TransitionAlignment?)"/>.
    /// </summary>
    public static Time DurationForHandle(Track track, TransitionInstance transition, Time handleTime, Rational frameRate)
    {
        ArgumentNullException.ThrowIfNull(track);
        ArgumentNullException.ThrowIfNull(transition);
        Clip? from = track.Clips.Find(c => c.Id == transition.From);
        Clip? to = track.Clips.Find(c => c.Id == transition.To);
        if (from is null || to is null)
        {
            return transition.Duration;
        }

        Time cut = from.End;
        Time distance = handleTime >= cut ? handleTime - cut : cut - handleTime;
        Time frame = Time.FromFrames(1, frameRate);
        distance = Time.Max(frame, distance.SnapToFrame(frameRate));
        Time max = TransitionOps.MaxDuration(track, transition);
        if (transition.Alignment != TransitionAlignment.Center)
        {
            return Time.Max(frame, Time.Min(distance, max));
        }

        Time limit = Time.FromTicks(max.Ticks / 2);
        if (distance > limit)
        {
            distance = Time.Max(frame, limit);
        }

        return distance + distance;
    }

    /// <summary>El corte entre clips pegados más cercano a <paramref name="at"/>, si está a menos de <paramref name="reach"/>.</summary>
    public static (Clip From, Time Cut)? NearestCut(Track track, Time at, Time reach)
    {
        ArgumentNullException.ThrowIfNull(track);
        (Clip, Time)? best = null;
        long bestDistance = long.MaxValue;
        for (int i = 1; i < track.Clips.Count; i++)
        {
            Clip from = track.Clips[i - 1];
            if (from.End != track.Clips[i].Start)
            {
                continue;
            }

            long distance = Math.Abs((from.End - at).Ticks);
            if (distance <= reach.Ticks && distance < bestDistance)
            {
                bestDistance = distance;
                best = (from, from.End);
            }
        }

        return best;
    }

    /// <summary>Si el texto arrastrado es una transición: un tipo del motor o, con <paramref name="packageAllowed"/>, una referencia de paquete.</summary>
    public static bool IsTransitionReference(string? reference, bool packageAllowed)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return false;
        }

        if (EffectRegistry.Find(reference) is { } definition)
        {
            return definition.IsTransition && reference != BuiltInTransitions.Preset;
        }

        return packageAllowed && PackageReference.TryParse(reference, out _);
    }

    /// <summary>
    /// Soltar <paramref name="reference"/> en el corte donde termina <paramref name="from"/>: crea la transición o, si el
    /// corte ya tiene una, le cambia el tipo y conserva la duración. Las de paquete son <see cref="BuiltInTransitions.Preset"/>
    /// con la referencia en su opción. <see cref="SequenceEditCommand.CreatedIds"/>: la transición.
    /// </summary>
    public static SequenceEditCommand BuildDrop(string sequenceId, string fromClipId, string reference, IIdGenerator? ids = null)
    {
        ArgumentNullException.ThrowIfNull(sequenceId);
        ArgumentNullException.ThrowIfNull(fromClipId);
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);
        bool builtIn = EffectRegistry.Find(reference) is { IsTransition: true };
        string type = builtIn ? reference : BuiltInTransitions.Preset;
        return new SequenceEditCommand("Añadir transición", sequenceId, ctx =>
        {
            Track? track = ctx.Sequence.FindClip(fromClipId)?.Track;
            string id;
            if (track?.TransitionFrom(fromClipId) is { } existing)
            {
                TransitionEdits.SetType(ctx, existing.Id, type);
                id = existing.Id;
            }
            else
            {
                id = TransitionEdits.AddTransition(ctx, fromClipId, type);
            }

            if (!builtIn)
            {
                TransitionEdits.SetOption(ctx, id, BuiltInTransitions.PresetOptions.Preset, reference);
            }

            return [id];
        }, ids);
    }

    /// <summary>El fundido cruzado del símbolo de un corte de la pista principal.</summary>
    public static SequenceEditCommand BuildAutoCrossfade(string sequenceId, string fromClipId, IIdGenerator? ids = null) =>
        Edits.AddTransition(sequenceId, fromClipId, BuiltInTransitions.Crossfade, null, ids);
}

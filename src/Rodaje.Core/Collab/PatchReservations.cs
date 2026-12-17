using Rodaje.Core.Model;

namespace Rodaje.Core.Collab;

/// <summary>Qué reservas de la sala necesita un parche (reservas por pista: <c>colaboracion.md</c> §3.2).</summary>
public static class PatchReservations
{
    /// <summary>Reserva de lo global: cabecera de secuencia, buses, mezcla maestra, marcadores, regiones, listas y medios.</summary>
    public const string Project = "proyecto";

    public static string Track(string trackId) => "pista:" + trackId;

    /// <summary>
    /// Las reservas que exige el parche sobre el proyecto <paramref name="current"/> (el del anfitrión o el del invitado antes de
    /// aplicarlo): <c>pista:&lt;id&gt;</c> por cada pista que toca (la de un clip nuevo, la de donde sale y la de donde llega) y
    /// <c>proyecto</c> por todo lo demás: crear o borrar una pista, cambiar o quitar un medio, las secuencias, marcadores, regiones,
    /// transcripciones y el orden de las listas. Añadir un medio nuevo no pide ninguna, y las pistas que crea el propio parche no se
    /// reservan (ya las cubre <c>proyecto</c>).
    /// </summary>
    public static IReadOnlySet<string> Required(Patch patch, Project current)
    {
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(current);
        HashSet<string>? media = null;
        // En el anfitrión un lote puede mover miles de clips. Buscar la pista de origen de cada uno por
        // separado recorre el proyecto entero miles de veces. Un solo clip sigue sin necesitar el índice.
        Dictionary<string, string>? sources = null;
        if (patch.Ops.Count(op => op.Kind == ElementKind.Clip) > 1)
        {
            sources = new(StringComparer.Ordinal);
            foreach (Sequence sequence in current.Sequences)
                foreach (Track track in sequence.AllTracks)
                    foreach (Clip clip in track.Clips)
                        sources.TryAdd(clip.Id, track.Id);
        }
        return Required(patch, id => ExistsTrack(current, id), id => (media ??= MediaIds(current)).Contains(id),
            id => sources is null ? CurrentTrackOf(current, id) : sources.GetValueOrDefault(id));
    }

    /// <summary>
    /// Reservas desde la fotografía anterior al gesto. El proyecto vivo ya muestra el destino de un clip movido
    /// y ya contiene los medios importados, por lo que no sirve para averiguar la pista de origen ni las altas.
    /// </summary>
    public static IReadOnlySet<string> Required(Patch patch, SharedState before)
    {
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(before);
        return Required(patch, id => before.Elements.ContainsKey(new ElementKey(ElementKind.Track, id)),
            id => before.Elements.ContainsKey(new ElementKey(ElementKind.Media, id)),
            id => before.Elements.GetValueOrDefault(new ElementKey(ElementKind.Clip, id))?.Parent);
    }

    private static SortedSet<string> Required(Patch patch, Func<string, bool> hasTrack, Func<string, bool> hasMedia,
        Func<string, string?> trackOf)
    {
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        var created = patch.Ops
            .Where(op => op is { Kind: ElementKind.Track, Content: not null } && !hasTrack(op.Id))
            .Select(op => op.Id)
            .ToHashSet(StringComparer.Ordinal);

        foreach (PatchOp op in patch.Ops)
        {
            switch (op.Kind)
            {
                case ElementKind.Clip:
                    AddTrack(keys, created, op.Parent);
                    AddTrack(keys, created, trackOf(op.Id));
                    break;
                case ElementKind.Track:
                    AddTrack(keys, created, op.Id);
                    keys.Add(Project);
                    break;
                case ElementKind.Media when op.Content is not null && !hasMedia(op.Id):
                    break;
                default:
                    keys.Add(Project);
                    break;
            }
        }

        if (patch.Orders.Count > 0)
        {
            keys.Add(Project);
        }

        return keys;
    }

    private static void AddTrack(SortedSet<string> keys, HashSet<string> created, string? trackId)
    {
        if (trackId is not null && !created.Contains(trackId))
        {
            keys.Add(Track(trackId));
        }
    }

    private static bool ExistsTrack(Project project, string trackId) =>
        project.Sequences.Any(s => s.FindTrack(trackId) is not null);

    // Índice por identificador: sin él, saber si un medio ya existe sale lineal por cada uno que trae el parche.
    private static HashSet<string> MediaIds(Project project) => [.. project.Media.Select(m => m.Id)];

    private static string? CurrentTrackOf(Project project, string clipId)
    {
        foreach (Sequence sequence in project.Sequences)
        {
            if (sequence.FindClip(clipId) is { } found)
            {
                return found.Track.Id;
            }
        }

        return null;
    }
}

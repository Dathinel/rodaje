using Rodaje.App.Services.Titles;
using Rodaje.Core.Commands;
using Rodaje.Core.Model;
using Rodaje.Engine.Presentation;

namespace Rodaje.App.Services.Versions;

/// <summary>Cambios del montaje entre una versión y otra. Los clips se identifican incluso si cambiaron de pista.</summary>
internal sealed record VersionComparison(int Added, int Removed, int Modified, string Summary, IReadOnlyList<string> Examples)
{
    private sealed record Position(Sequence Sequence, Track Track, Clip Clip);

    internal static VersionComparison Compare(Project before, Project after, string activeSequence)
    {
        var previous = Positions(before).ToDictionary(p => (p.Sequence.Id, p.Clip.Id));
        int added = 0, modified = 0;
        var examples = new List<string>();
        foreach (Position current in Positions(after))
        {
            if (!previous.Remove((current.Sequence.Id, current.Clip.Id), out Position? old))
            {
                added++;
                Example("Añadido", after, current);
            }
            else if (old.Track.Id != current.Track.Id || !SequenceSnapshot.ClipStateEquals(old.Clip, current.Clip))
            {
                modified++;
                string change = old.Track.Id != current.Track.Id || old.Clip.Start != current.Clip.Start ? "Movido"
                    : old.Clip.SourceIn != current.Clip.SourceIn || old.Clip.SourceOut != current.Clip.SourceOut ? "Recortado"
                    : "Modificado";
                Example(change, after, current);
            }
        }

        foreach (Position removed in previous.Values.Take(3 - examples.Count))
        {
            Example("Quitado", before, removed);
        }

        Sequence? left = before.Sequences.Find(s => s.Id == activeSequence);
        Sequence? right = after.Sequences.Find(s => s.Id == activeSequence);
        string summary = $"Duración de «{right?.Name ?? left?.Name ?? "secuencia activa"}»   {Duration(left)} → {Duration(right)}\n" +
            $"Medios   {before.Media.Count} → {after.Media.Count}     ·     Pistas   {Tracks(before)} → {Tracks(after)}\n" +
            $"Transiciones   {Transitions(before)} → {Transitions(after)}     ·     Marcas   {Marks(before)} → {Marks(after)}";
        return new VersionComparison(added, previous.Count, modified, summary, examples);

        void Example(string change, Project project, Position item)
        {
            if (examples.Count < 3)
            {
                string name = ClipLabels.Name(project, item.Clip, "Clip");
                examples.Add($"{change} · {Timecode.Format(item.Clip.Start)} · {item.Track.Name} · {name}");
            }
        }

        static string Duration(Sequence? sequence) => sequence is null ? "—" : Timecode.Format(sequence.Duration);
        static int Tracks(Project p) => p.Sequences.Sum(s => s.VideoTracks.Count + s.AudioTracks.Count);
        static int Transitions(Project p) => p.Sequences.Sum(s => s.AllTracks.Sum(t => t.Transitions.Count));
        static int Marks(Project p) => p.Sequences.Sum(s => s.Markers.Count + s.Regions.Count);
    }

    private static IEnumerable<Position> Positions(Project project) =>
        from sequence in project.Sequences
        from track in sequence.AllTracks
        from clip in track.Clips
        select new Position(sequence, track, clip);
}

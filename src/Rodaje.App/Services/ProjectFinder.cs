using Rodaje.App.Services.Shortcuts;
using Rodaje.App.Views.Library;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Services;

internal enum ProjectTarget { Clip, Marker, Region, Word, Media, Folder, Collection, Subclip }

internal sealed record ProjectHit(ProjectTarget Target, string Id, string Label, string Detail, Time? At = null);

/// <summary>Índice de una apertura del buscador. Solo texto del proyecto, nunca se leen los archivos de origen.</summary>
internal sealed class ProjectFinder
{
    private readonly List<(ProjectHit Hit, string Searchable)> _entries = [];
    private readonly List<(TranscriptDocument Document, string Track)> _documents = [];

    public ProjectFinder(Project project, Sequence sequence, LibraryOrganization library)
    {
        var media = project.Media.ToDictionary(m => m.Id, StringComparer.Ordinal);
        var sequences = project.Sequences.ToDictionary(s => s.Id, s => s.Name, StringComparer.Ordinal);
        var spoken = project.Transcripts.Select(t => t.MediaId).ToHashSet(StringComparer.Ordinal);
        foreach (Marker mark in sequence.Markers)
        {
            string kind = mark.ReviewAuthor is null ? "Marcador" : "Comentario";
            string title = mark.ReviewAuthor is null ? mark.Name : mark.Note ?? mark.Name;
            string detail = mark.ReviewAuthor is null ? Join(kind, mark.Note) : Join(kind, mark.Name);
            Add(new(ProjectTarget.Marker, mark.Id, title.Length == 0 ? kind : title, detail, mark.Time));
        }
        foreach (Region region in sequence.Regions)
        {
            Add(new(ProjectTarget.Region, region.Id, region.Name.Length == 0 ? "Región" : region.Name,
                Join("Región", region.Note), region.Start));
        }

        foreach (Track track in sequence.AllTracks)
        {
            bool hasWords = false;
            foreach (Clip clip in track.Clips)
            {
                hasWords |= spoken.Contains(clip.MediaId);
                var source = media.GetValueOrDefault(clip.MediaId);
                string kind = clip.Generator is not null ? (track.Role == TrackRoles.Subtitles ? "Subtítulo" : "Título")
                    : clip.IsCompound ? "Compuesto" : track.Kind == TrackKind.Audio ? "Audio" : "Video";
                string title = clip.Generator?.Text ?? (source is not null ? library.DisplayName(source)
                    : sequences.GetValueOrDefault(clip.SequenceId ?? "")) ?? kind;
                Add(new(ProjectTarget.Clip, clip.Id, title.Length == 0 ? kind : title,
                    Join(kind, track.Name, clip.Section, clip.Note), clip.Start), source?.Name);
            }

            if (hasWords)
            {
                TranscriptDocument doc = TranscriptDocument.Build(project, sequence, track.Id);
                if (doc.Words.Count > 0) _documents.Add((doc, track.Name));
            }
        }

        foreach (LibraryFolder folder in library.Folders)
            Add(new(ProjectTarget.Folder, folder.Id, folder.Name, "Carpeta de la biblioteca"));
        foreach (SmartBin collection in library.Collections)
            Add(new(ProjectTarget.Collection, collection.Id, collection.Name, "Colección inteligente"));
        foreach (Subclip subclip in library.Subclips)
        {
            if (media.TryGetValue(subclip.MediaId, out MediaRef? source))
                Add(new(ProjectTarget.Subclip, subclip.Id, subclip.Name, Join("Subclip", library.DisplayName(source))), source.Name);
        }
        foreach (MediaRef item in project.Media)
        {
            string name = library.DisplayName(item);
            string file = Path.GetFileName(item.Path);
            Add(new(ProjectTarget.Media, item.Id, name, Join("Medio", file == name ? null : file,
                string.Join(", ", library.TagsOf(item.Id)))), item.Name);
        }
    }

    private static string Join(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    private void Add(ProjectHit item, string? extra = null) =>
        _entries.Add((item, KeyNames.Fold($"{item.Label} {item.Detail} {extra}")));

    public IReadOnlyList<ProjectHit> Find(string query)
    {
        string[] words = KeyNames.Fold(query).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var found = new List<ProjectHit>();
        foreach ((ProjectHit hit, string text) in _entries)
        {
            if (ContainsAll(text, words)) found.Add(hit);
        }

        if (words.Length > 0 && _documents.Count > 0)
        {
            // Un clip de video y su audio enlazado suelen proyectar la misma palabra en el mismo instante.
            HashSet<(string Id, int Index, Time At)> seen = [];
            foreach ((TranscriptDocument doc, string track) in _documents)
            {
                foreach ((int first, int count) in doc.Find(query))
                {
                    DocWord word = doc.Words[first];
                    if (!seen.Add((word.TranscriptId, word.WordIndex, word.SeqStart))) continue;
                    int end = Math.Min(doc.Words.Count, first + Math.Min(count + 4, 18));
                    int start = Math.Max(0, first - 3);
                    string phrase = string.Join(' ', Enumerable.Range(start, end - start).Select(i => doc.Words[i].Text));
                    found.Add(new(ProjectTarget.Word, word.ClipId, phrase, Join("Transcripción", track), word.SeqStart));
                }
            }
        }

        return [.. found.OrderBy(h => h.At is null).ThenBy(h => h.At)];
    }

    private static bool ContainsAll(string text, string[] words)
    {
        foreach (string word in words)
            if (!text.Contains(word, StringComparison.Ordinal)) return false;
        return true;
    }
}

using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Views.Analysis;

internal sealed record MontageChoice(string Label, IReadOnlyList<MontageSource> Sources);

internal static class MontageInputs
{
    internal static IReadOnlyList<MontageSource> Library(Project project) =>
        [.. project.Media.Where(m => (m.HasAudio || m.HasVideo) && m.InitialClipDuration > Time.Zero)
            .Select(m => new MontageSource(m, Time.Zero, m.InitialClipDuration))];

    internal static IReadOnlyList<MontageSource> Selected(Project project, Sequence sequence, IReadOnlyList<string> ids)
    {
        if (ids.Count == 0) return [];
        // Los clics sueltos se resuelven directamente. Con Ctrl+A, recorrer cada pista y la biblioteca una vez.
        const int directLimit = 8;
        var mediaById = ids.Count > directLimit ? project.IndexMedia() : null;
        IEnumerable<Clip> selected = mediaById is null
            ? ids.Select(id => sequence.FindClip(id)?.Clip).OfType<Clip>()
            : FindBatch(sequence, ids);
        var seen = new HashSet<(string Media, string Group)>();
        var sources = new List<MontageSource>();
        foreach (Clip clip in selected.Where(c => c.Enabled && c.Generator is null && c.SourceOut > c.SourceIn).OrderBy(c => c.Start))
        {
            MediaRef? media = mediaById is null ? project.FindMedia(clip.MediaId) : mediaById.GetValueOrDefault(clip.MediaId);
            if (media is not null && seen.Add((media.Id, clip.LinkId ?? clip.Id)))
            {
                sources.Add(new(media, clip.SourceIn, clip.SourceOut));
            }
        }

        return sources;
    }

    private static IEnumerable<Clip> FindBatch(Sequence sequence, IReadOnlyList<string> ids)
    {
        // A igual inicio manda el orden de selección, también si los dos lados de un enlace se recortaron distinto.
        var positions = new Dictionary<string, int>(ids.Count, StringComparer.Ordinal);
        for (int i = 0; i < ids.Count; i++) positions.TryAdd(ids[i], i);
        var clips = new Clip?[ids.Count];
        foreach (Clip clip in sequence.AllTracks.SelectMany(t => t.Clips))
        {
            if (!positions.Remove(clip.Id, out int index)) continue;
            clips[index] = clip;
            if (positions.Count == 0) break;
        }

        return clips.OfType<Clip>();
    }

    internal static List<MontageChoice> Choices(MontageStyle style, IReadOnlyList<MontageSource> selected, IReadOnlyList<MontageSource> library)
    {
        bool Suitable(MontageSource s) => style switch
        {
            MontageStyle.Narration => s.Media.HasAudio,
            MontageStyle.Vlog => s.Media.HasAudio && s.Moving,
            MontageStyle.Travel => s.Media.HasVideo,
            _ => s.Moving,
        };
        var choices = new List<MontageChoice>();
        var valid = selected.Where(Suitable).ToList();
        if (style == MontageStyle.Narration)
        {
            foreach (var source in valid.OrderBy(s => s.Moving))
            {
                choices.Add(new("Selección · " + source.Media.Name, [source]));
            }
        }
        else if (valid.Count > 0)
        {
            choices.Add(new(valid.Count == 1 ? "Selección · " + valid[0].Media.Name : $"Selección · {valid.Count} tomas en orden", valid));
        }

        var available = library.Where(Suitable).ToList();
        if (style != MontageStyle.Narration && available.Count > 1)
        {
            choices.Add(new($"Biblioteca · {available.Count} tomas completas", available));
        }

        foreach (var source in available.OrderBy(s => style == MontageStyle.Narration && s.Moving))
        {
            choices.Add(new(source.Media.Name, [source]));
        }

        return choices;
    }
}

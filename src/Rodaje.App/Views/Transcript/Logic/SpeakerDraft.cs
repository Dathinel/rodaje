using Rodaje.Analysis.Speech;
using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Views.Transcript;

/// <summary>Propuesta de voces en tiempo del medio. Hasta confirmar, todas las correcciones viven aquí.</summary>
internal sealed class SpeakerDraft
{
    internal sealed record Turn(int First, int Count, int Group, bool NeedsReview)
    {
        public int Choice { get; set; }
    }

    private static readonly string[] Colors = ["#75C8FF", "#F5B961", "#81D6AB", "#D0A5FF", "#FF9FAD", "#8AD8D9"];
    private readonly MediaTranscript _source;
    private readonly List<TranscriptSpeaker> _choices;
    private readonly List<Turn> _turns = [];
    public IReadOnlyList<TranscriptSpeaker> Choices => _choices;
    public IReadOnlyList<Turn> Turns => _turns;
    public bool KeepAssigned { get; set; } = true;
    public bool HasAssigned { get; }
    public int Groups { get; }

    public SpeakerDraft(MediaTranscript source, IReadOnlyList<SpeakerSpan> spans)
    {
        _source = source.Clone();
        HasAssigned = _source.Words.Exists(w => w.SpeakerId is not null);
        _choices = _source.Speakers.ConvertAll(s => s.Clone());
        int end = 0;
        foreach (SpeakerSpan span in spans)
        {
            if (span.FirstWord < end || span.Count <= 0 || span.FirstWord > _source.Words.Count - span.Count
                || span.Group is < 1 or > SpeakerAnalysis.MaxGroups)
            {
                throw new ArgumentException("Los tramos detectados no corresponden a esta transcripción.", nameof(spans));
            }

            var first = _source.Words[span.FirstWord];
            if (_turns.Count > 0 && _turns[^1] is { } previous && previous.Group == span.Group && end == span.FirstWord
                && !first.ParagraphStart && first.Start - _source.Words[end - 1].End < Time.FromSeconds(0.36)
                && first.Start - _source.Words[previous.First].Start < Time.FromSeconds(10))
            {
                _turns[^1] = previous with { Count = previous.Count + span.Count, NeedsReview = previous.NeedsReview || span.NeedsReview };
            }
            else
            {
                _turns.Add(new Turn(span.FirstWord, span.Count, span.Group, span.NeedsReview));
            }

            end = span.FirstWord + span.Count;
        }

        int suffix = 1;
        var names = new HashSet<string>(_choices.Select(s => s.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var group in _turns.GroupBy(t => t.Group))
        {
            // Reaprovechar un nombre manual solo si todas las palabras ya identificadas del grupo coinciden.
            string[] known = [.. group.SelectMany(t => Enumerable.Range(t.First, t.Count))
                .Select(i => _source.Words[i].SpeakerId).OfType<string>().Distinct(StringComparer.Ordinal).Take(2)];
            int match = known.Length == 1 ? _choices.FindIndex(s => s.Id == known[0]) : -1;
            string name;
            do { name = $"Hablante {suffix++}"; } while (!names.Add(name));
            int created = _choices.Count;
            _choices.Add(new TranscriptSpeaker { Id = Guid.NewGuid().ToString("N"), Name = name, Color = Colors[created % Colors.Length] });
            foreach (Turn turn in group) turn.Choice = match >= 0 ? match : created;
            Groups++;
        }
    }

    public bool IsNew(int choice) => choice >= _source.Speakers.Count && choice < _choices.Count;

    public void Assign(int index, int choice, bool sameVoice)
    {
        if (choice < -1 || choice >= _choices.Count) throw new ArgumentOutOfRangeException(nameof(choice));
        Turn selected = _turns[index];
        selected.Choice = choice;
        if (sameVoice)
        {
            foreach (Turn other in _turns.Where(t => t.Group == selected.Group)) other.Choice = choice;
        }
    }

    public bool Rename(int choice, string name)
    {
        string trimmed = name.Trim();
        if (!IsNew(choice) || trimmed.Length is 0 or > 128 || trimmed.Any(char.IsControl)
            || _choices.Any(s => s != _choices[choice] && string.Equals(s.Name, trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        _choices[choice].Name = trimmed;
        return true;
    }

    public string Excerpt(int index)
    {
        Turn turn = _turns[index];
        string text = string.Join(' ', _source.Words.Skip(turn.First).Take(Math.Min(turn.Count, 10)).Select(w => w.Text));
        return turn.Count > 10 ? text + "…" : text;
    }

    public Time Start(int index) => _source.Words[_turns[index].First].Start;
    public Time End(int index) => _source.Words[_turns[index].First + _turns[index].Count - 1].End;

    public int ChangeCount => Changes().Count();

    private IEnumerable<(int Word, int Choice)> Changes()
    {
        foreach (Turn turn in _turns)
        {
            if (turn.Choice < 0) continue;
            string speaker = _choices[turn.Choice].Id;
            for (int i = turn.First; i < turn.First + turn.Count; i++)
            {
                string? existing = _source.Words[i].SpeakerId;
                if (existing != speaker && (!KeepAssigned || existing is null))
                {
                    yield return (i, turn.Choice);
                }
            }
        }
    }

    /// <summary>Solo añade las voces nuevas realmente asignadas. Conserva texto, cortes, tiempos y marcas manuales.</summary>
    public MediaTranscript? Edited()
    {
        MediaTranscript? edited = null;
        var used = new HashSet<int>();
        foreach ((int word, int choice) in Changes())
        {
            edited ??= _source.Clone();
            edited.Words[word].SpeakerId = _choices[choice].Id;
            used.Add(choice);
        }

        if (edited is not null)
        {
            foreach (int choice in used.Where(IsNew).Order()) edited.Speakers.Add(_choices[choice].Clone());
        }

        return edited;
    }

    public EditTranscriptCommand? Command()
    {
        if (Edited() is not { } edited) return null;
        MediaTranscript before = _source;
        return new EditTranscriptCommand(before.MediaId, current => current.ContentEquals(before) ? edited
            : throw new EditException("Cambió la transcripción. Vuelve a detectar los hablantes."), "Detectar hablantes");
    }
}

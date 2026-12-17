using System.Runtime.CompilerServices;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Services.Translate;

/// <summary>La traducción depende de los textos y sus tiempos. Una edición en otra pista no descarta el trabajo.</summary>
internal sealed class TranslationSource(Track track)
{
    private readonly (string Id, Time Start, Time End, string Text)[] _clips = [.. Values(track)];

    private static IEnumerable<(string, Time, Time, string)> Values(Track source) =>
        source.Clips.Where(c => c.Generator?.Kind == GeneratorKinds.Text).OrderBy(c => c.Start)
            .Select(c => (c.Id, c.Start, c.End, c.Generator!.Text));

    public bool Matches(Track current) => Values(current).SequenceEqual(_clips);
}

/// <summary>La lista del proyecto tiene prioridad sobre el glosario local. Ninguna se envía al modelo.</summary>
internal sealed class ProtectedTerms
{
    private static readonly ConditionalWeakTable<Project, string> Lists = new();

    private readonly List<Original> _originals = [];
    private readonly List<Correction> _corrections = [];

    private TrackTranslation? _reviewed;

    public IReadOnlyList<Correction> Corrections => _corrections;

    public int ProtectedCount => _originals.Count;

    public static string Recall(Project project) => Lists.TryGetValue(project, out string? list) ? list : "";

    /// <summary>Captura los términos por clip, antes de que el módulo divida los textos largos en partes.</summary>
    public static ProtectedTerms? Prepare(Project project, Track track, string entries, TranslationGlossary? glossary = null)
    {
        string[] terms = [.. entries.ReplaceLineEndings("\n").Split('\n').Select(Flatten)
            .Where(s => s.Length > 0).Distinct(StringComparer.Ordinal)];
        if (terms.Length == 0)
        {
            Lists.Remove(project);
            if (glossary is null || glossary.Entries.Count == 0) return null;
        }

        if (terms.Length > 32 || terms.Any(s => s.Length > 100 || s.Any(char.IsControl)))
        {
            throw new TranslationException("Usa hasta 32 términos de 100 caracteres cada uno, sin caracteres de control.");
        }

        var plan = new ProtectedTerms();
        // Entre dos expresiones solapadas se prefiere la más larga. Un nombre protegido gana siempre.
        string[] names = [.. terms.OrderByDescending(s => s.Length)];
        GlossaryTerm[] rules = [.. (glossary ?? TranslationGlossary.Empty).Entries.OrderByDescending(t => t.Source.Length)];
        bool foundName = false;
        foreach (Clip clip in track.Clips.OrderBy(c => c.Start))
        {
            if (clip.Generator is not { Kind: GeneratorKinds.Text } generator)
            {
                continue;
            }

            string text = Flatten(generator.Text);
            List<Match> matches = [];
            bool[]? used = rules.Length + terms.Length > 1 ? new bool[text.Length] : null;
            foreach (string term in names)
            {
                int count = Positions(text, term, used).Count();
                if (count > 0)
                {
                    foundName = true;
                    matches.Add(new Match(term, count));
                }
            }

            foreach (GlossaryTerm rule in rules)
            {
                if (!text.Contains(rule.Source, StringComparison.Ordinal)) continue;
                int count = Positions(text, rule.Source, used).Count();
                if (count > 0) matches.Add(new Match(rule.Target, count, rule.Source));
            }

            if (matches.Count > 0)
            {
                plan._originals.Add(new Original(clip.Id, clip.Start, clip.End, generator.Text, matches));
            }
        }

        if (terms.Length > 0 && !foundName)
        {
            throw new TranslationException("Ningún término coincide con el original. Revisa las mayúsculas, cambia de pista o vacía la lista.");
        }

        // No retener los subtítulos ni las propuestas de corrección entre dos operaciones.
        if (terms.Length > 0) Lists.AddOrUpdate(project, string.Join('\r', terms));
        return plan.ProtectedCount > 0 ? plan : null;
    }

    /// <summary>Evalúa el texto que realmente entrará en la pista, incluidos los saltos entre partes.</summary>
    public void Review(TrackTranslation translated)
    {
        _reviewed = null;
        _corrections.Clear();
        foreach (Original source in _originals)
        {
            string text = SubtitleTrackTranslation.Joined(translated.Texts, source.Id);
            if (source.Problem(text) is not null)
            {
                _corrections.Add(new Correction(source, text, source.Propose(text)));
            }
        }

        _reviewed = translated;
    }

    public TrackTranslation Apply()
    {
        TrackTranslation translated = _reviewed ?? throw new TranslationException("Revisa la traducción antes de crear la pista.");
        if (_corrections.Count == 0)
        {
            return translated;
        }

        var texts = new Dictionary<string, string>(translated.Texts, StringComparer.Ordinal);
        foreach (Correction edit in _corrections)
        {
            if (edit.Source.Problem(edit.Text) is { } problem)
            {
                throw new TranslationException(problem);
            }

            texts[edit.Source.Id] = edit.Text;
            // La edición sustituye el clip completo. Evita añadir de nuevo la segunda parte.
            for (int part = 2; texts.Remove(SubtitleTrackTranslation.PartId(edit.Source.Id, part)); part++)
            {
            }
        }

        return translated with { Texts = texts };
    }

    internal sealed record Match(string Term, int Occurrences, string? Source = null);

    internal sealed record Original(string Id, Time Start, Time End, string Text, List<Match> Matches)
    {
        // Varias expresiones pueden tener el mismo destino. Si también está protegido, el recuento es exacto.
        // Agrupar una sola vez evita reconstruir los requisitos cada vez que se edita la traducción.
        private readonly Match[] _expected = [.. Matches.GroupBy(m => m.Term, StringComparer.Ordinal)
            .OrderByDescending(group => group.Key.Length)
            .Select(group => new Match(group.Key, group.Sum(m => m.Occurrences),
                group.Any(m => m.Source is null) ? null : group.First().Source))];

        // Solo se sugiere sustituir un rótulo completo o el término literal conservado por el modelo.
        // Nunca se adivina qué palabras componen la traducción de una expresión en mitad de una frase.
        public string Propose(string translation)
        {
            if (Matches is not [{ Source: { } source } match]) return translation;
            if (Flatten(Text) == source) return match.Term;
            if (match.Occurrences != 1 || source == match.Term) return translation;
            int[] positions = [.. Positions(translation, source)];
            if (positions.Length != 1) return translation;
            int at = positions[0];
            string proposal = string.Concat(translation.AsSpan(0, at), match.Term, translation.AsSpan(at + source.Length));
            return Problem(proposal) is null ? proposal : translation;
        }

        public string? Problem(string translation)
        {
            if (translation.Length > ModelValidator.MaxTextLength ||
                translation.Count(c => c is '\n' or '\u2028' or '\u2029') >= ModelValidator.MaxTextLines ||
                translation.Any(c => char.IsControl(c) && c is not '\n' and not '\t'))
            {
                return "Revisa la longitud, los saltos de línea o los caracteres de control.";
            }

            string flat = Flatten(translation);
            bool[]? used = _expected.Length > 1 ? new bool[flat.Length] : null;
            foreach (Match match in _expected)
            {
                int actual = Positions(flat, match.Term, used).Count();
                int required = match.Occurrences;
                if (match.Source is { } source)
                {
                    if (actual < required)
                    {
                        return $"«{source}» → «{match.Term}» · se esperan al menos {required} y hay {actual}.";
                    }
                }
                else if (actual != required)
                {
                    return $"«{match.Term}» · se esperan {required} y hay {actual} en la traducción.";
                }
            }

            return null;
        }
    }

    internal sealed class Correction(Original source, string modelText, string text)
    {
        public Original Source { get; } = source;
        public string ModelText { get; } = modelText;
        public string Text { get; set; } = text;
    }

    private static string Flatten(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static IEnumerable<int> Positions(string text, string term, bool[]? used = null)
    {
        int offset = 0;
        int at;
        while ((at = text.IndexOf(term, offset, StringComparison.Ordinal)) >= 0)
        {
            int end = at + term.Length;
            if ((at == 0 || !Word(text[at - 1]) || !Word(term[0])) &&
                (end == text.Length || !Word(text[end]) || !Word(term[^1])) &&
                (used is null || !used.AsSpan(at, term.Length).Contains(true)))
            {
                if (used is not null) used.AsSpan(at, term.Length).Fill(true);
                yield return at;
                offset = end;
            }
            else
            {
                offset = at + 1;
            }
        }
    }

    // En japonés y chino un nombre puede ir seguido de otra palabra sin espacio.
    private static bool Word(char c) => c is not (>= '\u3040' and <= '\u30ff' or >= '\u3400' and <= '\u9fff')
        && (char.IsLetterOrDigit(c) || c == '_' || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark);
}

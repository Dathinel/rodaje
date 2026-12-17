using System.Text;

namespace Rodaje.App.Services.Translate;

internal sealed record GlossaryTerm(string Source, string Target);

/// <summary>Una lista inmutable. Un fallo de validación al combinar un TSV conserva el borrador entero.</summary>
internal sealed class TranslationGlossary
{
    public const int MaxEntries = 256;
    public const int MaxLength = 120;
    public const int MaxBytes = 256 * 1024;
    private const string Header = "origen\tdestino";
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static TranslationGlossary Empty { get; } = new([]);

    private TranslationGlossary(List<GlossaryTerm> entries) => Entries = entries.AsReadOnly();

    public IReadOnlyList<GlossaryTerm> Entries { get; }

    public TranslationGlossary Edit(int index, string source, string target)
    {
        var term = new GlossaryTerm(Clean(source), Clean(target));
        List<GlossaryTerm> entries = [.. Entries];
        if (index == -1)
        {
            entries.Add(term);
        }
        else
        {
            entries[index] = term;
        }

        if (entries.Count(t => t.Source == term.Source) > 1)
        {
            throw new TranslationException($"«{term.Source}» ya está en el glosario. Selecciona su fila para editarlo.");
        }

        EnsureLimit(entries.Count);
        return new TranslationGlossary(entries);
    }

    public TranslationGlossary Remove(int index)
    {
        List<GlossaryTerm> entries = [.. Entries];
        entries.RemoveAt(index);
        return new TranslationGlossary(entries);
    }

    public TranslationGlossary Merge(TranslationGlossary incoming)
    {
        List<GlossaryTerm> entries = [.. Entries];
        var existing = Entries.ToDictionary(t => t.Source, StringComparer.Ordinal);
        foreach (GlossaryTerm entry in incoming.Entries)
        {
            if (existing.TryGetValue(entry.Source, out GlossaryTerm? old))
            {
                if (old.Target != entry.Target)
                {
                    throw new TranslationException($"«{entry.Source}» ya se traduce como «{old.Target}». Resuelve la diferencia antes de importar.");
                }

                continue;
            }

            entries.Add(entry);
        }

        EnsureLimit(entries.Count);
        return new TranslationGlossary(entries);
    }

    private static string Clean(string value)
    {
        if (value.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029' or '\ufeff'))
        {
            throw new TranslationException("Cada término ocupa una sola línea, sin tabulaciones ni caracteres de control.");
        }

        string text = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length is 0 or > MaxLength)
        {
            throw new TranslationException($"Escribe el original y su traducción, de 1 a {MaxLength} caracteres cada uno.");
        }

        if (text[0] is '=' or '+' or '-' or '@')
        {
            throw new TranslationException("Para abrir el archivo en hojas de cálculo, evita los signos =, +, - y @ al inicio.");
        }

        try
        {
            _ = Utf8.GetByteCount(text);
        }
        catch (EncoderFallbackException ex)
        {
            throw new TranslationException("Hay un carácter incompleto. Escríbelo de nuevo.", ex);
        }

        return text;
    }

    private static void EnsureLimit(int count)
    {
        if (count > MaxEntries)
        {
            throw new TranslationException($"El glosario admite hasta {MaxEntries} términos por idioma.");
        }
    }

    public string ToTsv()
    {
        var text = new StringBuilder(Header).Append('\n');
        foreach (GlossaryTerm term in Entries)
        {
            text.Append(term.Source).Append('\t').Append(term.Target).Append('\n');
        }

        return text.ToString();
    }

    public static TranslationGlossary Parse(string text)
    {
        var entries = new List<GlossaryTerm>();
        var unique = new Dictionary<string, string>(StringComparer.Ordinal);
        int number = 0;
        using var reader = new StringReader(text.TrimStart('\ufeff'));
        bool first = true;
        while (reader.ReadLine() is { } line)
        {
            number++;
            if (string.IsNullOrWhiteSpace(line) && !line.Contains('\t')) continue;
            bool header = first && line.Equals(Header, StringComparison.OrdinalIgnoreCase);
            first = false;
            if (header) continue;
            int tab = line.IndexOf('\t');
            if (tab < 0 || tab != line.LastIndexOf('\t'))
            {
                throw new TranslationException($"Línea {number}. Se esperan dos columnas separadas por una tabulación.");
            }

            try
            {
                string source = Clean(line[..tab]);
                string target = Clean(line[(tab + 1)..]);
                if (unique.TryAdd(source, target))
                {
                    EnsureLimit(entries.Count + 1);
                    entries.Add(new GlossaryTerm(source, target));
                }
                else if (unique[source] != target)
                {
                    throw new TranslationException($"«{source}» tiene dos traducciones distintas.");
                }
            }
            catch (TranslationException ex)
            {
                throw new TranslationException($"Línea {number}. {ex.Message}", ex);
            }
        }

        return new TranslationGlossary(entries);
    }

    public static TranslationGlossary Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length > MaxBytes)
        {
            throw new TranslationException($"El archivo del glosario supera {MaxBytes / 1024} KiB.");
        }

        byte[] bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        try
        {
            return Parse(Utf8.GetString(bytes));
        }
        catch (DecoderFallbackException ex)
        {
            throw new TranslationException("Guarda el glosario en UTF-8 con dos columnas separadas por una tabulación.", ex);
        }
    }

    public void Write(string path)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(folder);
        string temp = Path.Combine(folder, $".glosario-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(Utf8.GetBytes(ToTsv()));
                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}

/// <summary>El idioma elegido es el destino. La detección del idioma de origen sigue disponible.</summary>
internal sealed class TranslationGlossaryStore(string root)
{
    private string FileFor(string code)
    {
        if (!SubtitleTrackTranslation.Languages.Any(language => language.Code == code))
        {
            throw new TranslationException("Selecciona un idioma de destino válido.");
        }

        return Path.Combine(root, "glosarios", code + ".tsv");
    }

    public TranslationGlossary Load(string code)
    {
        try
        {
            return TranslationGlossary.Read(FileFor(code));
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return TranslationGlossary.Empty;
        }
    }

    public void Export(string path, TranslationGlossary glossary)
    {
        if (!Path.GetExtension(path).Equals(".tsv", StringComparison.OrdinalIgnoreCase))
        {
            throw new TranslationException("Elige un nombre con la extensión .tsv.");
        }

        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        if (folder.Equals(Path.GetFullPath(Path.Combine(root, "glosarios")), StringComparison.OrdinalIgnoreCase))
        {
            throw new TranslationException("Elige una carpeta distinta de la que contiene los glosarios de Rodaje.");
        }

        glossary.Write(path);
    }

    public void Save(string code, TranslationGlossary original, TranslationGlossary edited)
    {
        string path = FileFor(code);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var guard = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
        if (!original.Entries.SequenceEqual(Load(code).Entries))
        {
            throw new TranslationException("El glosario cambió en otra ventana. Exporta tu borrador, cancela y vuelve a abrirlo para combinar los cambios.");
        }

        edited.Write(path);
    }
}

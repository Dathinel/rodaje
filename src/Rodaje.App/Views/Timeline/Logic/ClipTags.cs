using Rodaje.Core.Model;

namespace Rodaje.App.Views.Timeline;

/// <summary>
/// La etiqueta de sección (una píldora delante del nombre) y la nota (un papelito arriba a la derecha) de un clip: qué
/// cabe en su ancho y de qué color es cada sección.
/// </summary>
public static class ClipTags
{
    /// <summary>Giro del papelito de la nota, en grados (negativo: hacia la izquierda).</summary>
    public const double NoteAngle = -4;

    public const double Margin = 5;
    public const double Gap = 6;
    public const double MaxSectionWidth = 120;
    public const double MinSectionWidth = 28;
    public const double NoteWidth = 92;
    public const double MinNoteWidth = 40;

    // Alto libre que pide el papelito con una y con dos líneas, contando lo que baja su esquina izquierda al girar.
    public const double OneLineHeight = 22;
    public const double TwoLineHeight = 36;

    private const int Hues = 12;

    /// <summary>
    /// Ancho de la etiqueta y de la nota (0: no se dibuja) y las líneas de la nota en un clip con <paramref name="width"/>
    /// de ancho visible y <paramref name="height"/> de alto libre para la nota. Si no caben las dos, primero cede la nota
    /// y después la etiqueta, que antes de irse se recorta con puntos suspensivos.
    /// </summary>
    /// <param name="sectionWidth">Ancho que pide la etiqueta (<see cref="SectionWidth"/>); 0 si el clip no tiene sección.</param>
    public static (double Section, double Note, int NoteLines) Fit(double width, double height, double sectionWidth, bool hasNote)
    {
        double room = width - (2 * Margin);
        double section = sectionWidth <= 0 ? 0 : room >= sectionWidth ? sectionWidth : room >= MinSectionWidth ? room : 0;
        double left = room - section - (section > 0 ? Gap : 0);
        int lines = height >= TwoLineHeight ? 2 : height >= OneLineHeight ? 1 : 0;
        double note = hasNote && lines > 0 && left >= MinNoteWidth ? Math.Min(NoteWidth, left) : 0;
        return (section, note, note > 0 ? lines : 0);
    }

    /// <summary>
    /// Ancho que pide la etiqueta para un nombre: estimado por el número de letras (0,6 del tamaño de fuente cada una),
    /// sin medir el texto, para decidir lo que cabe igual dentro y fuera del árbol visual.
    /// </summary>
    public static double SectionWidth(string name, double fontSize)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Math.Min(MaxSectionWidth, Math.Ceiling(name.Length * fontSize * 0.6) + 12);
    }

    /// <summary>
    /// El color de una sección: siempre el mismo para el mismo nombre, uno de doce tonos claros sobre los que se lee un
    /// texto oscuro. No usa <see cref="string.GetHashCode()"/>, que cambia en cada arranque.
    /// </summary>
    public static (byte R, byte G, byte B) SectionColor(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        uint hash = 2166136261;
        foreach (char c in name)
        {
            hash = (hash ^ c) * 16777619;
        }

        return FromHsl(hash % Hues * (360.0 / Hues), 0.65, 0.72);
    }

    /// <summary>Las secciones que usan los clips de la secuencia, sin repetir y en orden alfabético.</summary>
    public static List<string> Sections(Sequence sequence)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        return [.. sequence.AllTracks.SelectMany(t => t.Clips).Select(c => c.Section).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.OrdinalIgnoreCase)];
    }

    private static (byte R, byte G, byte B) FromHsl(double hue, double saturation, double lightness)
    {
        double chroma = (1 - Math.Abs((2 * lightness) - 1)) * saturation;
        double x = chroma * (1 - Math.Abs((hue / 60 % 2) - 1));
        (double r, double g, double b) = ((int)(hue / 60)) switch
        {
            0 => (chroma, x, 0.0),
            1 => (x, chroma, 0.0),
            2 => (0.0, chroma, x),
            3 => (0.0, x, chroma),
            4 => (x, 0.0, chroma),
            _ => (chroma, 0.0, x),
        };
        double m = lightness - (chroma / 2);
        return ((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }
}

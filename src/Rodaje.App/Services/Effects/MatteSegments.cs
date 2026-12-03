using System.Globalization;

namespace Rodaje.App.Services.Effects;

/// <summary>
/// Un tramo añadido al video gris de una máscara: <see cref="Count"/> cuadros desde el <see cref="First"/>, contado desde
/// el primer cuadro del video principal (negativo: antes de él).
/// </summary>
internal readonly record struct MatteSegment(long First, int Count, string Path);

/// <summary>
/// Los tramos que «Quitar fondo» añade solo cuando el clip pasa a mostrar origen que su video gris no cubre. Viven junto
/// al principal como <c>nombre.&lt;primero&gt;+&lt;cuadros&gt;.mkv</c>: el proyecto no cambia, así deshacer y rehacer no los pierden.
/// </summary>
internal static class MatteSegments
{
    public static string PathFor(string matte, long first, int count) =>
        Path.Combine(Path.GetDirectoryName(matte) ?? "", string.Create(CultureInfo.InvariantCulture,
            $"{Path.GetFileNameWithoutExtension(matte)}.{first}+{count}{Path.GetExtension(matte)}"));

    /// <summary>Los tramos que hay en disco para <paramref name="matte"/>, por orden.</summary>
    public static List<MatteSegment> Find(string matte)
    {
        var found = new List<MatteSegment>();
        string stem = Path.GetFileNameWithoutExtension(matte) + ".", extension = Path.GetExtension(matte);
        try
        {
            if (Path.GetDirectoryName(matte) is not { Length: > 0 } folder || !Directory.Exists(folder))
            {
                return found;
            }

            foreach (string file in Directory.EnumerateFiles(folder, stem + "*" + extension))
            {
                string name = Path.GetFileName(file);
                if (!name.StartsWith(stem, StringComparison.OrdinalIgnoreCase) || !name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)
                    || name.Length <= stem.Length + extension.Length)
                {
                    continue;
                }

                string[] parts = name[stem.Length..^extension.Length].Split('+');
                if (parts.Length == 2 && long.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long first)
                    && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int count) && count > 0)
                {
                    found.Add(new MatteSegment(first, count, file));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Sin lista: vale solo el video principal.
        }

        found.Sort((a, b) => a.First.CompareTo(b.First));
        return found;
    }

    /// <summary>
    /// El primer hueco de <c>[first, end)</c> que no cubren ni el principal (<c>[0, mainCount)</c>) ni los tramos, o nulo si
    /// está todo cubierto.
    /// </summary>
    public static (long First, int Count)? FirstGap(long first, long end, long mainCount, IEnumerable<MatteSegment> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);
        List<(long From, long To)> covered = [(0, mainCount), .. segments.Select(s => (s.First, s.First + s.Count))];
        covered.Sort();
        long at = first;
        foreach ((long from, long to) in covered)
        {
            if (from > at)
            {
                break;
            }

            at = Math.Max(at, to);
        }

        if (at >= end)
        {
            return null;
        }

        long stop = covered.Where(c => c.From > at).Select(c => c.From).DefaultIfEmpty(end).Min();
        return (at, (int)Math.Min(Math.Min(stop, end) - at, int.MaxValue));
    }
}

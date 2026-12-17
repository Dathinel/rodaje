using Rodaje.Core.Model;

namespace Rodaje.App.Services.Titles;

/// <summary>El nombre con que se muestra un clip: el de su medio o, en un título, su texto.</summary>
public static class ClipLabels
{
    /// <summary>Largo máximo del texto de un título usado como nombre.</summary>
    public const int MaxTitleName = 80;

    /// <summary>Lo que se muestra de un título sin texto.</summary>
    public const string EmptyTitle = "Texto";

    /// <summary>Por qué un título no admite velocidad, slip ni estirar.</summary>
    public const string NoMaterial = "Un título no tiene material: su duración se cambia recortando sus bordes.";

    /// <summary>Cuánto se corrió un corte o un clip, en fotogramas con signo: «+12 fotogramas», «−1 fotograma», «0 fotogramas».</summary>
    public static string FrameShift(Rodaje.Core.Timing.Time shift, Rodaje.Core.Timing.Rational frameRate)
    {
        long frames = (long)Math.Round(shift.ToSeconds() * frameRate.ToDouble());
        string sign = frames > 0 ? "+" : frames < 0 ? "−" : "";
        return FormattableString.Invariant($"{sign}{Math.Abs(frames)} {(Math.Abs(frames) == 1 ? "fotograma" : "fotogramas")}");
    }

    /// <summary>
    /// El aviso de desfase de un clip con su enlazado: «+3», «−12»; con menos de un cuadro, una cifra decimal («+0,5»).
    /// </summary>
    public static string SyncFrames(double frames)
    {
        double rounded = Math.Abs(frames) >= 1 ? Math.Round(frames) : Math.Round(frames, 1);
        string sign = rounded > 0 ? "+" : rounded < 0 ? "−" : "±";
        string number = Math.Abs(rounded).ToString(Math.Abs(rounded) >= 1 ? "0" : "0.0", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',');
        return sign + number;
    }

    /// <summary>
    /// El aviso de una edición que falló con el nombre de cada clip en vez de su id interno: «el clip «clip-3f9…»» pasa a
    /// «el clip «voz»». Lo que va entre comillas angulares y no es el id de un clip se deja como está.
    /// </summary>
    public static string NameClipsIn(Project project, string message)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(message);
        return System.Text.RegularExpressions.Regex.Replace(message, "«([^»]+)»", match =>
        {
            string id = match.Groups[1].Value;
            Clip? clip = project.Sequences.SelectMany(s => s.AllTracks).SelectMany(t => t.Clips).FirstOrDefault(c => c.Id == id);
            return clip is not null && Name(project, clip) is { Length: > 0 } name ? "«" + name + "»" : match.Value;
        });
    }

    /// <summary>Nombre del clip; <paramref name="fallback"/> si es un medio que ya no está.</summary>
    public static string Name(Project project, Clip clip, string fallback = "")
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(clip);
        if (clip.SequenceId is { } nested)
        {
            return "▣ " + (project.FindSequence(nested)?.Name ?? "Compuesto");
        }

        return clip.Generator is { } generator ? TitleName(generator) : project.FindMedia(clip.MediaId)?.Name ?? fallback;
    }

    /// <summary>Una pasada del dibujo. Solo se indexa la biblioteca si hay varios clips y medios que buscar.</summary>
    internal sealed class TimelineNames(Project project)
    {
        private int _queries;
        private Dictionary<string, MediaRef>? _media;

        public string Get(Clip clip)
        {
            // Con mucho zoom o en una biblioteca pequeña cuesta menos recorrer la lista.
            if (clip.Generator is not null || clip.IsCompound || project.Media.Count < 16 || ++_queries <= 8)
            {
                return Name(project, clip);
            }

            _media ??= project.IndexMedia();
            return _media.GetValueOrDefault(clip.MediaId)?.Name ?? "";
        }
    }

    /// <summary>La primera línea con texto, acortada; <see cref="EmptyTitle"/> si no hay.</summary>
    public static string TitleName(ClipGenerator generator)
    {
        ArgumentNullException.ThrowIfNull(generator);
        if (generator.Template is { Name.Length: > 0 } template)
        {
            return template.Name;
        }

        if (generator.Kind != GeneratorKinds.Text)
        {
            return generator.Kind;
        }

        foreach (string line in generator.Text.Split('\n'))
        {
            string trimmed = line.Replace('\t', ' ').Trim();
            if (trimmed.Length > 0)
            {
                return trimmed.Length <= MaxTitleName ? trimmed : string.Concat(trimmed.AsSpan(0, MaxTitleName - 1), "…");
            }
        }

        return EmptyTitle;
    }

    /// <summary>Si el clip es un título (no tiene medio, miniaturas ni forma de onda).</summary>
    public static bool IsTitle(Clip clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        return clip.Generator is not null;
    }
}

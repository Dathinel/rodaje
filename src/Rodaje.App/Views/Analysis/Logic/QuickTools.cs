using Rodaje.App.Services.Shortcuts;
using Rodaje.Core.Model;

namespace Rodaje.App.Views.Analysis;

/// <summary>
/// Una herramienta rápida: la acción que lanza (la misma de los menús), su nombre, ícono, qué hace y su grupo (el mismo
/// submenú de Herramientas).
/// </summary>
public sealed record QuickTool(string ActionId, string Label, string Glyph, string Help, string Group);

/// <summary>Si la herramienta aplica a lo seleccionado y, si no, por qué (se dice en la ayuda y al pulsarla).</summary>
public readonly record struct QuickToolState(bool Available, string? Reason);

/// <summary>
/// Las herramientas que se usan a cada rato (silencios, ritmo, voz, ruido, estabilizar, color, subtítulos, texto), sin
/// WinUI: qué hay en la barra y cuándo aplica cada una, con las mismas reglas que sus diálogos.
/// </summary>
public static class QuickTools
{
    public const string AutoSubtitles = "tools.autoSubtitles";
    public const string TextToSpeech = "voice.textToSpeech";
    public const string AddText = "clip.addText";
    public const string RemoveBackground = "vision.removeBackground";
    public const string Reframe = "vision.reframe";
    public const string VoiceOver = "audio.voiceOver";
    public const string SyncAudio = "analysis.syncAudio";
    public const string RemoveFillers = "transcript.removeFillers";

    /// <summary>Herramientas de análisis del menú de clip que aplican al medio seleccionado.</summary>
    public static IReadOnlyList<string> ContextMenuActionIds(bool hasAudio, bool hasVideo)
    {
        var ids = new List<string>(hasAudio && hasVideo ? 10 : 5);
        if (hasAudio)
        {
            ids.AddRange(["analysis.silences", "analysis.beats", "analysis.ducking", SyncAudio, "analysis.noise"]);
        }

        if (hasVideo)
        {
            ids.AddRange(["analysis.stabilize", "analysis.autocolor", "analysis.whitebalance", RemoveBackground, Reframe]);
        }

        return ids;
    }

    public static IReadOnlyList<QuickTool> All { get; } =
    [
        new(ShellShortcuts.Montage, "Montaje automático", "\uE8B2", "Crea un montaje editable a partir de la selección o los medios de la biblioteca.", "Montaje"),
        new("analysis.silences", "Quitar silencios", "", "Corta las pausas del clip con sonido elegido.", "Audio"),
        new("analysis.beats", "Detectar ritmo", "", "Pone marcadores en los pulsos de la música elegida.", "Audio"),
        new("analysis.ducking", "Bajar música bajo la voz", "", "Baja la música elegida mientras suena la voz de otra pista.", "Audio"),
        new(SyncAudio, "Sincronizar por el sonido", "", "Alinea por su sonido los clips elegidos (la cámara y la grabadora); el que empieza antes no se mueve.", "Audio"),
        new("analysis.noise", "Reducir ruido", "", "Limpia el ruido de fondo de la voz (módulo «Audio con IA»).", "Audio"),
        new("analysis.stabilize", "Estabilizar", "", "Quita el temblor de cada video elegido.", "Imagen"),
        new("analysis.autocolor", "Color automático", "", "Corrige exposición y contraste de cada video elegido.", "Imagen"),
        new("analysis.whitebalance", "Balance de blancos automático", "", "Neutraliza el tono de cada video elegido.", "Imagen"),
        new(RemoveBackground, "Quitar fondo", "\uE7A8", "Recorta a la persona de cada video elegido y vuelve transparente el fondo (módulo «Visión con IA»).", "Imagen"),
        new(Reframe, "Reencuadre automático", "\uE7AD", "Sigue al sujeto en uno o varios planos seleccionados con un recorte 9:16, 1:1 o 4:5 (Visión con IA).", "Imagen"),
        new(AutoSubtitles, "Subtítulos automáticos", "", "Escribe los subtítulos a partir de la voz.", "Texto y voz"),
        new(RemoveFillers, "Quitar muletillas…", "", "Revisa las muletillas de la transcripción y quita las marcadas.", "Texto y voz"),
        new(ShellShortcuts.DubTrack, "Doblar pista de subtítulos", "\uE720", "Elige una voz por hablante y revisa la duración de cada frase.", "Texto y voz"),
        new(TextToSpeech, "Texto a voz", "", "Lee un texto en voz alta y lo pone en una pista de audio.", "Texto y voz"),
        new(AddText, "Añadir texto", "", "Un título de 5 s en el cursor.", "Texto y voz"),
        new(VoiceOver, "Grabar voz", "", "Graba tu voz desde el cursor mientras suena el resto.", "Texto y voz"),
    ];

    /// <param name="noiseModule">Si está instalado el módulo que limpia el ruido.</param>
    /// <param name="visionModule">Si está instalado el módulo de visión (quitar fondo y reencuadre).</param>
    /// <param name="subtitleModule">Si está instalado el módulo de subtítulos.</param>
    public static QuickToolState State(string actionId, Project project, Sequence sequence, IReadOnlyList<string> selection, bool noiseModule,
        bool visionModule = false, bool subtitleModule = false)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(sequence);
        ArgumentNullException.ThrowIfNull(selection);
        bool HasAudio(Clip c) => c.Generator is null && c.Enabled && project.FindMedia(c.MediaId) is { HasAudio: true };
        Clip? audio = selection.Select(id => sequence.FindClip(id)?.Clip).FirstOrDefault(c => c is not null && HasAudio(c));
        string? video = selection.FirstOrDefault(id => sequence.FindClip(id) is { } f && f.Clip.Generator is null
            && project.FindMedia(f.Clip.MediaId) is { HasVideo: true, FrameRate: not null });
        bool stillSelected = selection.Any(id => sequence.FindClip(id) is { } f
            && project.FindMedia(f.Clip.MediaId)?.IsStillImage == true);
        string videoMissing = stillSelected ? "No aplica a imágenes fijas." : "Selecciona un clip de video.";
        return actionId switch
        {
            RemoveFillers when audio is null => No("Selecciona un clip con voz."),
            RemoveFillers when project.FindTranscript(audio.MediaId) is null => No("Transcribe el medio desde «Subtítulos automáticos» del menú del clip."),
            RemoveFillers when Locked(sequence, audio.Id) is { } locked => No(locked),
            RemoveFillers => Yes,
            "analysis.silences" => audio is null ? No("Selecciona un clip con sonido.") : Yes,
            "analysis.beats" => audio is null ? No("Selecciona el clip de música.") : Yes,
            "analysis.ducking" when audio is null => No("Selecciona el clip de música."),
            "analysis.ducking" => sequence.AllTracks.Any(t => t != sequence.FindClip(audio.Id)!.Value.Track
                && t.Clips.Any(c => c.Id != audio.Id && c.Start < audio.End && c.End > audio.Start && HasAudio(c)))
                ? Yes : No("Hace falta una voz en otra pista mientras suena la música."),
            SyncAudio when SyncCandidates(sequence, selection, HasAudio).Count < 2 =>
                No("Selecciona dos clips con sonido o más (la cámara y la grabadora)."),
            SyncAudio when SyncCandidates(sequence, selection, HasAudio).Skip(1).Select(id => Locked(sequence, id)).FirstOrDefault(l => l is not null) is { } locked => No(locked),
            SyncAudio => Yes,
            "analysis.noise" when NoiseReduction.TargetClip(sequence, selection, HasAudio) is null =>
                No("Selecciona un clip con voz en una pista de audio (o un video con su audio enlazado)."),
            "analysis.noise" when !noiseModule => No("Hace falta el módulo «Audio con IA». Instálalo desde Complementos › Módulos de IA."),
            "analysis.noise" when NoiseReduction.TargetClips(sequence, selection, HasAudio).Select(c => Locked(sequence, c.Id)).ToList() is var locks
                && locks.TrueForAll(l => l is not null) => No(locks[0]!),
            "analysis.noise" => Yes,
            "analysis.stabilize" or "analysis.autocolor" or "analysis.whitebalance" => video is not null ? Yes : No(videoMissing),
            RemoveBackground or Reframe when video is null => No(videoMissing),
            RemoveBackground or Reframe when !visionModule => No("Hace falta el módulo «Visión con IA». Instálalo desde Complementos › Módulos de IA."),
            RemoveBackground or Reframe when VideoTargets(project, sequence, selection, vision: true) is { Clips.Count: 0, Skipped: [var why, ..] } => No(why),
            AutoSubtitles when Subtitles.AutoSubtitles.TargetClip(sequence, selection, HasAudio) is null =>
                No("Selecciona un clip con voz (un video con sonido o un clip de audio)."),
            AutoSubtitles when !subtitleModule => No("Hace falta el módulo «Subtítulos automáticos». Instálalo desde Complementos › Módulos de IA."),
            _ => Yes,
        };
    }

    /// <summary>Un clip con sonido por grupo enlazado, en orden de inicio: los que «Sincronizar por el sonido» alinearía (el primero es la referencia).</summary>
    public static IReadOnlyList<string> SyncCandidates(Sequence sequence, IReadOnlyList<string> selection, Func<Clip, bool> hasAudio)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(hasAudio);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var clips = new List<Clip>();
        foreach (string id in selection)
        {
            if (sequence.FindClip(id) is { } found && hasAudio(found.Clip) && seen.Add(found.Clip.LinkId ?? found.Clip.Id))
            {
                clips.Add(found.Clip);
            }
        }

        return [.. clips.OrderBy(c => c.Start).Select(c => c.Id)];
    }

    /// <summary>
    /// Los clips de video de la selección que una herramienta de imagen procesa, en su orden y sin repetir, y el motivo de
    /// cada uno que se salta (pista bloqueada; para las de visión, fotograma congelado). Un audio enlazado cuenta como su
    /// video; lo que no es video (títulos, fotos, música) no cuenta.
    /// </summary>
    public static (IReadOnlyList<Clip> Clips, IReadOnlyList<string> Skipped) VideoTargets(Project project, Sequence sequence, IReadOnlyList<string> selection,
        bool vision = false)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(sequence);
        ArgumentNullException.ThrowIfNull(selection);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var clips = new List<Clip>();
        var skipped = new List<string>();
        foreach (string id in selection)
        {
            if (sequence.FindClip(id) is not { } found || found.Clip.Generator is not null
                || project.FindMedia(found.Clip.MediaId) is not { HasVideo: true, FrameRate: not null } media
                || (vision && (media.Width <= 0 || media.Height <= 0)))
            {
                continue;
            }

            Clip clip = found.Clip;
            if (found.Track.Kind == TrackKind.Audio && clip.LinkId is { } link && sequence.VideoTracks.SelectMany(t => t.Clips)
                .FirstOrDefault(c => c.LinkId == link && c.MediaId == clip.MediaId) is { } linked)
            {
                clip = linked;
            }

            if (!seen.Add(clip.Id))
            {
                continue;
            }

            if (vision && clip.Speed is { Freeze: true })
            {
                skipped.Add("Un fotograma congelado no se puede analizar: hazlo sobre el clip original.");
            }
            else if (Locked(sequence, clip.Id) is { } locked)
            {
                skipped.Add(locked);
            }
            else
            {
                clips.Add(clip);
            }
        }

        return (clips, skipped);
    }

    /// <summary>El aviso final de una herramienta sobre varios clips: cuántos se hicieron y por qué no los demás (cada motivo, una vez).</summary>
    public static string Summary(int done, IReadOnlyList<string> skipped)
    {
        ArgumentNullException.ThrowIfNull(skipped);
        string reasons = string.Join(" ", skipped.GroupBy(r => r).Select(g => g.Count() == 1 ? g.Key : $"{g.Key} ({g.Count()} clips)"));
        if (done == 0)
        {
            return reasons;
        }

        string head = done == 1 ? "1 clip listo" : $"{done} clips listos";
        return skipped.Count == 0 ? head + "." : $"{head}; {skipped.Count} sin hacer. {reasons}";
    }

    /// <summary>
    /// Por qué no se puede cambiar el clip (su pista está bloqueada), o nulo. Las herramientas de IA lo miran antes de
    /// lanzar el módulo: si no, el cálculo entero se perdía al aplicar.
    /// </summary>
    public static string? Locked(Sequence sequence, string clipId)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        return sequence.FindClip(clipId) is { Track.Locked: true } found
            ? $"La pista «{found.Track.Name}» está bloqueada: desbloquéala para usar esta herramienta."
            : null;
    }

    private static QuickToolState Yes => new(true, null);

    private static QuickToolState No(string reason) => new(false, reason);
}

using Rodaje.Core.Editing;
using Rodaje.Core.Effects;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Playback.Composition;

namespace Rodaje.Engine.Timeline;

/// <summary>Un archivo de origen: el medio del proyecto y la ruta resuelta. Si la ruta cambia, es otro origen.</summary>
internal readonly record struct SourceKey(string MediaId, string Path);

/// <summary>Instantánea inmutable de una secuencia para reproducirla; se reconstruye tras cada edición.</summary>
internal sealed partial class TimelinePlan
{
    public const int AudioSampleRate = 48_000;

    private TimelinePlan(Sequence sequence, IReadOnlyList<VideoLayerPlan> layers, IReadOnlyList<VideoLayerPlan> hiddenLayers, AudioPlan audio,
        int missingContent, Sequence expanded)
    {
        SequenceId = sequence.Id;
        Expanded = expanded;
        for (int i = 0; i < layers.Count; i++)
        {
            layers[i].Ordinal = i;
        }

        Width = sequence.Width;
        Height = sequence.Height;
        FrameRate = sequence.FrameRate;
        Duration = sequence.Duration;
        Layers = layers;
        HiddenLayers = hiddenLayers;
        Audio = audio;
        MissingContent = missingContent;
        Lanes = [.. layers.SelectMany(l => l.Companion is { } companion ? new[] { l, companion } : [l])];
    }

    /// <summary>El mismo plan con otros carriles visibles (el del render en caché encima y los demás recortados).</summary>
    private TimelinePlan(TimelinePlan source, IReadOnlyList<VideoLayerPlan> layers)
    {
        SequenceId = source.SequenceId;
        Expanded = source.Expanded;
        for (int i = 0; i < layers.Count; i++)
        {
            layers[i].Ordinal = i;
        }

        Width = source.Width;
        Height = source.Height;
        FrameRate = source.FrameRate;
        Duration = source.Duration;
        Layers = layers;
        HiddenLayers = source.HiddenLayers;
        Audio = source.Audio;
        MissingContent = source.MissingContent;
        Lanes = [.. layers.SelectMany(l => l.Companion is { } companion ? new[] { l, companion } : [l])];
        Coverage = layers.Count > 0 && layers[^1].TrackId == CacheTrackId ? layers[^1] : null;
    }

    internal TimelinePlan WithLayers(IReadOnlyList<VideoLayerPlan> layers) => new(this, layers);

    /// <summary>Id del carril virtual del render en caché (D-060).</summary>
    public const string CacheTrackId = "#cache";

    /// <summary>El carril del render en caché si este plan lo lleva; nulo en un plan sin cobertura.</summary>
    public VideoLayerPlan? Coverage { get; }

    public string SequenceId { get; }

    public int Width { get; }

    public int Height { get; }

    public Rational FrameRate { get; }

    public Time Duration { get; }

    /// <summary>
    /// Cuadros de la secuencia que llegan a verse, contando el último aunque esté incompleto. La misma cuenta está en
    /// <c>RenderCacheScan.FrameCount</c> (App) y en <c>OfflineTimeline</c>: si cambia aquí, cámbiala también allí.
    /// </summary>
    public long FrameCount => Duration > Time.Zero ? (Duration - Time.FromTicks(1)).ToFrames(FrameRate) + 1 : 0;

    /// <summary>
    /// Capas visibles de abajo hacia arriba. Detrás de cada una van los carriles de los grupos de sus compuestos
    /// (<see cref="VideoLayerPlan.IsNested"/>), que se decodifican como los demás pero se componen dentro de su grupo.
    /// </summary>
    public IReadOnlyList<VideoLayerPlan> Layers { get; }

    /// <summary>
    /// La secuencia que se reproduce, con los compuestos desplegados y, en sus pistas de video, también las de los grupos
    /// (con los ids de los clips del plan): para buscar en el modelo lo que usa un clip del plan.
    /// </summary>
    public Sequence Expanded { get; }

    /// <summary>Los carriles visibles: cada capa y, detrás, su carril compañero si tiene transiciones.</summary>
    public IReadOnlyList<VideoLayerPlan> Lanes { get; }

    /// <summary>Pistas ocultas: no se componen, pero una recién ocultada se mantiene decodificada por si vuelve.</summary>
    public IReadOnlyList<VideoLayerPlan> HiddenLayers { get; }

    public AudioPlan Audio { get; }

    /// <summary>Transiciones de paquete cuyo contenido falta: se ven como fundido cruzado.</summary>
    public int MissingContent { get; }

    /// <summary>Los títulos de las pistas visibles que se ven en <c>[from, to)</c>, sin repetir contenido, de abajo arriba.</summary>
    public List<GeneratedContent> GeneratedContents(Time from, Time to)
    {
        var contents = new List<GeneratedContent>();
        var seen = new HashSet<GeneratedContent>();
        foreach (VideoLayerPlan layer in Layers)
        {
            for (int i = layer.FirstGeneratedEndingAfter(from); i < layer.Generated.Count && layer.Generated[i].Start < to; i++)
            {
                foreach (GeneratedContent content in layer.Generated[i].Contents)
                {
                    if (seen.Add(content))
                    {
                        contents.Add(content);
                    }
                }
            }
        }

        return contents;
    }

    /// <summary>Inicio del cuadro de la secuencia que se ve en <paramref name="time"/>, sin pasar del último.</summary>
    public Time FrameStart(Time time)
    {
        long frame = Math.Clamp(time.ToFrames(FrameRate), 0, Math.Max(0, FrameCount - 1));
        return Time.FromFrames(frame, FrameRate);
    }

    /// <summary>
    /// Copia lo que la reproducción necesita: se saltan pistas ocultas o mudas, clips desactivados y medios sin el flujo.
    /// Cada transición alarga el clip que sale media duración y adelanta el que entra otra media en el carril compañero
    /// de la pista; en audio, los dos suenan a la vez con fundidos complementarios.
    /// </summary>
    /// <param name="content">Curvas de las transiciones de paquete; sin él, se ven como fundido cruzado.</param>
    /// <exception cref="KeyNotFoundException">La secuencia no existe en el proyecto.</exception>
    public static TimelinePlan Build(Project project, string sequenceId, string projectDirectory, IEffectContent? content = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(sequenceId);
        // Cada clip compuesto se despliega en los clips que muestra (recursivo, sin ciclos), salvo los que tienen efectos o
        // transiciones propios, que se componen (o mezclan) aparte en su grupo.
        Func<Track, Clip, bool> keep = (track, clip) => track.Kind == TrackKind.Video ? VideoGroup(track, clip) : AudioGroup(project, track, clip);
        Sequence sequence = CompoundOps.Flatten(project, project.GetSequence(sequenceId), keep);
        Dictionary<string, MediaRef> media = project.IndexMedia();

        var video = new VideoBuilder(project, sequence, media, projectDirectory, content, keep);
        var hidden = new List<VideoLayerPlan>();
        for (int i = 0; i < sequence.VideoTracks.Count; i++)
        {
            Track track = sequence.VideoTracks[i];
            video.Add(track, i, track.Hidden ? hidden : video.Layers, groups: !track.Hidden, depth: 0);
        }

        var audio = new AudioBuilder(project, media, projectDirectory, keep);
        var audioTracks = new List<AudioTrackPlan>();
        var audioSources = new List<Track>();
        foreach (Track track in sequence.AudioTracks)
        {
            if (!track.Muted)
            {
                audioTracks.Add(audio.Track(track, Time.Zero, depth: 0));
                audioSources.Add(track);
            }
        }

        (List<AudioTrackPlan> routed, List<MixBusPlan> buses) = Route(sequence, audioSources, audioTracks);

        var expanded = new Sequence
        {
            Id = sequence.Id,
            Name = sequence.Name,
            FrameRate = sequence.FrameRate,
            Width = sequence.Width,
            Height = sequence.Height,
            ColorSpace = sequence.ColorSpace,
            SampleRate = sequence.SampleRate,
            VideoTracks = video.Tracks,
            AudioTracks = sequence.AudioTracks,
        };
        // La mezcla no admite sidechain externo: su llave tendría que ir por delante de todo lo que la forma.
        var audioPlan = new AudioPlan(AssignKeys(routed), sequence.MasterGainDb)
        {
            Buses = buses,
            MasterEffects = AudioEffects(sequence.MasterEffects) is { } master ? master with { SidechainTrackId = null } : null,
            MasterAutomation = Automation(sequence.MasterEffects, Time.Zero),
        };
        return new TimelinePlan(sequence, video.Layers, hidden, audioPlan, video.Missing, expanded);
    }

    /// <summary>
    /// Una posición por clip incluido, con la transición que sale de él. No se guarda entre ediciones.
    /// El índice por id también sirve al reunir trozos de audio, que pueden saltar clips más cortos que una muestra.
    /// </summary>
    private sealed class Cuts
    {
        private readonly Dictionary<string, int> _positions;
        private readonly Cut?[] _outgoing;

        public Cuts(Track track, List<Clip> included)
        {
            _positions = new Dictionary<string, int>(included.Count, StringComparer.Ordinal);
            for (int i = 0; i < included.Count; i++)
            {
                _positions.TryAdd(included[i].Id, i);
            }

            // Las transiciones pueden venir desordenadas de un compuesto. Como en el núcleo, gana la primera válida.
            var found = new TransitionInstance?[included.Count];
            foreach (TransitionInstance transition in track.Transitions)
            {
                if (_positions.TryGetValue(transition.From, out int from) && from + 1 < included.Count
                    && included[from + 1].Id == transition.To && included[from].End == included[from + 1].Start
                    && transition.Duration > Time.Zero)
                {
                    found[from] ??= transition;
                }
            }

            // De izquierda a derecha, cada parte cabe en lo que deja la vecina incluso en proyectos escritos a mano.
            _outgoing = new Cut?[included.Count];
            for (int from = 0; from + 1 < included.Count; from++)
            {
                if (found[from] is not { } transition)
                {
                    continue;
                }

                Time used = Entering(from)?.After ?? Time.Zero;
                Time before = Time.Max(Time.Zero, Time.Min(transition.Before, included[from].Duration - used));
                Time after = Time.Min(transition.After, included[from + 1].Duration);
                if (before + after > Time.Zero)
                {
                    _outgoing[from] = new Cut(transition, included[from].End, before, after);
                }
            }
        }

        public Cut? Entering(int index) => index > 0 ? _outgoing[index - 1] : null;

        public Cut? Leaving(int index) => _outgoing[index];

        public bool Leaves(string id) => _outgoing[_positions[id]] is not null;
    }

    /// <summary>
    /// En el tramo de un compuesto alargado por una transición (<c>[from, to)</c>, el clip ocupa <c>[clipStart, clipEnd)</c>),
    /// lo de dentro que toca un borde del compuesto y no tiene nada más allá se alarga hasta el borde del tramo con su
    /// propio material (o su cuadro congelado), como un clip suelto en una transición.
    /// </summary>
    private static void ExtendEdges(List<Clip> copied, Time from, Time to, Time clipStart, Time clipEnd, Dictionary<Clip, (Time Before, Time After)> extend)
    {
        List<Clip> media = copied.FindAll(c => !c.IsCompound && c.Generator is null);
        if (media.Count == 0)
        {
            return;
        }

        Clip first = media.MinBy(c => c.Start)!;
        Clip last = media.MaxBy(c => c.End)!;
        if (first.Start > from && first.Start <= clipStart)
        {
            extend[first] = (first.Start - from, extend.GetValueOrDefault(first).After);
        }

        if (last.End < to && last.End >= clipEnd)
        {
            extend[last] = (extend.GetValueOrDefault(last).Before, to - last.End);
        }
    }

    /// <summary>Hasta dónde llega el material del medio; sin duración conocida, no hay material extra.</summary>
    private static Time Material(MediaRef media) => media.Duration > Time.Zero ? media.Duration : Time.Zero;

    private static IEnumerable<Clip> Ordered(Track track)
    {
        // El modelo ya entrega las pistas en orden. Para las construidas a mano se conserva la ordenación estable.
        for (int i = 1; i < track.Clips.Count; i++)
        {
            if (track.Clips[i].Start < track.Clips[i - 1].Start)
            {
                return track.Clips.OrderBy(c => c.Start);
            }
        }

        return track.Clips;
    }

    private static SourceKey Key(MediaRef media, string projectDirectory) => new(media.Id, media.ResolvePath(projectDirectory));

    /// <summary>Una transición aplicable, su corte y sus dos mitades acotadas.</summary>
    private sealed record Cut(TransitionInstance Transition, Time At, Time Before, Time After);
}

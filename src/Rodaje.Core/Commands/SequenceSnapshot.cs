using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.Core.Commands;

/// <summary>Copia profunda del estado de una secuencia, base del deshacer.</summary>
/// <remarks>
/// Al restaurar, las pistas conservan su identidad de objeto, pero los clips son copias nuevas: fuera del
/// modelo, los clips se referencian por <see cref="Clip.Id"/>.
/// </remarks>
public sealed class SequenceSnapshot
{
    private readonly string _id;
    private readonly string _name;
    private readonly Rational _frameRate;
    private readonly int _width;
    private readonly int _height;
    private readonly int _sampleRate;
    private readonly double _masterGainDb;
    private readonly SequenceColorSpace _colorSpace;
    private readonly string? _startTimecode;
    private readonly EffectInstance[] _masterEffects;
    private readonly AudioBus[] _audioBuses;
    private readonly TrackEntry[] _videoTracks;
    private readonly TrackEntry[] _audioTracks;
    private readonly Marker[] _markers;
    private readonly Region[] _regions;

    private SequenceSnapshot(Sequence sequence, SequenceSnapshot? previous)
    {
        _id = sequence.Id;
        _name = sequence.Name;
        _frameRate = sequence.FrameRate;
        _width = sequence.Width;
        _height = sequence.Height;
        _sampleRate = sequence.SampleRate;
        _masterGainDb = sequence.MasterGainDb;
        _colorSpace = sequence.ColorSpace;
        _startTimecode = sequence.StartTimecode;
        _masterEffects = [.. sequence.MasterEffects.Select(e => e.Clone())];
        _audioBuses = [.. sequence.AudioBuses.Select(b => b.Clone())];
        _videoTracks = [.. sequence.VideoTracks.Select(t => Entry(t, previous?._videoTracks))];
        _audioTracks = [.. sequence.AudioTracks.Select(t => Entry(t, previous?._audioTracks))];
        _markers = [.. sequence.Markers.Select(m => m.Clone())];
        _regions = [.. sequence.Regions.Select(r => r.Clone())];
    }

    public string SequenceId => _id;

    internal IReadOnlyList<TrackEntry> VideoTracks => _videoTracks;

    internal IReadOnlyList<TrackEntry> AudioTracks => _audioTracks;

    public static SequenceSnapshot Capture(Sequence sequence) => Capture(sequence, null);

    /// <summary>
    /// Como <see cref="Capture(Sequence)"/>, pero lo que sigue igual que en <paramref name="previous"/> (una pista entera o,
    /// en una que cambió, cada clip y cada transición) comparte su copia en vez de clonarse otra vez: tras una edición,
    /// solo se copian los clips que tocó.
    /// </summary>
    public static SequenceSnapshot Capture(Sequence sequence, SequenceSnapshot? previous)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        return new SequenceSnapshot(sequence, previous);
    }

    /// <summary>Restaura el estado capturado; se puede llamar cuantas veces haga falta.</summary>
    public void Restore(Sequence sequence)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        sequence.Id = _id;
        sequence.Name = _name;
        sequence.FrameRate = _frameRate;
        sequence.Width = _width;
        sequence.Height = _height;
        sequence.SampleRate = _sampleRate;
        sequence.MasterGainDb = _masterGainDb;
        sequence.ColorSpace = _colorSpace;
        sequence.StartTimecode = _startTimecode;
        sequence.MasterEffects = [.. _masterEffects.Select(e => e.Clone())];
        sequence.AudioBuses = [.. _audioBuses.Select(b => b.Clone())];
        RestoreTracks(sequence.VideoTracks, _videoTracks);
        RestoreTracks(sequence.AudioTracks, _audioTracks);
        sequence.Markers.Clear();
        sequence.Markers.AddRange(_markers.Select(m => m.Clone()));
        sequence.Regions.Clear();
        sequence.Regions.AddRange(_regions.Select(r => r.Clone()));
    }

    /// <summary>Igualdad profunda con el estado capturado, incluida la identidad de las pistas.</summary>
    public bool Matches(Sequence sequence)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        return sequence.Id == _id
            && sequence.Name == _name
            && sequence.FrameRate == _frameRate
            && sequence.Width == _width
            && sequence.Height == _height
            && sequence.SampleRate == _sampleRate
            && sequence.MasterGainDb.Equals(_masterGainDb)
            && sequence.ColorSpace == _colorSpace
            && sequence.StartTimecode == _startTimecode
            && SequenceEqual(sequence.MasterEffects, [.. _masterEffects], EffectStateEquals)
            && SequenceEqual(sequence.AudioBuses, [.. _audioBuses], (a, b) => a.ContentEquals(b))
            && TracksMatch(sequence.VideoTracks, _videoTracks)
            && TracksMatch(sequence.AudioTracks, _audioTracks)
            && sequence.Markers.Count == _markers.Length
            && sequence.Markers.Zip(_markers).All(p => MarkerEquals(p.First, p.Second))
            && sequence.Regions.Count == _regions.Length
            && sequence.Regions.Zip(_regions).All(p => RegionEquals(p.First, p.Second));
    }

    public static bool MarkerEquals(Marker a, Marker b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Id == b.Id && a.Time == b.Time && a.Name == b.Name && a.Color == b.Color && a.Note == b.Note
            && a.ReviewAuthor == b.ReviewAuthor && a.ReviewResolved == b.ReviewResolved;
    }

    public static bool RegionEquals(Region a, Region b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Id == b.Id && a.Start == b.Start && a.End == b.End && a.Name == b.Name && a.Color == b.Color && a.Note == b.Note;
    }

    /// <summary>Compara contenido y marcas de bloqueo, silencio y visibilidad.</summary>
    public static bool TrackStateEquals(Track a, Track b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Locked == b.Locked
            && a.Muted == b.Muted
            && a.Hidden == b.Hidden
            && a.Height == b.Height
            && a.Solo == b.Solo
            && a.Armed == b.Armed
            && TrackContentEquals(a, b);
    }

    /// <summary>Compara identificador, tipo, nombre, rol, clips, efectos y transiciones, sin las marcas.</summary>
    public static bool TrackContentEquals(Track a, Track b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Id == b.Id
            && a.Kind == b.Kind
            && a.Name == b.Name
            && a.Role == b.Role
            && a.Output == b.Output
            && SequenceEqual(a.Sends, b.Sends, (x, y) => x.ContentEquals(y))
            && SequenceEqual(a.Clips, b.Clips, ClipStateEquals)
            && SequenceEqual(a.Effects, b.Effects, EffectStateEquals)
            && SequenceEqual(a.Transitions, b.Transitions, TransitionStateEquals);
    }

    public static bool TransitionStateEquals(TransitionInstance a, TransitionInstance b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Id == b.Id
            && a.Type == b.Type
            && a.From == b.From
            && a.To == b.To
            && a.Duration == b.Duration
            && a.Alignment == b.Alignment
            && a.Curve == b.Curve
            && a.Ease == b.Ease
            && DictionaryEqual(a.Parameters, b.Parameters, (x, y) => x.Equals(y))
            && DictionaryEqual(a.Options, b.Options, string.Equals);
    }

    public static bool ClipStateEquals(Clip a, Clip b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Id == b.Id
            && a.MediaId == b.MediaId
            && a.SequenceId == b.SequenceId
            && a.SourceIn == b.SourceIn
            && a.SourceOut == b.SourceOut
            && a.Start == b.Start
            && a.Duration == b.Duration
            && (a.Speed is null ? b.Speed is null : b.Speed is not null && a.Speed.ContentEquals(b.Speed))
            && a.LinkId == b.LinkId
            && a.Enabled == b.Enabled
            && a.Color == b.Color
            && a.GroupId == b.GroupId
            && a.Section == b.Section
            && a.Note == b.Note
            && (a.Generator is null ? b.Generator is null : b.Generator is not null && a.Generator.ContentEquals(b.Generator))
            && SequenceEqual(a.Effects, b.Effects, EffectStateEquals);
    }

    public static bool EffectStateEquals(EffectInstance a, EffectInstance b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Id == b.Id
            && a.Type == b.Type
            && a.Enabled == b.Enabled
            && DictionaryEqual(a.Parameters, b.Parameters, ParameterStateEquals)
            && DictionaryEqual(a.Options, b.Options, string.Equals);
    }

    private static bool DictionaryEqual<T>(Dictionary<string, T> a, Dictionary<string, T> b, Func<T, T, bool> equals)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        foreach ((string key, T value) in a)
        {
            if (!b.TryGetValue(key, out T? other) || !equals(value, other))
            {
                return false;
            }
        }

        return true;
    }

    public static bool ParameterStateEquals(Parameter a, Parameter b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Value.Equals(b.Value) && a.Keyframes.SequenceEqual(b.Keyframes);
    }

    private static bool SequenceEqual<T>(List<T> a, List<T> b, Func<T, T, bool> equals)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (int i = 0; i < a.Count; i++)
        {
            if (!equals(a[i], b[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static void RestoreTracks(List<Track> target, TrackEntry[] entries)
    {
        target.Clear();
        foreach (TrackEntry entry in entries)
        {
            entry.Track.CopyStateFrom(entry.State);
            target.Add(entry.Track);
        }
    }

    // Las copias de una instantánea nunca se modifican (restaurar copia de ellas), así que dos pueden compartirlas: una
    // pista igual entera y, en una que cambió, los clips y transiciones que siguen iguales.
    private static TrackEntry Entry(Track track, TrackEntry[]? previous)
    {
        foreach (TrackEntry entry in previous ?? [])
        {
            if (ReferenceEquals(entry.Track, track))
            {
                return TrackStateEquals(track, entry.State) ? entry : new TrackEntry(track, CloneSharing(track, entry.State));
            }
        }

        return new TrackEntry(track, track.Clone());
    }

    private static Track CloneSharing(Track track, Track copy)
    {
        Dictionary<string, Clip> clips = ById(copy.Clips, c => c.Id);
        Dictionary<string, TransitionInstance> transitions = ById(copy.Transitions, t => t.Id);
        return track.Clone(
            c => clips.TryGetValue(c.Id, out Clip? old) && ClipStateEquals(c, old) ? old : c.Clone(),
            t => transitions.TryGetValue(t.Id, out TransitionInstance? old) && TransitionStateEquals(t, old) ? old : t.Clone());
    }

    // TryAdd y no ToDictionary: un id repetido (un modelo a medio editar) no debe romper la captura.
    private static Dictionary<string, T> ById<T>(List<T> items, Func<T, string> id)
    {
        var byId = new Dictionary<string, T>(items.Count);
        foreach (T item in items)
        {
            byId.TryAdd(id(item), item);
        }

        return byId;
    }

    private static bool TracksMatch(List<Track> current, TrackEntry[] entries)
    {
        if (current.Count != entries.Length)
        {
            return false;
        }

        for (int i = 0; i < entries.Length; i++)
        {
            if (!ReferenceEquals(current[i], entries[i].Track) || !TrackStateEquals(current[i], entries[i].State))
            {
                return false;
            }
        }

        return true;
    }

    internal readonly record struct TrackEntry(Track Track, Track State);
}

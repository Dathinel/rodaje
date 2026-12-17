using System.Text.Json.Serialization;
using Rodaje.Core.Timing;

namespace Rodaje.Core.Model;

public enum TrackKind
{
    Video,
    Audio,
}

/// <summary>Pista con clips ordenados por posición y sin solaparse; los huecos no se guardan.</summary>
public sealed class Track
{
    public string Id { get; set; } = "";

    public TrackKind Kind { get; set; }

    public string Name { get; set; } = "";

    public bool Muted { get; set; }

    /// <summary>Una pista bloqueada no se puede modificar con ninguna operación de edición.</summary>
    public bool Locked { get; set; }

    public bool Hidden { get; set; }

    /// <summary>Función de la pista (<see cref="TrackRoles"/>, formato 5); nula en una pista corriente.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Role { get; set; }

    /// <summary>Solo de una pista de audio: con alguno puesto, solo suenan las pistas y buses con solo (formato 7).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Solo { get; set; }

    /// <summary>Armada para grabar: «Grabar voz» propone esta pista (formato 7).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Armed { get; set; }

    /// <summary>Bus al que sale una pista de audio (<see cref="AudioBus.Id"/>); nulo, a la mezcla (formato 7).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Output { get; set; }

    /// <summary>Envíos de una pista de audio a buses, como mucho uno por bus (formato 7).</summary>
    [JsonIgnore]
    public List<AudioSend> Sends { get; set; } = [];

    /// <summary><see cref="Sends"/> en el archivo: no se escribe si está vacía.</summary>
    [JsonPropertyName("sends")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public List<AudioSend>? SendsInFile
    {
        get => Sends.Count > 0 ? Sends : null;
        set => Sends = value ?? [];
    }

    /// <summary>Alto de la pista en la línea de tiempo, en píxeles (formato 11); nulo: el de siempre.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Height { get; set; }

    public const int MinHeight = 24;

    public const int MaxHeight = 320;

    public List<Clip> Clips { get; set; } = [];

    /// <summary>Efectos de toda la pista (por ejemplo el volumen); sus keyframes están en tiempo de la secuencia.</summary>
    public List<EffectInstance> Effects { get; set; } = [];

    /// <summary>Transiciones en los cortes entre clips contiguos, ordenadas por posición.</summary>
    public List<TransitionInstance> Transitions { get; set; } = [];

    [JsonIgnore]
    public Time End => Clips.Count == 0 ? Time.Zero : Clips[^1].End;

    /// <summary>Clip que cubre el instante dado (el inicio cuenta, el final no).</summary>
    public Clip? ClipAt(Time time)
    {
        int lo = 0;
        int hi = Clips.Count;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) / 2);
            if (Clips[mid].Start <= time)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        return lo > 0 && time < Clips[lo - 1].End ? Clips[lo - 1] : null;
    }

    public void SortClips() => Clips.Sort((a, b) => a.Start.CompareTo(b.Start));

    public Track Clone() => Clone(c => c.Clone(), t => t.Clone());

    /// <summary>Como <see cref="Clone()"/>, pero cada clip y cada transición se copian con <paramref name="clip"/> y <paramref name="transition"/>.</summary>
    internal Track Clone(Converter<Clip, Clip> clip, Converter<TransitionInstance, TransitionInstance> transition)
    {
        Track copy = (Track)MemberwiseClone();
        copy.Clips = Clips.ConvertAll(clip);
        copy.Effects = Effects.ConvertAll(e => e.Clone());
        copy.Transitions = Transitions.ConvertAll(transition);
        copy.Sends = Sends.ConvertAll(t => t.Clone());
        return copy;
    }

    /// <summary>Una copia con todo menos los clips (que quedan vacíos); comparte efectos, envíos y transiciones: es para serializar, no para editar.</summary>
    internal Track WithoutClips()
    {
        Track copy = (Track)MemberwiseClone();
        copy.Clips = [];
        return copy;
    }

    /// <summary>Copia todo el estado de <paramref name="other"/> salvo los clips, que siguen siendo los de esta pista.</summary>
    internal void CopyHeaderFrom(Track other)
    {
        Id = other.Id;
        Kind = other.Kind;
        Name = other.Name;
        Muted = other.Muted;
        Locked = other.Locked;
        Hidden = other.Hidden;
        Role = other.Role;
        Solo = other.Solo;
        Armed = other.Armed;
        Output = other.Output;
        Sends = other.Sends.ConvertAll(t => t.Clone());
        Height = other.Height;
        Effects = other.Effects.ConvertAll(e => e.Clone());
        Transitions = other.Transitions.ConvertAll(t => t.Clone());
    }

    /// <summary>Copia el estado de otra pista sobre esta, conservando la identidad del objeto.</summary>
    internal void CopyStateFrom(Track other)
    {
        Id = other.Id;
        Kind = other.Kind;
        Name = other.Name;
        Muted = other.Muted;
        Locked = other.Locked;
        Hidden = other.Hidden;
        Role = other.Role;
        Solo = other.Solo;
        Armed = other.Armed;
        Output = other.Output;
        Sends = other.Sends.ConvertAll(t => t.Clone());
        Height = other.Height;
        Clips = other.Clips.ConvertAll(c => c.Clone());
        Effects = other.Effects.ConvertAll(e => e.Clone());
        Transitions = other.Transitions.ConvertAll(t => t.Clone());
    }

    public TransitionInstance? FindTransition(string transitionId) => Transitions.Find(t => t.Id == transitionId);

    /// <summary>La transición del corte donde termina <paramref name="clipId"/>, si la hay.</summary>
    public TransitionInstance? TransitionFrom(string clipId) => Transitions.Find(t => t.From == clipId);

    /// <summary>La transición del corte donde empieza <paramref name="clipId"/>, si la hay.</summary>
    public TransitionInstance? TransitionTo(string clipId) => Transitions.Find(t => t.To == clipId);
}

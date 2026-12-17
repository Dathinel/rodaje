using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Engine.Timeline;

namespace Rodaje.App.Services;

/// <summary>Estado del reproductor que publica el hilo de render; se reemplaza entero, así que se lee sin candado.</summary>
public sealed record PlaybackSnapshot(Time Position, Time Duration, bool IsPlaying, long Frame, long FrameCount, string Status)
{
    public static readonly PlaybackSnapshot Empty = new(Time.Zero, Time.Zero, false, 0, 0, "Preparando el reproductor…");

    /// <summary>Refrescos en los que alguna capa no tenía su cuadro a tiempo, desde que se abrió la secuencia.</summary>
    public long FramesDropped { get; init; }

    /// <summary>Última solicitud de posición ya aplicada al publicar este estado.</summary>
    public long SeekVersion { get; init; }

    /// <summary>Alguna capa en pantalla sale de un proxy de vista previa.</summary>
    public bool UsesProxy { get; init; }

    /// <summary>Velocidad de la lanzadera (<see cref="Shuttle"/>): 0 en pausa, 1 reproduciendo, otra cosa si recorre a saltos.</summary>
    public int ShuttleRate { get; init; }

    /// <summary>Por cuánto divide la calidad de la vista previa la resolución (1, 2 o 4); no cuenta la mitad por panel chico.</summary>
    public int PreviewDivisor { get; init; } = 1;
}

/// <summary>
/// El reproductor visto desde la interfaz. Todas las llamadas encolan una orden y vuelven enseguida: nunca esperan al
/// hilo de render.
/// </summary>
public interface IPlaybackEngine
{
    PlaybackSnapshot Snapshot { get; }

    /// <summary>Reproduce otra secuencia desde el principio. <paramref name="project"/> pasa a ser del motor: no se vuelve a tocar.</summary>
    void Load(Project project, string sequenceId);

    /// <summary>El proyecto cambió: el motor toma esta copia sin parar ni mover la posición. Tampoco se vuelve a tocar.</summary>
    void Reload(Project project);

    void Play();

    void Pause();

    void TogglePlayPause();

    void Seek(Time position);

    /// <summary>Última búsqueda solicitada. Cero para reproductores sin confirmación asíncrona.</summary>
    long SeekVersion => 0;

    void StepFrames(int frames);

    /// <summary>Cuándo decodifica la vista previa el proxy de un medio en vez del original.</summary>
    void SetProxyUsage(ProxyUsage usage);
}

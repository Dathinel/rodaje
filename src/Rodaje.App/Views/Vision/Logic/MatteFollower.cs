using System.Globalization;
using Rodaje.App.Services;
using Rodaje.App.Services.Crashes;
using Rodaje.App.Services.Effects;
using Rodaje.Core.Effects;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Media;
using Rodaje.Media.Video;
using Rodaje.Modules.Protocol;
using O = Rodaje.Core.Model.BuiltInEffects.MaskOptions;

namespace Rodaje.App.Views.Vision;

/// <summary>
/// El tramo que le falta a una máscara de «Quitar fondo»: <paramref name="Count"/> cuadros del medio desde el
/// <paramref name="First"/>, que se guardan en <paramref name="Output"/> (junto a <paramref name="Matte"/>).
/// </summary>
internal sealed record MatteGap(string Matte, string MediaPath, string MediaName, Rational FrameRate, long First, int Count, bool HighQuality, string Output);

/// <summary>
/// Mantiene al día «Quitar fondo» cuando el clip cambia: tras cada edición mira si algún clip muestra origen que su
/// video gris no cubre (se alargó un borde, se deslizó el contenido) y calcula solo ese tramo, de fondo. Lo que ya
/// faltaba al abrir el proyecto no se calcula solo: espera a que ese clip cambie o a que se vuelva a usar «Quitar
/// fondo». El tramo queda en un archivo junto al principal (<see cref="MatteSegments"/>) y el proyecto no cambia: lo ya
/// cubierto se sigue viendo recortado mientras tanto, y deshacer y rehacer no pierden ni repiten nada.
/// </summary>
internal sealed class MatteFollower
{
    private readonly EditorSession _session;
    private readonly Func<MatteGap, Task<bool>> _extend;
    private readonly Action<string> _extended;
    private readonly Func<string, (long Frames, int Side)?> _probe;
    private readonly Dictionary<string, (long Frames, int Side)?> _probed = new(StringComparer.OrdinalIgnoreCase);

    // Tramos que no se pudieron calcular (sin módulo, cancelado, error) o que ya faltaban al abrir: no se piden hasta
    // abrir otro proyecto (si el clip cambia, el tramo que falta es otro).
    private readonly HashSet<string> _givenUp = new(StringComparer.OrdinalIgnoreCase);
    private bool _running;
    private bool _again;
    private bool _opened;
    private int _projectGeneration;

    /// <param name="extend">Calcula el tramo y deja su archivo; <c>false</c> si no se puede (por ejemplo, sin el módulo).</param>
    /// <param name="extended">El video gris de esta ruta ganó un tramo: hay que volver a leerlo.</param>
    /// <param name="probe">Cuadros y lado mayor de un video gris, o nulo si no se puede leer; por omisión, con <see cref="ThumbnailDecoder"/>.</param>
    public MatteFollower(EditorSession session, Func<MatteGap, Task<bool>> extend, Action<string> extended, Func<string, (long Frames, int Side)?>? probe = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(extend);
        ArgumentNullException.ThrowIfNull(extended);
        _session = session;
        _extend = extend;
        _extended = extended;
        _probe = probe ?? Probe;
        session.HistoryChanged += (_, _) => Check();
        session.ProjectOpened += (_, _) =>
        {
            _projectGeneration++;
            _givenUp.Clear();
            _opened = true;
            Check();
        };
    }

    /// <summary>Termina cuando no queda ningún tramo por calcular (para las pruebas).</summary>
    internal Task Idle { get; private set; } = Task.CompletedTask;

    private void Check()
    {
        // Un arrastre ejecuta un paso por movimiento del puntero: se mira al soltar.
        if (_session.IsInGesture)
        {
            return;
        }

        if (_running)
        {
            _again = true;
            return;
        }

        _running = true;
        Idle = RunAsync();
        UiTask.Run(Idle);
    }

    private async Task RunAsync()
    {
        try
        {
            do
            {
                _again = false;
                // Al abrir se anotan los huecos del proyecto tal como se abrió (sin las ediciones que lleguen mientras).
                List<Candidate>? asOpened = _opened ? Candidates() : null;
                _opened = false;
                while (true)
                {
                    // Se abrió otro proyecto mientras se calculaba: la siguiente vuelta lo anota sin calcular.
                    if (asOpened is null && _opened)
                    {
                        break;
                    }

                    List<Candidate> candidates = asOpened ?? Candidates();
                    int generation = _projectGeneration;
                    var skipped = new HashSet<string>(_givenUp, StringComparer.OrdinalIgnoreCase);
                    MatteGap? gap = candidates.Count == 0 ? null : await Task.Run(() => FirstGap(candidates, skipped));
                    if (generation != _projectGeneration || gap is null)
                    {
                        break;
                    }

                    if (asOpened is not null)
                    {
                        _givenUp.Add(gap.Output);
                        continue;
                    }

                    bool done = false;
                    try
                    {
                        done = await _extend(gap) && File.Exists(gap.Output);
                    }
                    catch (OperationCanceledException)
                    {
                        // Cancelado desde Trabajos: no se insiste.
                    }
                    catch (Exception ex) when (ex is ModuleException or MediaException or IOException or InvalidOperationException or UnauthorizedAccessException)
                    {
                        _session.Notify(NotificationSeverity.Warning, "Quitar fondo",
                            $"No se pudo recortar el tramo nuevo de «{gap.MediaName}»: {ex.Message} Vuelve a usar «Quitar fondo» en el clip.");
                    }

                    if (done)
                    {
                        _extended(gap.Matte);
                    }
                    else
                    {
                        _givenUp.Add(gap.Output);
                    }
                }
            }
            while (_again);
        }
        finally
        {
            _running = false;
        }
    }

    private readonly record struct Candidate(string Matte, MediaRef Media, long MainFirst, long From, long To);

    /// <summary>Cada máscara de imagen activa con los cuadros que su clip necesita, contados desde el primero de su video gris.</summary>
    private List<Candidate> Candidates()
    {
        string? folder = _session.FilePath is { Length: > 0 } file ? Path.GetDirectoryName(Path.GetFullPath(file)) : null;
        var found = new List<Candidate>();
        foreach (Clip clip in _session.Project.Sequences.SelectMany(s => s.VideoTracks).SelectMany(t => t.Clips))
        {
            // En un congelado el tiempo de los efectos es virtual: no corresponde a cuadros del origen.
            if (clip.Generator is not null || clip.Speed is { Freeze: true }
                || _session.Project.FindMedia(clip.MediaId) is not { FrameRate: { } rate } media)
            {
                continue;
            }

            foreach (EffectInstance effect in clip.Effects)
            {
                if (effect.Type != BuiltInEffects.Mask || !effect.Enabled
                    || MaskGeometry.ParseShape(effect.Options.GetValueOrDefault(O.Shape)) != MaskShape.Image
                    || LutReference.ResolveFile(effect.Options.GetValueOrDefault(O.Matte), folder) is not { } matte)
                {
                    continue;
                }

                double start = double.TryParse(effect.Options.GetValueOrDefault(O.MatteStart), NumberStyles.Float, CultureInfo.InvariantCulture,
                    out double s) && double.IsFinite(s) ? s : 0;
                long mainFirst = (long)Math.Round(start * VisionTools.Fps(rate));
                (long first, int count) = VisionTools.FrameSpan(clip, rate);
                found.Add(new Candidate(matte, media, mainFirst, first - mainFirst, first - mainFirst + count));
            }
        }

        return found;
    }

    private MatteGap? FirstGap(List<Candidate> candidates, HashSet<string> skipped)
    {
        foreach (Candidate c in candidates)
        {
            if (!_probed.TryGetValue(c.Matte, out (long Frames, int Side)? main) || main is null)
            {
                _probed[c.Matte] = main = _probe(c.Matte);
            }

            if (main is not { Frames: > 0 } known
                || MatteSegments.FirstGap(c.From, c.To, known.Frames, MatteSegments.Find(c.Matte)) is not { } gap)
            {
                continue;
            }

            string output = MatteSegments.PathFor(c.Matte, gap.First, gap.Count);
            if (!skipped.Contains(output))
            {
                // La calidad no se guarda en el proyecto: se deduce del tamaño del video gris (1024 solo con «Alta»).
                return new MatteGap(c.Matte, c.Media.Path, c.Media.Name, c.Media.FrameRate!.Value, c.MainFirst + gap.First, gap.Count,
                    known.Side >= VisionTools.MaskSide(highQuality: true), output);
            }
        }

        return null;
    }

    private static (long Frames, int Side)? Probe(string path)
    {
        try
        {
            using ThumbnailDecoder decoder = ThumbnailDecoder.Open(path);
            return (decoder.Stream.FrameCount, Math.Max(decoder.Stream.DisplayWidth, decoder.Stream.DisplayHeight));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or UnauthorizedAccessException
            or Rodaje.Media.MediaException)
        {
            return null;
        }
    }
}

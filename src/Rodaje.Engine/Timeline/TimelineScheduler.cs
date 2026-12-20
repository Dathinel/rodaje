using System.Diagnostics;
using Rodaje.Core.Timing;
using Rodaje.Media.Proxies;
using Rodaje.Media.Video;
using Rodaje.Playback;
using Rodaje.Playback.Composition;

namespace Rodaje.Engine.Timeline;

/// <summary>Decide qué cuadro de cada capa mostrar en cada refresco y mantiene la decodificación por delante, con pre-roll en los cortes.</summary>
/// <remarks>
/// <para>
/// Hilos: <see cref="Tick"/>, el transporte y <see cref="Reload"/> llegan del hilo de la ventana y nunca esperan a un
/// decodificador. Cada decodificador trabaja en su propio <see cref="IDecodeExecutor"/>, de a un pedido, y el resultado
/// se guarda en el hilo que lo terminó. Cerrar decodificadores y resolver proxies ocurre en otro ejecutor de servicio.
/// Todo el estado vive bajo un único candado que nunca se retiene mientras se decodifica, se abre o se cierra un archivo.
/// </para>
/// <para>
/// Demanda: en cada cuadro de la secuencia cada capa pide a su medio el cuadro debido y los siguientes
/// (<c>PrefetchFrames</c>), y el primer tramo del clip que sigue si el corte está a menos de <c>PreRoll</c>. Las
/// ventanas de un medio que caen cerca se agrupan en tramos; cada tramo va al decodificador de ese medio que quedó más
/// cerca (sin buscar keyframe, si se puede) y, si no hay uno libre, se abre otro, hasta <c>MaxDecodersPerMedia</c>.
/// </para>
/// <para>
/// VRAM: cada decodificador reserva su pool completo de D3D11VA (referencias, caché y cuadros retenidos) contra un
/// presupuesto. El tamaño de la caché de cada uno sale de ese presupuesto al crear el pool. Para abrir uno nuevo se
/// cierran primero los que nadie usa; el pre-roll y las pistas ocultas no pasan del presupuesto, una capa visible sin
/// decodificador sí (y se cuenta). Un decodificador sin demanda se cierra tras <c>DecoderIdleTimeout</c>, o antes si hay
/// muchos abiertos.
/// </para>
/// </remarks>
internal sealed partial class TimelineScheduler : IDisposable
{
    /// <summary>Superficies retenidas fuera de la caché: las de las capas en pantalla, la composición en vuelo y las del decodificador.</summary>
    internal const int HeldSurfaces = 5;

    /// <summary>Caché mínima de un decodificador cuando falta VRAM.</summary>
    internal const int MinCacheFrames = 4;

    /// <summary>VRAM propia de cada decodificador fuera del pool (búferes de NVDEC), en superficies: medida en 4K, unos 34 MB.</summary>
    internal const int OverheadSurfaces = 3;

    /// <summary>Más que cualquier pre-roll posible: lo de las pistas ocultas nunca adelanta a lo visible.</summary>
    private static readonly Time WarmPenalty = Time.FromSeconds(60);

    private const long SeekCost = 1L << 40;
    private const int ForwardReach = 64;
    private const int ReferenceEstimate = 17;
    private const int CompactReferenceEstimate = 8;
    private static readonly TimeSpan PoolWait = TimeSpan.FromMilliseconds(300);
    private const double StartupMargin = 2.5;
    private const double MaxPreRollSeconds = 2;

    /// <summary>Desde esta velocidad, reproduciendo, se muestra el keyframe anterior al cuadro debido.</summary>
    internal const double ApproximateRate = 16;

    /// <summary>Lugares de la caché de un decodificador en reversa que sus tramos dejan libres.</summary>
    private const int ReverseCacheMargin = 2;

    /// <summary>
    /// Tope de la caché de un decodificador en reversa sin pool de D3D11VA (en la CPU o subiendo a texturas propias): un
    /// GOP largo más lo adelantado; con pool, el tope es lo que el pool admite (<see cref="VideoDecoder.MaxHardwarePoolSurfaces"/>).
    /// </summary>
    internal const int ReverseSoftwareCacheFrames = 128;

    private readonly Lock _gate = new();
    private readonly IAudioClock _clock;
    private readonly bool _stabilizePreviewCadence;
    private Time? _lastRefreshAt;
    private Time _lastRefreshFrame;
    private readonly IClipBackend _backend;
    private readonly VideoDecoderOptions _decoderOptions;
    private readonly TimelineFrameCache _cache;
    private readonly TimeProvider _time;
    private readonly int _prefetch;
    private readonly int _preRollFrames;
    private readonly Time _preRoll;
    private readonly TimeSpan _idleTimeout;
    private readonly int _maxFramesPerSource;

    /// <summary>Más caché que lo adelantado, el pre-roll y dos de margen no se usa: lo demás ya se mostró.</summary>
    private readonly int _usefulCacheFrames;
    private readonly long _maxCacheBytes;
    private readonly int _maxDecodersPerMedia;
    private readonly long _vramBudget;
    private readonly ProxyUsage _proxyUsage;
    private readonly MediaSourceResolver? _resolver;
    private readonly IEffectContent? _content;
    private readonly TimeSpan _partialTimeout;
    private readonly List<(VideoLayerPlan Plan, LayerState Main, LayerState? Incoming)> _stepped = [];
    private readonly IGeneratedContentCache? _titles;
    private readonly Time _titleLookahead;
    private readonly Dictionary<string, EffectListRing> _titleEffects = [];
    private readonly Dictionary<string, EffectListRing> _groupEffects = [];
    private long _lateTitles;
    private const int LateFramesCapacity = 256;
    private readonly long[] _lateRing = new long[LateFramesCapacity];
    private int _lateHead;
    private int _lateCount;
    private readonly List<HeldLayer> _held = [];
    private int _heldCount;
    private Time? _heldTime;
    private long? _titleEditAt;
    private long _seekAt;
    private bool _partialShown;
    private long _heldRefreshes;
    private long _partialPresentations;
    private readonly IDecodeExecutor _service;
    private readonly Dictionary<SourceKey, MediaState> _media = [];
    private readonly Dictionary<int, MediaState> _mediaById = [];
    private readonly Dictionary<int, DecoderState> _decoders = [];
    private readonly Dictionary<string, LayerState> _layers = [];
    private readonly Func<int, long, long> _urgency;

    private TimelinePlan _plan;
    private Dictionary<SourceKey, (double Rate, bool Reverse)> _rates;
    private int _nextId;
    private long _demandFrame = long.MinValue;
    private Time _demandTime;
    private bool _demandDirty;
    private long? _warmUntil;
    private bool _seekPending;
    private bool _endSignaled;
    private bool _disposed;
    private long _seeks;
    private long _decodeErrors;
    private int _decodersClosed;
    private long _vramPeak;
    private long _vramOverruns;
    private double _startupSeconds;
    private long _poolWaits;
    private double _poolWaitMs;
    private long _openedWhilePlaying;

    public TimelineScheduler(TimelinePlan plan, IAudioClock clock, IClipBackend backend, VideoDecoderOptions decoderOptions,
        TimelineSessionOptions options, long vramBudget)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(backend);
        ArgumentNullException.ThrowIfNull(decoderOptions);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(vramBudget);
        _plan = plan;
        _rates = Rates(plan);
        _clock = clock;
        _stabilizePreviewCadence = options.StabilizePreviewCadence;
        _backend = backend;
        _decoderOptions = decoderOptions;
        _time = options.TimeProvider;
        _prefetch = options.PrefetchFrames;
        _preRollFrames = options.PreRollFrames;
        _preRoll = Time.FromSeconds(options.PreRoll.TotalSeconds);
        _idleTimeout = options.DecoderIdleTimeout;
        _maxFramesPerSource = options.MaxFramesPerSource;
        _usefulCacheFrames = Math.Min(options.MaxFramesPerSource, options.PrefetchFrames + options.PreRollFrames + 2);
        _maxCacheBytes = options.MaxCacheBytes;
        _maxDecodersPerMedia = options.MaxDecodersPerMedia;
        _vramBudget = vramBudget;
        _proxyUsage = options.UseProxies;
        _resolver = options.UseProxies == ProxyUsage.Never ? null : options.ProxyResolver;
        _content = options.Content;
        _titles = options.Titles;
        _titleLookahead = Time.FromSeconds(options.TitleLookahead.TotalSeconds);
        _partialTimeout = options.PartialFrameTimeout;
        _cache = new TimelineFrameCache(options.MaxCacheBytes);
        _urgency = Urgency;
        _service = backend.CreateExecutor();
        if (_resolver is not null)
        {
            _resolver.StatusChanged += OnProxyStatusChanged;
        }

        List<(IDecodeExecutor, Action)> posts;
        lock (_gate)
        {
            _seekPending = true;
            _seekAt = _time.GetTimestamp();
            posts = UpdateDemand(CurrentSequenceFrame(), force: true);
        }

        PostAll(posts);
    }

    /// <summary>La reproducción llegó al final de la secuencia y el reloj quedó en pausa. Llega desde <see cref="Tick"/>.</summary>
    public event EventHandler? EndReached;

    /// <summary>Un archivo no se pudo abrir o un cuadro no se pudo decodificar. Puede llegar desde un hilo de decodificación.</summary>
    public event EventHandler<TimelineDecodeFailedEventArgs>? DecodeFailed;

    /// <summary>
    /// Un decodificador entregó un cuadro (o falló al pedirlo): el próximo <see cref="Tick"/> puede cambiar la composición.
    /// Llega desde el hilo del decodificador; quien lo escucha solo debe despertar a su propio hilo.
    /// </summary>
    public event EventHandler? FrameDelivered;

    public TimelinePlan Plan
    {
        get
        {
            lock (_gate)
            {
                return _plan;
            }
        }
    }

    public Time Position => _clock.Position;

    public bool IsPlaying => _clock.IsRunning;

    public bool IsSeekPending
    {
        get
        {
            lock (_gate)
            {
                return _seekPending;
            }
        }
    }

    public void Play()
    {
        Transition transition = default;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_plan.Duration <= Time.Zero)
            {
                return;
            }

            if (_clock.Position >= _plan.Duration)
            {
                transition = SeekLocked(Time.Zero);
            }

            _clock.Start();
            _demandDirty = true;
        }

        transition.Finish();
    }

    public void Pause()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _clock.Pause();
            _lastRefreshAt = null;

            // En pausa se vuelve al cuadro exacto si la reproducción rápida mostraba un keyframe cercano.
            _demandDirty = true;
        }
    }

    /// <summary>Lleva el reloj a <paramref name="position"/>, acotada a la secuencia, y descarta lo pendiente.</summary>
    public void Seek(Time position)
    {
        Transition transition;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            transition = SeekLocked(position);
        }

        transition.Finish();
    }

    /// <summary>Cambia la secuencia que se reproduce sin mover el reloj ni detenerlo.</summary>
    /// <remarks>
    /// Los cuadros guardados siguen valiendo para los clips que no cambiaron; las capas cuyo clip cambió esperan su
    /// cuadro nuevo. Con proxies, cada medio vuelve a mirar si su proxy está listo.
    /// </remarks>
    public void Reload(TimelinePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var released = new List<DecodedFrame>();
        List<(IDecodeExecutor, Action)> posts;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _lastRefreshAt = null;
            PrepareEditedLanes(_plan, plan);
            _plan = plan;
            var visible = plan.Lanes.Select(l => l.TrackId).ToHashSet();
            long now = _time.GetTimestamp();
            foreach (LayerState layer in _layers.Values)
            {
                if (visible.Contains(layer.TrackId))
                {
                    layer.HiddenSince = null;
                    continue;
                }

                // Al volver a verse empieza de cero en la posición de ese momento: lo que pasó oculta no es pérdida ni corte.
                layer.Release(released);
                layer.ActiveClip = null;
                layer.AwaitingCut = false;
                layer.Resync = true;
                layer.HiddenSince ??= now;
            }

            _rates = Rates(plan);
            foreach (MediaState media in _media.Values)
            {
                media.Unavailable.Clear();
                media.Requested.Clear();
                media.ResolvePending |= _resolver is not null;
                (media.PlaybackRate, media.Reverse) = _rates.GetValueOrDefault(media.Key, (1, false));
            }

            posts = UpdateDemand(CurrentSequenceFrame(), force: true);
        }

        Release(released, posts);
        PostAll(posts);
    }

    /// <summary>Elige la composición de este refresco. Nunca espera al decodificador: cada capa muestra lo más nuevo que tenga.</summary>
    public CompositionFrame Tick()
    {
        var released = new List<DecodedFrame>();
        var layers = new List<LayerFrame>();
        bool reachedEnd = false;
        CompositionFrame result;
        List<(IDecodeExecutor, Action)> posts;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Time position = _clock.Position;
            bool running = _clock.IsRunning;
            if (running && position >= _plan.Duration)
            {
                _clock.Pause();
                running = false;
                reachedEnd = !_endSignaled;
                _endSignaled = true;
            }

            Time time = _stabilizePreviewCadence && running && !_seekPending
                ? PreviewFrame(position)
                : _plan.FrameStart(position);
            bool warmExpired = _warmUntil is { } until && _time.GetTimestamp() >= until;
            posts = UpdateDemand(time.ToFrames(_plan.FrameRate), force: warmExpired || _demandDirty);
            bool settled = true;
            bool titlesReady = true;
            _stepped.Clear();
            foreach (VideoLayerPlan layerPlan in _plan.Layers)
            {
                LayerState main = Step(layerPlan, time, running, released, ref settled);
                LayerState? incoming = layerPlan.Companion is { } companion ? Step(companion, time, running, released, ref settled) : null;
                _stepped.Add((layerPlan, main, incoming));
                StepTitles(layerPlan, time, running, ref titlesReady);
            }

            settled &= titlesReady;
            if (running || _seekPending || titlesReady || _heldTime != time)
            {
                _titleEditAt = null;
            }

            // Al teclear en pausa, conservar el último rótulo hasta tener el nuevo evita un destello
            // de video sin texto. La espera no mueve el reloj ni se prolonga con cada tecla.
            bool held = _seekPending
                ? !settled && _time.GetElapsedTime(_seekAt) < _partialTimeout
                : _titleEditAt is { } edited && _time.GetElapsedTime(edited) < _partialTimeout;
            if (held)
            {
                PresentHeld(layers);
                if (_seekPending)
                {
                    _heldRefreshes++;
                }
            }
            else
            {
                foreach ((VideoLayerPlan layerPlan, LayerState _, LayerState? _) in _stepped)
                {
                    if (!layerPlan.IsNested && Assemble(layerPlan, time) is { } layer)
                    {
                        layers.Add(layer);
                    }
                }

                if (settled)
                {
                    Hold(layers, released);
                    _heldTime = time;
                }
                else if (_seekPending && !_partialShown)
                {
                    _partialShown = true;
                    _partialPresentations++;
                }
            }

            if (_seekPending && settled)
            {
                _seekPending = false;
                _demandDirty |= running;
            }

            CollectIdle(posts);
            result = new CompositionFrame(time, _plan.Width, _plan.Height, layers) { IsHeld = held };
        }

        Release(released, posts);
        PostAll(posts);
        if (reachedEnd)
        {
            EndReached?.Invoke(this, EventArgs.Empty);
        }

        return result;
    }

    public TimelineStats Stats(TimelineAudioStats audio)
    {
        lock (_gate)
        {
            var layers = _plan.Layers
                .Select(p => _layers.TryGetValue(p.TrackId, out LayerState? s) ? s.Snapshot(p.TrackIndex) : new LayerStats(p.TrackIndex, p.TrackId))
                .ToList();
            IEnumerable<LayerState> all = _layers.Values;
            List<DecoderState> open = [.. _decoders.Values.Where(d => !d.Closed && d.Decoder is not null)];
            return new TimelineStats(
                layers,
                all.Sum(l => l.Shown),
                all.Sum(l => l.Dropped),
                all.Sum(l => l.Late),
                all.Sum(l => l.Cuts),
                all.Sum(l => l.PreRollHits),
                all.Sum(l => l.PreRollMisses),
                all.Sum(l => l.LateAtCuts),
                open.Count,
                _decodersClosed,
                _cache.CostBytes,
                _cache.Count,
                _cache.BudgetBytes,
                _cache.Evictions,
                open.Sum(d => d.Decoder!.Statistics.Seeks),
                _decodeErrors,
                _seeks,
                audio)
            {
                VramBudgetBytes = _vramBudget,
                VramCommittedBytes = Committed(),
                VramPeakBytes = _vramPeak,
                VramOverruns = _vramOverruns,
                FailedMedia = _media.Values.Count(m => m.Failure is not null),
                ProxyDecoders = open.Count(d => d.Variant?.IsProxy == true),
                HeldRefreshes = _heldRefreshes,
                PartialPresentations = _partialPresentations,
                MissingContent = _plan.MissingContent,
                TransitionPreRollHits = all.Where(l => l.IsCompanion).Sum(l => l.PreRollHits),
                TransitionPreRollMisses = all.Where(l => l.IsCompanion).Sum(l => l.PreRollMisses),
                TransitionLateRefreshes = all.Where(l => l.IsCompanion).Sum(l => l.Late),
                LateFrames = SnapshotLateFrames(),
                Approximated = all.Sum(l => l.Approximated),
                LateTitles = _lateTitles,
                DecodersOpenedWhilePlaying = _openedWhilePlaying,
            };
        }
    }

    /// <summary>Veces que un decodificador esperó a que se liberaran otros pools para crear el suyo, y cuánto en total.</summary>
    internal (long Count, double Milliseconds) PoolWaits
    {
        get
        {
            lock (_gate)
            {
                return (_poolWaits, _poolWaitMs);
            }
        }
    }

    public void ResetStats()
    {
        lock (_gate)
        {
            foreach (LayerState layer in _layers.Values)
            {
                layer.ResetStats();
            }

            _lateHead = 0;
            _lateCount = 0;
            _vramPeak = Committed();
            _vramOverruns = 0;
            _heldRefreshes = 0;
            _partialPresentations = 0;
            _lateTitles = 0;
            _openedWhilePlaying = 0;
        }
    }

    private void RecordLateFrame(long frame)
    {
        // Varias capas tarde en el mismo cuadro (o el mismo cuadro en varios refrescos) cuentan una vez: si no, acortan la ventana.
        if (_lateCount > 0 && _lateRing[(_lateHead - 1 + LateFramesCapacity) % LateFramesCapacity] == frame)
        {
            return;
        }

        _lateRing[_lateHead] = frame;
        _lateHead = (_lateHead + 1) % LateFramesCapacity;
        if (_lateCount < LateFramesCapacity)
        {
            _lateCount++;
        }
    }

    private long[] SnapshotLateFrames()
    {
        if (_lateCount == 0)
        {
            return [];
        }

        long[] snapshot = new long[_lateCount];
        int start = (_lateHead - _lateCount + LateFramesCapacity) % LateFramesCapacity;
        for (int i = 0; i < _lateCount; i++)
        {
            snapshot[i] = _lateRing[(start + i) % LateFramesCapacity];
        }

        return snapshot;
    }

    /// <summary>Cierra todos los decodificadores y espera a que terminen: después se puede liberar el dispositivo.</summary>
    public void Dispose()
    {
        var released = new List<DecodedFrame>();
        var epochs = new List<CancellationTokenSource>();
        List<DecoderState> decoders;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            foreach (LayerState layer in _layers.Values)
            {
                layer.Release(released);
            }

            ReleaseHeld(released);

            // También los ya cerrados cuya liberación sigue en la cola del ejecutor de servicio: se los espera aquí, así
            // que su cuadro en curso se cancela aquí y no cuando el servicio llegue a la cancelación que dejó el cierre.
            // Hoy un decodificador no se cierra con un cuadro en vuelo (CollectIdle y MakeRoom exigen InFlight nulo; lo
            // comprueba TimelineDisposeHangTests), así que para los cerrados esto es una defensa por si eso cambia.
            decoders = [.. _decoders.Values];
            foreach (DecoderState decoder in decoders)
            {
                decoder.Closed = true;
                epochs.Add(decoder.Epoch);
            }

            _media.Clear();
            _mediaById.Clear();
            _cache.Clear();
        }

        if (_resolver is not null)
        {
            _resolver.StatusChanged -= OnProxyStatusChanged;
        }

        // El cuadro que cada uno decodifica ya no le sirve a nadie: sin cancelarlo, cerrar esperaba a que terminara cada uno.
        epochs.ForEach(e => e.Cancel());
        released.ForEach(f => f.Dispose());

        // Cada decodificador se libera en su propio hilo y todos a la vez: primero se les encarga a todos y después se
        // espera a cada uno, así cerrar tarda lo del más lento y no la suma. Antes se liberaban de a uno en el ejecutor
        // de servicio, detrás de los cierres pendientes que tuviera en cola: con muchos decodificadores cerrados por
        // falta de uso (o liberaciones lentas) la cola tardaba más que el tope y parecía un interbloqueo. Las liberaciones
        // que sigan en la cola de servicio encuentran luego el ejecutor detenido y el decodificador ya liberado.
        foreach (DecoderState decoder in decoders)
        {
            PostRetire(decoder);
        }

        // Un plazo para todos (y no uno por decodificador ni otro aparte para el servicio): con varios colgados, cerrar
        // tarda como mucho eso. Antes el servicio tenía sus propios 5 s detrás de los de los decodificadores.
        long deadline = Stopwatch.GetTimestamp() + (long)(CloseTimeout.TotalSeconds * Stopwatch.Frequency);
        foreach (DecoderState decoder in decoders)
        {
            StopExecutor(decoder, deadline);
        }

        switch (_service)
        {
            case DecodeThread service:
                service.Stop(Remaining(deadline, Stopwatch.GetTimestamp(), Stopwatch.Frequency, service.JoinTimeout));
                break;
            case IDisposable disposable:
                disposable.Dispose();
                break;
        }
    }

    /// <summary>
    /// Lo que espera <see cref="Dispose"/>, en total, a los hilos de los decodificadores y al de servicio. Interno para que
    /// las pruebas lo acorten; ningún hilo se espera más que su propio <see cref="DecodeThread.JoinTimeout"/>.
    /// </summary>
    internal TimeSpan CloseTimeout { get; init; } = DecodeThread.DefaultJoinTimeout;

    /// <summary>
    /// Los carriles cuyo clip bajo el cursor es otro (o el mismo con otros tiempos) por la edición: lo que muestren después
    /// arranca donde está el cursor. Si no, un clip que la edición trae bajo el cursor (al cambiar la velocidad de uno
    /// que ya había terminado) entraba como un corte natural: tomaba de la caché un cuadro anterior del mismo medio (el de
    /// otra capa) y contaba como perdidos los cuadros entre ese y el debido.
    /// </summary>
    private void PrepareEditedLanes(TimelinePlan previous, TimelinePlan plan)
    {
        Time time = plan.FrameStart(_clock.Position);
        if (previous.Width != plan.Width || previous.Height != plan.Height)
        {
            _heldTime = null;
        }

        bool waiting = false;
        foreach (VideoLayerPlan lane in plan.Lanes)
        {
            // Al editar, dar al hilo de texto el tiempo que queda hasta el próximo refresco. GeneratedAt
            // omite los tramos ya renderizados. Las variantes y los títulos futuros esperan a StepTitles.
            if (_titles is not null && lane.Generated.Count != 0 && lane.GeneratedAt(time) is { } title)
            {
                waiting |= !_titles.Prepare(title.ContentAt(time));
            }

            if (lane.ClipAt(time) is not { } clip || !_layers.TryGetValue(lane.TrackId, out LayerState? layer))
            {
                continue;
            }

            VideoClipPlan? before = previous.Lanes.FirstOrDefault(l => l.TrackId == lane.TrackId)?.ClipAt(time);
            if (before is null || !before.SameMapping(clip))
            {
                layer.Resync = true;
            }
        }

        if (waiting && _heldCount > 0 && _heldTime == time && !_seekPending && !_clock.IsRunning)
        {
            _titleEditAt ??= _time.GetTimestamp();
        }
        else
        {
            _titleEditAt = null;
        }
    }

    /// <summary>Por medio, la mayor velocidad de sus clips y si alguno va en reversa.</summary>
    private static Dictionary<SourceKey, (double Rate, bool Reverse)> Rates(TimelinePlan plan)
    {
        var rates = new Dictionary<SourceKey, (double Rate, bool Reverse)>();
        foreach (VideoLayerPlan lane in plan.Lanes.Concat(plan.HiddenLayers))
        {
            foreach (VideoClipPlan clip in lane.Clips)
            {
                (double rate, bool reverse) = rates.GetValueOrDefault(clip.Source, (0, false));
                rates[clip.Source] = (Math.Max(rate, clip.MaxRate), reverse || !clip.Forward);
            }
        }

        return rates;
    }

    /// <summary>Lleva cualquier giro en grados al múltiplo de 90 más cercano, entre 0 y 270.</summary>
    internal static int NormalizeRotation(int degrees)
    {
        int quarter = (int)Math.Round(degrees / 90.0, MidpointRounding.AwayFromZero);
        return ((quarter % 4) + 4) % 4 * 90;
    }
}

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Rodaje.App.Services;
using Rodaje.App.Services.Crashes;
using Rodaje.App.Services.Media;
using Rodaje.App.Services.Shortcuts;
using Rodaje.App.Shell;
using Rodaje.App.Views.Inspector;
using Rodaje.Core.Commands;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Engine.Presentation;

namespace Rodaje.App.Views.Timeline;

/// <summary>Acciones que registra la línea de tiempo (además de las del armazón).</summary>
internal static class TimelineActionIds
{
    public const string AutoCrossfade = TimelineShortcuts.AutoCrossfade;
    public const string LockEnvelopes = TimelineShortcuts.LockEnvelopes;
    public const string IgnoreGroups = TimelineShortcuts.IgnoreGroups;
    public const string CreateCompound = TimelineShortcuts.CreateCompound;
    public const string DecomposeCompound = TimelineShortcuts.DecomposeCompound;
    public const string LeaveCompound = TimelineShortcuts.LeaveCompound;
}

/// <summary>
/// La línea de tiempo: barra de herramientas, regla, cabeceras y pistas. Lee el modelo de la sesión y lo cambia solo con
/// comandos; los arrastres son gestos (un paso del historial) con pasos en vivo que el reproductor ve enseguida.
/// </summary>
internal sealed partial class TimelineView : UserControl, IEditorView
{
    /// <summary>Formato del arrastre desde la biblioteca: el texto es el identificador del medio.</summary>
    public const string MediaIdFormat = "rodaje/media-id";

    private readonly TimelineOverlay _overlay = new();
    private readonly HashSet<string> _selection = new(StringComparer.Ordinal);
    private TimelineRenderer? _renderer;
    private TrackHeaders? _headers;
    private EditorServices? _services;
    private IClipVisuals? _visuals;
    private bool _renderQueued;
    private readonly HashSet<string> _dirtyMedia = new(StringComparer.Ordinal);
    private bool _syncingBars;
    private bool _syncingZoom;
    private double? _zoomAnchor;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _zoomSettle;
    private bool _zoomAnimating;
    private string? _multicamKey;
    private readonly List<ToggleButton> _multicamButtons = [];
    private long _zoomAnimationStart;
    private ViewFrame _zoomFrom;
    private ViewFrame _zoomTo;
    private ViewFrame _zoomLast;
    private Time _shownDuration;
    private bool _fitPending;
    private ViewFrame? _fitted;

    public TimelineView()
    {
        InitializeComponent();
        SizeChanged += OnTimelineViewSizeChanged;
        Unloaded += OnUnloaded;
    }

    public event EventHandler<string>? MarkerContextRequested;

    public EditorSession? Session { get; private set; }

    /// <summary>Miniaturas y formas de onda; sin proveedor se dibujan marcadores de posición.</summary>
    public IClipVisuals? ClipVisuals
    {
        get => _visuals;
        set
        {
            if (ReferenceEquals(value, _visuals))
            {
                return;
            }

            if (_visuals is not null)
            {
                _visuals.Changed -= OnVisualsChanged;
            }

            _visuals = value;
            if (_visuals is not null)
            {
                _visuals.Changed += OnVisualsChanged;
            }

            Invalidate(content: true);
        }
    }

    internal TimelineRenderer? Renderer => _renderer;

    internal void SelectHeader(string? trackId) => _headers!.Select(trackId);

    private Collab.PeerLayer? _peerLayer;

    /// <summary>El desplegable de herramientas rápidas de la barra, para la autoprueba.</summary>
    internal Tools.ToolsBar QuickToolsMenu => QuickToolsBar;

    internal EditorServices? Services => _services;

    /// <summary>Rearmar en cada paso del zoom en vez de estirar lo dibujado (para medir).</summary>
    internal bool DisableZoomPreview { get; set; }

    private TimelineState State => Session!.Timeline;

    private TimelineViewport Viewport => _renderer!.Viewport;

    public void Attach(EditorServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        Session = services.Session;
        var brushes = new TimelineBrushes();
        _renderer = new TimelineRenderer(brushes, RowsCanvas, ClipsCanvas, OverlayCanvas, RulerCanvas, PlayheadLayer);
        _headers = new TrackHeaders(HeadersCanvas, brushes, (Style)Application.Current.Resources["ToolToggleButtonStyle"]);
        if (services.Collab is { } collab)
        {
            _peerLayer = new Collab.PeerLayer(CollabLayer, collab.Presence, services.Session, _renderer, DispatcherQueue);
            _headers.TrackOwnerToAsk = collab.TrackOwnerToAsk;
            _headers.AskTrackRequested += collab.AskTrack;
        }

        _headers.Toggled += OnTrackToggled;
        _headers.GainChanging += OnTrackGainChanging;
        _headers.GainCommitted += OnTrackGainCommitted;
        _headers.HeightChanging += OnTrackHeightChanging;
        _headers.HeightCommitted += _ => OnTrackGainCommitted("");
        _headers.CloseGapsRequested += trackId => Session?.CloseAllGaps([trackId]);
        _headers.SelectClipsRequested += trackId =>
        {
            if (Session?.Sequence.FindTrack(trackId) is { } track)
            {
                Session.Select(track.Clips.Select(c => c.Id));
            }
        };
        _headers.TrackSelected += OnTrackHeaderSelected;
        _headers.DeleteRequested += DeleteTrack;
        _headers.StepRequested += (trackId, up) => Session?.StepTrack(trackId, up);
        _headers.ReorderRequested += (trackId, index) => Session?.ReorderTrack(trackId, index);
        _headers.CanStep = (trackId, up) => Session is { } s && Rodaje.Core.Editing.TimelineEdits.CanStepTrack(s.Sequence, trackId, up);
        _headers.SubtitleTrackRequested += () => Session?.AddSubtitleTrack();
        _headers.SubtitleRoleRequested += (trackId, subtitles) => Session?.SetSubtitleRole(trackId, subtitles);
        if (services.RenderCache is { } cache)
        {
            cache.StripChanged += (_, _) => DispatcherQueue.RunLater(() => ShowCacheStrip(cache));
        }
        _headers.VoiceOverRequested += trackId => Voice.VoiceCommands.RecordVoiceOver(services, trackId);
        _headers.SubtitleFileRequested += trackId =>
        {
            if (trackId is null)
            {
                services.Shortcuts.Invoke(Subtitles.SubtitleFileCommands.ImportId);
            }
            else
            {
                Subtitles.SubtitleFileCommands.ExportTrack(services, trackId);
            }
        };
        _headers.DynamicsRequested += trackId => services.Session.ShowDynamics(new Rodaje.App.Services.Audio.DynamicsOwner(Rodaje.App.Services.Audio.DynamicsOwnerKind.Track, trackId));
        _headers.AudioPresetRequested += (trackId, preset) =>
        {
            if (Session is { } session)
            {
                session.Execute(Rodaje.App.Services.Audio.AudioPresetCommands.Apply(session.SequenceId, trackId, preset));
            }
        };

        services.Settings.Current.Timeline.ApplyTo(State);
        Viewport.PixelsPerSecond = State.PixelsPerSecond;

        RegisterActions(services);
        QuickToolsBar.Attach(services);
        Views.Shortcuts.MouseShortcutHost.Attach(this, MouseContext.Timeline, services);
        services.ShortcutRegistry.Changed += (_, _) => UpdateTooltips();
        Session.ProjectOpened += (_, _) => OnProjectOpened();
        Session.ProjectEdited += OnProjectEdited;
        Session.SelectionChanged += (_, _) => OnSelectionChanged();
        Session.TransportChanged += (_, _) => OnTransportChanged();
        State.PropertyChanged += OnStateChanged;
        Theme.ThemeResources.ThemeChanged += (_, _) => OnThemeChanged();

        LanesHost.SizeChanged += (_, _) => OnLanesResized();
        RulerCanvas.SizeChanged += (_, _) => ClipToBounds(RulerCanvas);
        HeadersViewport.SizeChanged += (_, _) => ClipToBounds(HeadersViewport);
        PlayheadLayer.SizeChanged += (_, _) => ClipToBounds(PlayheadLayer);

        foreach (ButtonBase button in ToolButtons().Select(b => (ButtonBase)b.Button)
            .Concat(ToggleButtons().Select(b => (ButtonBase)b.Button))
            .Concat(ActionButtons().Select(b => (ButtonBase)b.Button)))
        {
            KeepOffFocus(button);
        }

        KeepOffFocus(MoreActionsButton);
        UpdateToolbarOverflow(ActualWidth);

        UpdateToolbar();
        UpdateTooltips();
        SyncZoomSlider();
        RebuildLayout();
        Bindings.Update();

        if (TimelineBenchmark.RequestedReportPath is { } report)
        {
            UiTask.Run(TimelineBenchmark.RunAsync(this, report));
        }
    }

    /// <summary>
    /// Los botones de la barra y de las cabeceras no se quedan el foco: si lo tuvieran, Espacio los pulsaría y, al
    /// rearmar las cabeceras, el foco saltaría al menú Archivo.
    /// </summary>
    internal static void KeepOffFocus(Control control)
    {
        control.AllowFocusOnInteraction = false;
        control.IsTabStop = false;
    }

    /// <summary>El foco de teclado pasa a la línea de tiempo (sin marco visible), así Espacio y los atajos llegan a la ventana.</summary>
    internal void TakeKeyboardFocus(FocusState state = FocusState.Programmatic)
    {
        if (FocusState == FocusState.Unfocused)
        {
            Focus(state);
        }
    }

    /// <summary>
    /// Pone una franja dada y la deja fija hasta llamar con <c>null</c>, que vuelve a la del render en caché (la autoprueba
    /// la usa para ver los cuatro estados sin que un cálculo que termina entretanto la pise).
    /// </summary>
    internal void PinCacheStrip(IReadOnlyList<Services.RenderCache.CacheStripSpan>? spans, Rodaje.Core.Timing.Rational rate)
    {
        _cacheStripPinned = spans is not null;
        if (spans is not null)
        {
            SetCacheStrip(spans, rate);
        }
        else if (_services?.RenderCache is { } cache)
        {
            ShowCacheStrip(cache);
        }
    }

    /// <summary>Trozos de la franja a la vista, por estado.</summary>
    internal IReadOnlyDictionary<Services.RenderCache.CacheStripState, int> CacheStripCounts =>
        _renderer?.CacheStripCounts ?? new Dictionary<Services.RenderCache.CacheStripState, int>();

    /// <summary>La franja del render en caché, solo si es de la secuencia que se ve (no del visor de origen).</summary>
    private void ShowCacheStrip(Services.RenderCache.RenderCacheHost cache)
    {
        if (_cacheStripPinned)
        {
            return;
        }

        bool mine = Session is { IsSourceActive: false } session && cache.StripSequenceId == session.SequenceId;
        SetCacheStrip(mine ? cache.Strip : [], cache.StripRate);
    }

    private void SetCacheStrip(IReadOnlyList<Services.RenderCache.CacheStripSpan> spans, Rodaje.Core.Timing.Rational rate)
    {
        _renderer?.SetCacheStrip(spans, rate);
        Invalidate();
    }

    private bool _cacheStripPinned;

    /// <summary>Pide un dibujo para el próximo cuadro (varios pedidos en el mismo cuadro se juntan).</summary>
    internal void Invalidate(bool content = false)
    {
        if (_renderer is not null && State.ScrollX != Viewport.ScrollX)
        {
            State.ScrollX = Viewport.ScrollX;
        }

        if (content)
        {
            _renderer?.InvalidateContent();
        }

        if (!_renderQueued && _renderer is not null)
        {
            _renderQueued = true;
            CompositionTarget.Rendering += OnRendering;
        }
    }

    /// <summary>Dibuja ya, sin esperar al cuadro (lo usa la medida).</summary>
    internal void RenderNow()
    {
        if (_renderer is null || Session is null)
        {
            return;
        }

        foreach (string mediaId in _dirtyMedia)
        {
            _renderer.RefreshMedia(mediaId);
        }

        _dirtyMedia.Clear();

        UpdateScrollBars();
        _renderer.Render(Scene(), _overlay);
    }

    internal void ScrollTo(double scrollX, double? pixelsPerSecond = null, double? anchor = null)
    {
        if (pixelsPerSecond is { } pps)
        {
            BeginZoomPreview();
            Viewport.ZoomAround(anchor ?? (Viewport.Width / 2), pps);
            _syncingZoom = true;
            State.PixelsPerSecond = Viewport.PixelsPerSecond;
            _syncingZoom = false;
            SyncZoomSlider();
        }
        else
        {
            Viewport.ScrollX = scrollX;
        }

        Viewport.ClampScroll(Session!.Sequence.Duration);
        Invalidate();
    }

    private void OnRendering(object? sender, object e)
    {
        CompositionTarget.Rendering -= OnRendering;
        _renderQueued = false;
        RenderNow();
    }

    private TimelineScene Scene()
    {
        EditorSession session = Session!;
        _selection.Clear();
        _selection.UnionWith(session.SelectedClipIds);
        return new TimelineScene
        {
            Project = session.Project,
            Sequence = session.Sequence,
            MainTrack = session.MainTrack,
            Selection = _selection,
            Position = session.ProgramPosition,
            ShowEnvelopes = State.Tool == TimelineTool.Envelope,
            AutoCrossfade = State.AutoCrossfade,
            SelectedTransitionId = session.SelectedTransitionId,
            Visuals = _visuals,
        };
    }

    // Se guardó (o se canceló) Preferencias: el tamaño del texto de la línea de tiempo se aplica a lo ya dibujado, sin
    // esperar a que cambie el proyecto; las cabeceras se rearman solo si su firma cambió.
    private void OnThemeChanged()
    {
        if (Session is null || _renderer is null)
        {
            return;
        }

        _renderer.RefreshFonts();
        RebuildLayout();
    }

    private void RebuildLayout()
    {
        EditorSession session = Session!;
        TrackLayout layout = TrackLayout.Build(session.Sequence, session.MainTrack);
        _renderer!.Layout = layout;
        _headers!.Update(layout, State.MagneticMainTrack, HeadersCanvas.ActualWidth > 0 ? HeadersCanvas.ActualWidth : 172);
        _headers.RefreshGains(track => EnvelopeEdits.TrackGainDb(track, session.ProgramPosition), layout);
        _shownDuration = session.Sequence.Duration;
        int clips = session.Sequence.AllTracks.Sum(t => t.Clips.Count);
        SummaryText.Text = string.Create(CultureInfo.InvariantCulture, $"{clips} clip{(clips == 1 ? "" : "s")} · {Timecode.Format(session.Sequence.Duration)}");
        Invalidate(content: true);
    }

    private void OnProjectOpened()
    {
        AbortPointerGesture();
        _overlay.TimeRange = null;
        Viewport.ScrollX = 0;
        _renderer!.ScrollY = 0;
        _headers!.ScrollY = 0;
        RebuildLayout();
        RefreshContextBar();
        FitToSequence();
    }

    private void OnProjectEdited(object? sender, ProjectEditedEventArgs e)
    {
        if (e.Kind == EditKind.SequenceChanged)
        {
            OnProjectOpened();
            return;
        }

        if (e.Kind == EditKind.GestureCancelled)
        {
            AbortPointerGesture();
        }

        bool fit = ZoomFit.FitsAfterEdit(_shownDuration, Session!.Sequence.Duration);
        RebuildLayout();
        RefreshContextBar();
        if (fit)
        {
            FitToSequence();
        }
    }

    /// <summary>
    /// Toda la secuencia a la vista, sin animación (al abrir un proyecto o con su primer clip); si las pistas todavía no
    /// tienen ancho, al tenerlo. Una secuencia vacía deja el zoom como estaba.
    /// </summary>
    private void FitToSequence()
    {
        Time duration = Session!.Sequence.Duration;
        _fitPending = duration > Time.Zero && Viewport.Width <= 0;
        if (duration <= Time.Zero || _fitPending)
        {
            return;
        }

        StopZoomAnimation();
        ViewFrame frame = ZoomFit.Whole(duration, Viewport.Width);
        Viewport.PixelsPerSecond = frame.PixelsPerSecond;
        Viewport.ScrollX = frame.ScrollX;
        _syncingZoom = true;
        State.PixelsPerSecond = Viewport.PixelsPerSecond;
        _syncingZoom = false;
        SyncZoomSlider();
        _fitted = new ViewFrame(Viewport.PixelsPerSecond, Viewport.ScrollX);
        Invalidate();
    }

    private void OnSelectionChanged()
    {
        if (Session is { } session && (session.SelectedClipIds.Count > 0 || session.SelectedTransitionId is not null))
        {
            _headers?.Select(null);
        }

        Invalidate(content: true);
    }

    private void OnTrackHeaderSelected(string trackId)
    {
        TakeKeyboardFocus(FocusState.Pointer);
        Session?.ClearSelection();
        _headers?.Select(trackId);
    }

    private void DeleteTrack(string trackId)
    {
        if (Session is { } session)
        {
            UiTask.Run(session.DeleteTrackAsync(trackId));
        }
    }

    /// <summary>
    /// Supr con una cabecera seleccionada, la línea de tiempo con el foco y ningún clip ni transición: eliminar esa pista
    /// (no la principal). Con el foco en otro panel, Supr no borra una pista que se tocó hace rato.
    /// </summary>
    private bool CanDeleteSelectedTrack() =>
        FocusState != FocusState.Unfocused && Session is { } session && _headers?.SelectedTrackId is { } trackId
        && session.SelectedClipIds.Count == 0 && session.SelectedTransitionId is null
        && session.Sequence.FindTrack(trackId) is { Locked: false } track
        && !Rodaje.Core.Editing.TimelineEdits.IsMainTrack(session.Sequence, track);

    // Se anota el medio y se redibuja en el próximo cuadro, una vez por medio aunque lleguen muchas miniaturas: solo sus
    // clips armados, sin rearmar la ventana ni tocar los demás (ni sus ondas).
    private void OnVisualsChanged(object? sender, ClipVisualsChangedEventArgs e) =>
        DispatcherQueue.RunLater(() =>
        {
            _dirtyMedia.Add(e.MediaId);
            Invalidate();
        });

    private void OnTransportChanged()
    {
        if (_renderer is null || Session is null)
        {
            return;
        }

        Time position = Session.ProgramPosition;
        if (Session.IsPlaying && _mode == PointerMode.None)
        {
            double x = Viewport.TimeToX(position);
            if (x > Viewport.Width - 24 || x < 0)
            {
                Viewport.ScrollX += x - 48;
                Viewport.ClampScroll(Session.Sequence.Duration);
                Invalidate();
                return;
            }
        }

        _renderer.RenderPlayhead(position);
        RefreshMulticamPanel();
        ContextBar.Visibility = BreadcrumbPanel.Visibility == Visibility.Visible || SourcePanel.Visibility == Visibility.Visible || MulticamPanel.Visibility == Visibility.Visible
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        _services!.Settings.Current.Timeline.CopyFrom(State);
        switch (e.PropertyName)
        {
            case nameof(TimelineState.ScrollX):
                Viewport.ScrollX = State.ScrollX;
                Invalidate();
                break;
            case nameof(TimelineState.PixelsPerSecond):
                if (!_syncingZoom)
                {
                    BeginZoomPreview();
                    double anchor = _zoomAnchor ?? PlayheadAnchor();
                    Viewport.ZoomAround(anchor, State.PixelsPerSecond);
                    Viewport.ClampScroll(Session!.Sequence.Duration);
                    SyncZoomSlider();
                    Invalidate();
                }

                break;
            case nameof(TimelineState.Tool):
                UpdateToolbar();
                UpdateCursor(null);
                Invalidate(content: true);
                break;
            case nameof(TimelineState.MagneticMainTrack):
                UpdateToolbar();
                RebuildLayout();
                break;
            default:
                UpdateToolbar();
                Invalidate(content: true);
                break;
        }
    }

    /// <summary>
    /// Un paso de zoom continuo: mientras sigan llegando, lo dibujado se estira (un cambio de transformación) y 150 ms
    /// después del último se rearma nítido con el zoom final.
    /// </summary>
    private void BeginZoomPreview()
    {
        if (DisableZoomPreview || _renderer is null)
        {
            return;
        }

        _renderer.ZoomPreview = true;
        if (_zoomSettle is null)
        {
            _zoomSettle = DispatcherQueue.CreateTimer();
            _zoomSettle.Interval = TimeSpan.FromMilliseconds(150);
            _zoomSettle.IsRepeating = false;
            _zoomSettle.Tick += (_, _) =>
            {
                _renderer.ZoomPreview = false;
                SyncZoomSlider();
                Invalidate();
            };
        }

        _zoomSettle.Stop();
        _zoomSettle.Start();
    }

    /// <summary>Al hacer zoom con el teclado o la barra, queda quieto el cursor si se ve; si no, el centro.</summary>
    private double PlayheadAnchor()
    {
        double x = Viewport.TimeToX(Session!.Position);
        return x >= 0 && x <= Viewport.Width ? x : Viewport.Width / 2;
    }

    private void OnLanesResized()
    {
        ClipToBounds(LanesHost);
        Viewport.Width = LanesHost.ActualWidth;
        _renderer!.LanesHeight = LanesHost.ActualHeight;
        Viewport.ClampScroll(Session!.Sequence.Duration);
        // Ajustada sola y sin tocar después: al cambiar el ancho sigue mostrando toda la secuencia.
        if (_fitPending || _fitted == new ViewFrame(Viewport.PixelsPerSecond, Viewport.ScrollX))
        {
            FitToSequence();
        }

        Invalidate();
    }

    private static void ClipToBounds(FrameworkElement element) =>
        element.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, element.ActualWidth, element.ActualHeight) };

    private void UpdateScrollBars()
    {
        TimelineRenderer renderer = _renderer!;
        _syncingBars = true;
        double content = Viewport.ContentWidth(Session!.Sequence.Duration);
        HorizontalBar.Maximum = Math.Max(0, content - Viewport.Width);
        HorizontalBar.ViewportSize = Math.Max(1, Viewport.Width);
        HorizontalBar.LargeChange = Math.Max(1, Viewport.Width * 0.8);
        HorizontalBar.Value = Math.Min(Viewport.ScrollX, HorizontalBar.Maximum);

        double height = renderer.Layout?.TotalHeight ?? 0;
        double maxY = Math.Max(0, height - renderer.LanesHeight);
        if (renderer.ScrollY > maxY)
        {
            renderer.ScrollY = maxY;
            _headers!.ScrollY = maxY;
        }

        VerticalBar.Maximum = maxY;
        VerticalBar.ViewportSize = Math.Max(1, renderer.LanesHeight);
        VerticalBar.LargeChange = Math.Max(1, renderer.LanesHeight * 0.8);
        VerticalBar.Value = renderer.ScrollY;
        VerticalBar.Visibility = maxY > 0 ? Visibility.Visible : Visibility.Collapsed;
        _syncingBars = false;
    }

    private void OnHorizontalBarChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_syncingBars && _renderer is not null)
        {
            Viewport.ScrollX = e.NewValue;
            Invalidate();
        }
    }

    private void OnVerticalBarChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_syncingBars && _renderer is not null)
        {
            SetScrollY(e.NewValue);
        }
    }

    private void SetScrollY(double value)
    {
        TimelineRenderer renderer = _renderer!;
        double max = Math.Max(0, (renderer.Layout?.TotalHeight ?? 0) - renderer.LanesHeight);
        renderer.ScrollY = Math.Clamp(value, 0, max);
        _headers!.ScrollY = renderer.ScrollY;
        Invalidate();
    }

    private void SyncZoomSlider()
    {
        if (_renderer?.ZoomPreview == true)
        {
            // Mover el deslizador en cada paso del zoom cuesta un pase de diseño de la barra; se pone al terminar.
            return;
        }

        double range = Math.Log(TimelineState.MaxPixelsPerSecond / TimelineState.MinPixelsPerSecond);
        _syncingZoom = true;
        ZoomSlider.Value = Math.Round(1000 * Math.Log(State.PixelsPerSecond / TimelineState.MinPixelsPerSecond) / range);
        _syncingZoom = false;
    }

    private void OnZoomSliderChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_syncingZoom || Session is null)
        {
            return;
        }

        double range = Math.Log(TimelineState.MaxPixelsPerSecond / TimelineState.MinPixelsPerSecond);
        State.PixelsPerSecond = TimelineState.MinPixelsPerSecond * Math.Exp(e.NewValue / 1000 * range);
    }

    private void RegisterActions(EditorServices services)
    {
        // Todas las acciones de la línea de tiempo (también las de compuestos, tres puntos y organización) vienen del catálogo.
        services.ShortcutRegistry.RegisterRange(TimelineShortcuts.Catalog);
        _headers!.KeyText = services.ShortcutRegistry.GetKeyText;

        ShortcutRouter router = services.Shortcuts;
        router.Bind(TimelineActionIds.AutoCrossfade, () => State.AutoCrossfade = !State.AutoCrossfade);
        router.Bind(TimelineActionIds.LockEnvelopes, () => State.LockEnvelopes = !State.LockEnvelopes);
        router.Bind(TimelineActionIds.IgnoreGroups, () => State.IgnoreGroups = !State.IgnoreGroups);
        router.Bind(ActionIds.AddMarker, AddMarker);
        router.Bind(ActionIds.AddRegion, AddRegion);
        router.Bind(ActionIds.ZoomToFit, ZoomToFit);
        router.Bind(ActionIds.ZoomToSelection, ZoomToSelection, () => Session is not null && SelectionSpan() is not null);
        router.Bind(ActionIds.Delete, () => DeleteTrack(_headers!.SelectedTrackId!), CanDeleteSelectedTrack);
        router.Bind(TimelineShortcuts.MuteTrack, () => ToggleSelectedTrack(TrackToggle.Muted), () => SelectedTrack() is not null);
        router.Bind(TimelineShortcuts.SoloTrack, () => ToggleSelectedTrack(TrackToggle.Solo), () => SelectedTrack() is { Kind: TrackKind.Audio });
        router.Bind(TimelineShortcuts.LockTrack, () => ToggleSelectedTrack(TrackToggle.Locked), () => SelectedTrack() is not null);
        router.Bind(TimelineShortcuts.FadeInToCursor, () => Session!.FadeToPlayhead(FadeHandle.In), () => Session?.SelectedClipIds.Count > 0);
        router.Bind(TimelineShortcuts.FadeOutFromCursor, () => Session!.FadeToPlayhead(FadeHandle.Out), () => Session?.SelectedClipIds.Count > 0);
        RegisterCompoundActions(services);
        RegisterProActions(services);
        RegisterThreePointActions(services);
    }

    private void AddMarker()
    {
        EditorSession session = Session!;
        string name = TimelinePlanning.NextName("Marcador", session.Sequence.Markers.Select(m => m.Name));
        session.Execute(Edits.AddMarker(session.SequenceId, session.EditPosition, name));
    }

    private void AddRegion()
    {
        EditorSession session = Session!;
        (Time start, Time end) = TimelinePlanning.RegionSpan(session.Sequence, session.SelectedClipIds, _overlay.TimeRange, session.MainTrack, session.EditPosition,
            (session.SequenceIn, session.SequenceOut));
        string name = TimelinePlanning.NextName("Región", session.Sequence.Regions.Select(r => r.Name));
        if (session.Execute(Edits.AddRegion(session.SequenceId, start, end, name)))
        {
            _overlay.TimeRange = null;
            Invalidate();
        }
    }

    /// <summary>«Ajustar a la secuencia»: toda la secuencia visible, con una animación corta.</summary>
    private void ZoomToFit() => AnimateZoom(ZoomFit.Whole(Session!.Sequence.Duration, Viewport.Width));

    /// <summary>«Zoom a la selección»: los clips seleccionados (o el tramo marcado) llenan la vista.</summary>
    private void ZoomToSelection()
    {
        if (SelectionSpan() is { } span)
        {
            AnimateZoom(ZoomFit.Span(span.Start, span.End, Viewport.Width));
        }
    }

    private (Time Start, Time End)? SelectionSpan()
    {
        EditorSession session = Session!;
        return ZoomFit.SelectionSpan(session.Sequence, session.SelectedClipIds, _overlay.TimeRange);
    }

    /// <summary>
    /// Lleva la vista al encuadre en <see cref="ZoomAnimation.Duration"/>, un paso por cuadro; lo dibujado se estira
    /// mientras dura (como el zoom con la rueda) y se rearma nítido al terminar.
    /// </summary>
    private void AnimateZoom(ViewFrame target)
    {
        if (_renderer is null || Viewport.Width <= 0)
        {
            return;
        }

        _zoomFrom = new ViewFrame(Viewport.PixelsPerSecond, Viewport.ScrollX);
        _zoomTo = target;
        _zoomLast = _zoomFrom;
        _zoomAnimationStart = Stopwatch.GetTimestamp();
        if (!_zoomAnimating)
        {
            _zoomAnimating = true;
            CompositionTarget.Rendering += OnZoomAnimationFrame;
        }
    }

    private void OnZoomAnimationFrame(object? sender, object e)
    {
        // Si algo movió la vista desde el último paso (rueda, barra, el cursor al reproducir), la animación cede.
        if (Session is null || Viewport.PixelsPerSecond != _zoomLast.PixelsPerSecond || Viewport.ScrollX != _zoomLast.ScrollX)
        {
            StopZoomAnimation();
            return;
        }

        double progress = Stopwatch.GetElapsedTime(_zoomAnimationStart) / ZoomAnimation.Duration;
        ViewFrame frame = ZoomAnimation.At(_zoomFrom, _zoomTo, Viewport.Width, progress);
        BeginZoomPreview();
        Viewport.PixelsPerSecond = frame.PixelsPerSecond;
        Viewport.ScrollX = frame.ScrollX;
        Viewport.ClampScroll(Session.Sequence.Duration);
        _syncingZoom = true;
        State.PixelsPerSecond = Viewport.PixelsPerSecond;
        _syncingZoom = false;
        _zoomLast = new ViewFrame(Viewport.PixelsPerSecond, Viewport.ScrollX);
        Invalidate();
        if (progress >= 1)
        {
            StopZoomAnimation();
            SyncZoomSlider();
        }
    }

    /// <summary>Una animación de zoom a medias no sigue enganchada a <see cref="CompositionTarget.Rendering"/> con la vista fuera.</summary>
    private void OnUnloaded(object sender, RoutedEventArgs e) => StopZoomAnimation();

    private void StopZoomAnimation()
    {
        if (_zoomAnimating)
        {
            _zoomAnimating = false;
            CompositionTarget.Rendering -= OnZoomAnimationFrame;
        }
    }

    private void OnTrackToggled(string trackId, TrackToggle toggle)
    {
        EditorSession session = Session!;
        if (session.Sequence.FindTrack(trackId) is not { } track)
        {
            return;
        }

        session.Execute(toggle switch
        {
            TrackToggle.Hidden => Edits.SetTrackState(session.SequenceId, trackId, hidden: !track.Hidden),
            TrackToggle.Muted => Edits.SetTrackState(session.SequenceId, trackId, muted: !track.Muted),
            TrackToggle.Solo => Edits.SetTrackMix(session.SequenceId, trackId, solo: !track.Solo),
            TrackToggle.SoloExclusive => Edits.SoloExclusive(session.SequenceId, trackId),
            _ => Edits.SetTrackState(session.SequenceId, trackId, locked: !track.Locked),
        });

        // Si el comando no se pudo (por ejemplo, ocultar una pista bloqueada), el botón vuelve a su estado.
        RebuildLayout();
        TakeKeyboardFocus();
    }

    /// <summary>La pista cuya cabecera está elegida (clic en ella), si sigue en la secuencia.</summary>
    private Track? SelectedTrack() =>
        Session is { } session && _headers?.SelectedTrackId is { } trackId ? session.Sequence.FindTrack(trackId) : null;

    /// <summary>
    /// Desde el teclado, sobre la pista elegida: silenciar (en una de video, ocultar), solo o bloquear, igual que los
    /// botones de su cabecera.
    /// </summary>
    private void ToggleSelectedTrack(TrackToggle toggle)
    {
        if (SelectedTrack() is not { } track)
        {
            return;
        }

        OnTrackToggled(track.Id, toggle == TrackToggle.Muted && track.Kind == TrackKind.Video ? TrackToggle.Hidden : toggle);
    }

    private void OnTrackGainChanging(string trackId, double gainDb)
    {
        EditorSession session = Session!;
        if (!session.IsInGesture)
        {
            session.BeginGesture("Volumen de la pista");
        }

        session.TryExecute(EnvelopeEdits.SetTrackGain(session.SequenceId, trackId, gainDb, session.EditPosition));
    }

    private void OnTrackGainCommitted(string trackId)
    {
        if (Session!.IsInGesture)
        {
            Session.EndGesture();
        }

        TakeKeyboardFocus();
    }

    private (ToggleButton Button, string ActionId)[] ToolButtons() =>
    [
        (NormalToolButton, ActionIds.NormalTool),
        (EnvelopeToolButton, ActionIds.EnvelopeTool),
        (SelectionToolButton, ActionIds.SelectionTool),
        (ZoomToolButton, ActionIds.ZoomTool),
        (RollToolButton, ActionIds.RollTool),
        (SlideToolButton, ActionIds.SlideTool),
        (BladeToolButton, ActionIds.BladeTool),
        (RippleToolButton, ActionIds.RippleTool),
        (SlipToolButton, ActionIds.SlipTool),
        (RangeToolButton, ActionIds.RangeTool),
    ];

    private (ToggleButton Button, string ActionId)[] ToggleButtons() =>
    [
        (SnappingButton, ActionIds.ToggleSnapping),
        (CrossfadeButton, TimelineActionIds.AutoCrossfade),
        (LockEnvelopesButton, TimelineActionIds.LockEnvelopes),
        (IgnoreGroupsButton, TimelineActionIds.IgnoreGroups),
    ];

    private (Button Button, string ActionId)[] ActionButtons() =>
    [
        (SplitButton, ActionIds.Split),
        (TrimStartButton, ActionIds.TrimStart),
        (TrimEndButton, ActionIds.TrimEnd),
        (DeleteButton, ActionIds.Delete),
        (MarkerButton, ActionIds.AddMarker),
        (RegionButton, ActionIds.AddRegion),
        (UndoButton, ActionIds.Undo),
        (RedoButton, ActionIds.Redo),
        (ZoomOutButton, ActionIds.ZoomOut),
        (ZoomInButton, ActionIds.ZoomIn),
        (ZoomFitButton, ActionIds.ZoomToFit),
        (ZoomSelectionButton, ActionIds.ZoomToSelection),
    ];

    private (MenuFlyoutItem Item, string ActionId)[] FlyoutItems() =>
    [
        (AddMarkerMenuItem, ActionIds.AddMarker),
        (AddRegionMenuItem, ActionIds.AddRegion),
        (CrossfadeMenuItem, TimelineActionIds.AutoCrossfade),
        (LockEnvelopesMenuItem, TimelineActionIds.LockEnvelopes),
        (IgnoreGroupsMenuItem, TimelineActionIds.IgnoreGroups),
    ];

    private void OnToolClick(object sender, RoutedEventArgs e) => InvokeFor(sender, ToolButtons());

    private void OnToggleClick(object sender, RoutedEventArgs e) => InvokeFor(sender, ToggleButtons());

    private void OnActionClick(object sender, RoutedEventArgs e) => InvokeFor(sender, ActionButtons());

    private void OnFlyoutClick(object sender, RoutedEventArgs e) => InvokeFor(sender, FlyoutItems());

    private void InvokeFor<T>(object sender, (T Button, string ActionId)[] map)
        where T : class
    {
        foreach ((T button, string actionId) in map)
        {
            if (ReferenceEquals(button, sender))
            {
                _services!.Shortcuts.Invoke(actionId);
                break;
            }
        }

        UpdateToolbar();
        TakeKeyboardFocus();
    }

    private void OnSettingsMenuClick(object sender, RoutedEventArgs e)
    {
        if (Session is null || sender is not RadioMenuFlyoutItem { Tag: string value } item)
        {
            return;
        }

        int index = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        if (item.GroupName == "RippleSettingsMenu")
        {
            State.RippleMode = (RippleMode)index;
        }
        else
        {
            State.GapBehavior = (TimelineGapBehavior)index;
        }

        UpdateToolbar();
    }

    private void OnRippleModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Session is not null && RippleModeBox.SelectedIndex >= 0)
        {
            State.RippleMode = (RippleMode)RippleModeBox.SelectedIndex;
        }
    }

    private void OnGapBehaviorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Session is not null && GapBehaviorBox.SelectedIndex >= 0)
        {
            State.GapBehavior = (TimelineGapBehavior)GapBehaviorBox.SelectedIndex;
        }
    }

    private void UpdateToolbar()
    {
        if (Session is null)
        {
            return;
        }

        TimelineState state = State;
        NormalToolButton.IsChecked = state.Tool == TimelineTool.Normal;
        EnvelopeToolButton.IsChecked = state.Tool == TimelineTool.Envelope;
        SelectionToolButton.IsChecked = state.Tool == TimelineTool.Selection;
        ZoomToolButton.IsChecked = state.Tool == TimelineTool.Zoom;
        RollToolButton.IsChecked = state.Tool == TimelineTool.Roll;
        SlideToolButton.IsChecked = state.Tool == TimelineTool.Slide;
        BladeToolButton.IsChecked = state.Tool == TimelineTool.Blade;
        RippleToolButton.IsChecked = state.Tool == TimelineTool.Ripple;
        SlipToolButton.IsChecked = state.Tool == TimelineTool.Slip;
        RangeToolButton.IsChecked = state.Tool == TimelineTool.Range;
        SnappingButton.IsChecked = state.Snapping;
        CrossfadeButton.IsChecked = state.AutoCrossfade;
        LockEnvelopesButton.IsChecked = state.LockEnvelopes;
        IgnoreGroupsButton.IsChecked = state.IgnoreGroups;
        CrossfadeMenuItem.IsChecked = state.AutoCrossfade;
        LockEnvelopesMenuItem.IsChecked = state.LockEnvelopes;
        IgnoreGroupsMenuItem.IsChecked = state.IgnoreGroups;
        GapBehaviorBox.SelectedIndex = Math.Clamp((int)state.GapBehavior, 0, 2);
        RippleModeBox.SelectedIndex = Math.Clamp((int)state.RippleMode, 0, 2);
        RadioMenuFlyoutItem[] gapItems = [GapSettingsMenu0, GapSettingsMenu1, GapSettingsMenu2];
        RadioMenuFlyoutItem[] rippleItems = [RippleSettingsMenu0, RippleSettingsMenu1, RippleSettingsMenu2];
        for (int i = 0; i < gapItems.Length; i++)
        {
            gapItems[i].IsChecked = i == (int)state.GapBehavior;
            rippleItems[i].IsChecked = i == (int)state.RippleMode;
        }

        // La barra usa nombres cortos y la ayuda conserva el nombre completo del menú.
        ToolTipService.SetToolTip(GapBehaviorBox, $"{gapItems[GapBehaviorBox.SelectedIndex].Text}. Qué hacen Supr, el recorte y el arrastre si queda un hueco");
        ToolTipService.SetToolTip(RippleModeBox, $"{rippleItems[RippleModeBox.SelectedIndex].Text}. Qué pistas, marcadores y regiones se desplazan cuando el modo activo usa ripple");
    }

    private void UpdateTooltips()
    {
        ShortcutRegistry registry = _services!.ShortcutRegistry;
        foreach ((ToggleButton button, string id) in ToolButtons().Concat(ToggleButtons()))
        {
            SetActionHint(button, registry, id);
        }

        foreach ((Button button, string id) in ActionButtons())
        {
            SetActionHint(button, registry, id);
        }

        foreach ((MenuFlyoutItem item, string id) in FlyoutItems())
        {
            item.Text = registry.Find(id)?.Label ?? id;
        }

        ToolTipService.SetToolTip(ZoomSlider, "Zoom (Ctrl+rueda sobre las pistas)");
    }

    private void OnTimelineViewSizeChanged(object sender, SizeChangedEventArgs e) => UpdateToolbarOverflow(e.NewSize.Width);

    internal void UpdateToolbarOverflow(double availableWidth)
    {
        Logic.ToolbarLayoutState layout = Logic.TimelineToolbarOverflow.Calculate(availableWidth);

        MarkerButton.Visibility = layout.ShowDirectMarkers ? Visibility.Visible : Visibility.Collapsed;
        RegionButton.Visibility = layout.ShowDirectMarkers ? Visibility.Visible : Visibility.Collapsed;
        MarkersSeparator.Visibility = layout.ShowDirectMarkers ? Visibility.Visible : Visibility.Collapsed;
        MoreActionsButton.Visibility = layout.ShowMoreButton ? Visibility.Visible : Visibility.Collapsed;

        GapBehaviorBox.Visibility = RippleModeBox.Visibility = layout.ShowDirectSettings ? Visibility.Visible : Visibility.Collapsed;
        GapSettingsMenu.Visibility = RippleSettingsMenu.Visibility = layout.ShowDirectSettings ? Visibility.Collapsed : Visibility.Visible;
        // A media pantalla, el zoom necesita su propia fila para no pisar las herramientas.
        Grid.SetRow(ZoomControls, layout.ShowDirectSettings ? 0 : 1);
        Grid.SetColumn(ZoomControls, layout.ShowDirectSettings ? 1 : 0);
        ZoomControls.HorizontalAlignment = HorizontalAlignment.Right;
        GapBehaviorBox.Width = layout.GapBoxWidth;
        RippleModeBox.Width = layout.RippleBoxWidth;

        CrossfadeButton.Visibility = layout.ShowDirectSecondaryToggles ? Visibility.Visible : Visibility.Collapsed;
        LockEnvelopesButton.Visibility = layout.ShowDirectSecondaryToggles ? Visibility.Visible : Visibility.Collapsed;
        IgnoreGroupsButton.Visibility = layout.ShowDirectSecondaryToggles ? Visibility.Visible : Visibility.Collapsed;

        MoreFlyoutSeparator.Visibility = layout.ShowFlyoutSecondaryToggles ? Visibility.Visible : Visibility.Collapsed;
        CrossfadeMenuItem.Visibility = layout.ShowFlyoutSecondaryToggles ? Visibility.Visible : Visibility.Collapsed;
        LockEnvelopesMenuItem.Visibility = layout.ShowFlyoutSecondaryToggles ? Visibility.Visible : Visibility.Collapsed;
        IgnoreGroupsMenuItem.Visibility = layout.ShowFlyoutSecondaryToggles ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void SetActionHint(FrameworkElement button, ShortcutRegistry registry, string actionId)
    {
        string label = registry.Find(actionId)?.Label ?? actionId;
        string key = registry.GetKeyText(actionId);
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetAcceleratorKey(button, key);
        ToolTipService.SetToolTip(button, key.Length == 0 ? label : $"{label} ({key})");
    }
}

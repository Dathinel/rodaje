using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Rodaje.App.Diagnostics;
using Rodaje.App.Services;
using Rodaje.App.Services.Crashes;
using Rodaje.App.Services.LongActions;
using Rodaje.App.Services.Autosave;
using Rodaje.App.Services.Media;
using Rodaje.App.Services.Modules;
using Rodaje.App.Services.Packages;
using Rodaje.App.Services.Settings;
using Rodaje.App.Services.Shortcuts;
using Rodaje.App.Services.Titles;
using Rodaje.App.Views.Export;
using Rodaje.App.Views.Inspector;
using Rodaje.App.Views.Player;
using Rodaje.App.Views.Plugins;
using Rodaje.App.Views.Preferences;
using Rodaje.App.Views.Shortcuts;
using Rodaje.Core.Timing;
using Rodaje.Engine.Timeline;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage;

namespace Rodaje.App.Shell;

/// <summary>
/// La ventana: crea los servicios, une las vistas, lleva el estado del reproductor a la sesión con un temporizador,
/// maneja los atajos de toda la ventana, las páginas modales, los avisos, soltar archivos y el cierre con cambios sin
/// guardar.
/// </summary>
// CA1001: el motor es de Program (using); la ventana lo detiene en Closed para leer las cifras finales.
#pragma warning disable CA1001
internal sealed partial class MainWindow : Window, IShellHost
#pragma warning restore CA1001
{
    private readonly AppOptions _options;
    private readonly PlayerEngine _engine;
    private readonly SettingsStore _settings;
    private readonly ShortcutStore _shortcutStore;
    private readonly ShortcutRouter _router;
    private readonly KeyboardShortcutHost _keyboard;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _transportTimer;
    private readonly DispatcherQueueTimer _notificationTimer;
    private readonly DispatcherQueueTimer _settingsTimer;
    private readonly nint _hwnd;
    private readonly EditorServices _services;
    private readonly ClipVisuals _visuals;
    private readonly List<IDisposable> _bindings = [];
    private readonly InstanceRegistry _instance = InstanceRegistry.Register(InstanceRegistry.DefaultDirectory);
    private ShortcutsView? _shortcutsView;
    private NotificationAction? _notificationAction;
    private NotificationAction? _notificationSecondaryAction;
    private readonly LongActionService _longActions;
    private readonly ShellDialogs _dialogs;

    // La barra de avisos muestra el avance de una acción larga hasta que llega un aviso; al cerrarse ese aviso vuelve al avance.
    private bool _showingProgress;
    private readonly DispatcherTimer _revealTimer = new();
    private readonly Views.Shared.OperationProgressView _progressView = new() { Width = 360, ShowMessage = false, ShowCancel = false };
    private string? _dismissedAction;
    private readonly HashSet<string> _shownActions = [];
    private PluginsView? _pluginsView;
    private ExportView? _exportView;
    private readonly ExportJobList _exports;
    private readonly Services.RenderCache.RenderCacheHost _renderCache;
    private readonly ModuleManager _modules;
    private readonly AutosaveService? _autosave;
    private IDisposable? _pageShortcuts;
    private bool _activatedOnce;
    private bool _allowClose;
    private bool _closing;
    private bool _closed;
    private bool _playerFullScreen;
    private (GridLength Library, GridLength Inspector, GridLength Timeline) _layoutBeforeFullScreen;

    internal MainWindow(AppOptions options, PlayerEngine engine, IMediaProber prober, SettingsStore settings, string? settingsWarning)
    {
        _options = options;
        _engine = engine;
        _settings = settings;
        ProjectPaths.Mappings = settings.Current.PathMappings;
        Program.Metrics.Milestone("ventana_inicio");
        InitializeComponent();
        NotificationProgress.Children.Add(_progressView);
        _revealTimer.Tick += (_, _) => ShowLongActions();
        Program.Metrics.Milestone("ventana_xaml");
        Theme.ThemeResources.ApplyRequestedTheme(Root);
        Theme.ThemeResources.ThemeChanged += (_, _) =>
        {
            Theme.ThemeResources.ApplyRequestedTheme(Root);
            RefreshNotificationColors();
        };
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        engine.WindowHandle = _hwnd;
        SetUpTitleBar();
        RestoreLayout();
        StartupSplash.PlaceOver(AppWindow, _hwnd);

        // Las teclas de signos se muestran como están impresas en el teclado de la persona (español: «'» y no «[»).
        KeyNames.DisplayLayout = SystemKeyboardLayout.Instance;
        var registry = new ShortcutRegistry();
        registry.RegisterRange(EditorShortcuts.Catalog);
        registry.Preset = settings.Current.ShortcutPreset;
        _shortcutStore = new ShortcutStore(ShortcutStore.DefaultPath) { ReadOnly = options.CliRun is not null };
        string? shortcutsWarning = _shortcutStore.Load(registry);
        _router = new ShortcutRouter(registry);
        Program.Metrics.Milestone("atajos");

        EditorSession? session = null;
        var dialogs = new ShellDialogs(this, _hwnd, settings, () => session?.FilePath);
        _dialogs = dialogs;
        session = new EditorSession(engine, prober, dialogs,
            newProjectTracks: settings.Current.NewProjectTracks, newProjectFormat: settings.Current.NewProjectFormat)
        {
            LinkedAudioTracks = settings.Current.LinkedAudioTracks,
            NextFrame = OnNextFrame,
        };
        _visuals = new ClipVisuals(id => session.Project.FindMedia(id)?.Path, new FfmpegVisualsSources(),
            new ClipVisualsOptions { CacheDirectory = ClipVisualsOptions.DefaultCacheDirectory }, SynchronizationContext.Current);
        _visuals.CloudOnlyFound += (_, path) => session.Notify(NotificationSeverity.Informational, "Medio en la nube",
            $"«{Path.GetFileName(path)}» está solo en la nube: no se descarga para las miniaturas; se descarga al reproducir.");
        Program.Metrics.Milestone("sesion");
        var packages = new PackageService(PackageService.DefaultLocations(), PackageService.LoadBundledCatalog(), instances: _instance);
        IEffectContent? content = EffectContentFactory.CreateOrNull(packages);
        Program.Metrics.Milestone("paquetes");
        var preview = new PreviewYield(engine, engine.SetPreviewQuality, () => settings.Current);
        // En la autoprueba y las medidas no se calcula nada de fondo: la franja y la cobertura sí se ven.
        _renderCache = new Services.RenderCache.RenderCacheHost(engine,
            options.IsAutomated ? Services.RenderCache.RenderCacheMode.Off : settings.Current.RenderCacheMode,
            settings.Current.RenderCacheFolder, settings.Current.RenderCacheCapGb, content,
            () => TitleFontFiles.Find(packages.Installed), engine.IsFontMissing)
        {
            ProjectDirectory = () => session?.FilePath is { } file ? Path.GetDirectoryName(file) : null,
        };
        engine.PlanChanged += _renderCache.OnPlan;
        engine.SourceFailed += _renderCache.OnSourceFailed;
        _exports = new ExportJobList(new AppExportRunner(content, preview, () => TitleFontFiles.Find(packages.Installed),
            configure: _renderCache.WithRenderCache), SynchronizationContext.Current)
        {
            Concurrency = new ExportConcurrency(Environment.ProcessorCount, () => engine.DedicatedVideoMemory)
            {
                Profile = () => Rodaje.Media.Gpu.GpuProfileReader.Current,
            },
            Store = options.IsAutomated ? null : new ExportQueueStore(ExportQueueStore.DefaultPath),
        };
        _modules = new ModuleManager(new ModuleManagerOptions
        {
            Roots = ModuleCatalog.DefaultRoots(),
            DedicatedVideoMemory = () => engine.DedicatedVideoMemory,
            Ai = AiProfile.ForThisMachine(() => settings.Current.AiQuality),
            ClientOptions = new() { AppVersion = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "0.0.0" },
        }, new ModulePreviewYield(preview), SynchronizationContext.Current);
        _modules.Failed += (_, f) => session.Notify(NotificationSeverity.Error, f.Title, f.Message);
        packages.CloseModule = _modules.CloseModuleAsync;
        packages.Changed += (_, _) => UiTask.Run(Task.Run(_modules.Refresh));
        Program.Metrics.Milestone("modulos");
        _longActions = new LongActionService(session);
        session.ProgressHost = _longActions;
        _longActions.Changed += (_, _) => _dispatcher.RunLater(ShowLongActions);
        _longActions.Changed += (_, _) => _dispatcher.RunLater(() => UpdateJobsButton(JobsPanel.ActiveCount));
        // «Quitar fondo» sigue al clip: si una edición deja a la vista origen sin recortar, calcula ese tramo de fondo.
        _ = new Views.Vision.MatteFollower(session, gap => Views.Vision.VisionTools.ExtendMatteAsync(_modules, gap),
            matte => (content as Services.Effects.EffectContent)?.RefreshMatte(matte));
        _services = new EditorServices(session, _router, settings, engine, this)
        {
            Visuals = _visuals, Packages = packages, Content = content, Exports = _exports,
            Modules = _modules, Proposals = new ModuleProposals(session), LongActions = _longActions,
            AutoProxies = CreateAutoProxies(session),
            WatchedFolders = new WatchedFolderInbox(session, () => settings.Current),
            RenderCache = _renderCache,
            Collab = new Services.Collab.CollabHost(Services.AppDataPaths.Root, post => _dispatcher.RunLater(post), red: () => Services.Collab.CollabNetwork.ForSettings(settings.Current))
            {
                Confirm = (title, message, confirm) => dialogs.ConfirmAsync(title, message, confirm),
                ExportQueue = _exports,
                // Con otro diálogo abierto la pregunta espera su turno (como la de los originales): antes se daba por
                // rechazada sin que quien hospeda llegara a verla. Cinco minutos de tope: el invitado espera diez.
                ApproveExport = ask => Services.Collab.DialogTurn.WhenFree(
                    () => DialogGate.IsOpen,
                    () => dialogs.ConfirmAsync(
                        "Exportar en el anfitrión",
                        $"{ask.Alias} pide exportar el proyecto de la sala en este equipo:\n\n{ask.Detail}\n\n"
                            + "El archivo se guarda en la carpeta de exportaciones de la sala, en este equipo.",
                        "Exportar aquí",
                        // Si quien pidió cancela (o la sala termina) con la pregunta en pantalla, se retira sola.
                        ask.Withdrawn),
                    TimeSpan.FromMilliseconds(400), TimeSpan.FromMinutes(5), ask.Withdrawn),
                ApproveOriginal = (ask, cancellationToken) => Views.Collab.OriginalApproval.AskAsync(Root.XamlRoot, ask, cancellationToken),
                OriginalCap = () => settings.Current.CollabOriginalCapBytes,
            },
        };
        engine.SetContent(content);
        IReadOnlyList<string> fonts = TitleFontFiles.Find(packages.Installed);
        engine.SetTitleFonts(fonts);
        packages.Changed += (_, _) =>
        {
            if (_closed)
            {
                return;
            }

            IReadOnlyList<string> now = TitleFontFiles.Find(packages.Installed);
            if (!now.SequenceEqual(fonts, StringComparer.OrdinalIgnoreCase))
            {
                fonts = now;
                engine.SetTitleFonts(now);
            }
        };
        Program.Metrics.Milestone("fuentes");
        Views.Export.ExportPresetLibrary.Packages = PackageExportPresets.Load(packages.Installed);
        Services.Inspector.EffectCatalog.EnabledFeatures = Services.Inspector.EffectCatalog.FeaturesFrom(packages.Installed);
        packages.Changed += (_, _) =>
        {
            Views.Export.ExportPresetLibrary.Packages = PackageExportPresets.Load(packages.Installed);
            Services.Inspector.EffectCatalog.EnabledFeatures = Services.Inspector.EffectCatalog.FeaturesFrom(packages.Installed);
        };
        MissingContent.Attach(session, packages);
        Views.Relink.RelinkDialog.Attach(_services, _hwnd);
        _bindings.Add(EditorShortcuts.Bind(_router, session));
        _bindings.Add(_router.Bind(ActionIds.Export, () => ShowPage(ShellPage.Export)));
        _bindings.Add(Views.Export.StillExportCommand.Bind(_router, _services, _hwnd));
        _bindings.Add(_router.Bind(ActionIds.ShowShortcuts, () => ShowPage(ShellPage.Shortcuts)));
        _bindings.Add(_router.Bind(ActionIds.GoToTime, () => UiTask.Run(GoToTimeAsync())));
        _bindings.Add(_router.Bind(ActionIds.ShowPreferences, ShowPreferences));
        _bindings.Add(_router.Bind(ShellShortcuts.FindAction, () => UiTask.Run(FindActionAsync())));
        for (int i = 0; i < PreferenceSections.All.Count; ++i)
        {
            int index = i;
            _bindings.Add(_router.Bind(PreferenceSections.All[i].Id, () => UiTask.Run(ShowPreferencesAsync(index))));
        }
        _bindings.Add(_router.Bind(ActionIds.ShowPlugins, () => ShowPage(ShellPage.Plugins)));
        _bindings.Add(_router.Bind(ActionIds.ShowMixer, ToggleMixer));
        _bindings.Add(_router.Bind(ActionIds.ShowHistory, () => ShowGlobalPanel(Views.Inspector.InspectorView.Tab.History)));
        _bindings.Add(_router.Bind(TimelineShortcuts.RenderCache, RequestRenderCache));
        _bindings.Add(Views.Analysis.AnalysisCommands.Bind(_router, _services));
        _bindings.Add(Views.Timeline.TransitionCommands.Bind(_router, _services));
        _bindings.Add(Views.Voice.VoiceCommands.Bind(_router, _services));
        _bindings.Add(Views.Subtitles.SubtitleCommands.Bind(_router, _services));
        _bindings.Add(Views.Subtitles.SubtitleFileCommands.Bind(_router, _services));
        _bindings.Add(Views.Interchange.InterchangeCommands.Bind(_router, _services));
        _bindings.Add(Views.Translate.TranslateCommands.Bind(_router, _services));
        _bindings.Add(Views.Raw.RawCommands.Bind(_router, _services));
        _bindings.Add(Views.Vision.VisionCommands.Bind(_router, _services));
        _keyboard = new KeyboardShortcutHost(Root, _router, InterceptKey);

        _services.Collab?.BindSession(session);
        TitleBar.Attach(_services);
        TitleBar.InspectorTabRequested += (_, tab) => Inspector.Show(tab);
        _bindings.Add(_router.Bind(ShellShortcuts.MarkersPanel, () => Library.ShowMarkers()));
        _bindings.Add(_router.Bind(ShellShortcuts.TranscriptPanel, Library.ShowTranscript));
        TitleBar.ExitRequested += (_, _) => RequestClose();
        TitleBar.CollabJoinRequested += (_, _) => Services.Crashes.UiTask.Run(Views.Collab.JoinDialog.ShowAsync(_services, _hwnd));
        TitleBar.RecentProjectMissing += (_, path) =>
        {
            settings.Current.RecentProjects.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            TitleBar.RefreshRecentProjects(settings.Current);
        };
        TitleBar.RefreshRecentProjects(settings.Current);
        Library.Attach(_services);
        Player.Attach(_services);
        Inspector.Attach(_services);
        Inspector.GlobalPanelRequested += (_, tab) => ShowGlobalPanel(tab);
        HistoryPanel.Attach(_services);
        JobsPanel.ActiveCountChanged += (_, active) => UpdateJobsButton(active);
        JobsPanel.Attach(_services);
        Timeline.Attach(_services);
        Timeline.MarkerContextRequested += (_, id) => Library.ShowMarkers(id);
        Mixer.Attach(_services);
        Timeline.ClipVisuals = _visuals;
        AttachWorkflow();
        Program.Metrics.Milestone("vistas_unidas");

        session.Notified += (_, n) => ShowNotification(n);
        // Un aviso que caducó («Faltan medios» tras deshacer la importación o al abrir otro proyecto) se cierra aunque
        // tenga acción; si la sesión lo repone llega por Notified como uno nuevo.
        session.NotificationRetracted += (_, _) =>
        {
            if (_showingProgress || !Notification.IsOpen)
            {
                return;
            }

            _notificationAction = null;
            _notificationSecondaryAction = null;
            _notificationTimer?.Stop(); // se crea más abajo en el constructor; esto corre después
            Notification.IsOpen = false;
        };
        session.ProjectOpened += (_, _) => RememberProject();
        session.ProjectOpened += (_, _) =>
        {
            _visuals.ForgetRemovedMedia();
            UiTask.Run(_visuals.RetryFailedAsync());
        };
        // Exportar se quedaría con la secuencia, el nombre y el rango del proyecto anterior (Ctrl+N y Ctrl+O siguen con ella abierta).
        session.ProjectOpened += (_, _) => ClosePage();
        // Un error o una advertencia sin acción (que no se cierran solos) era del proyecto de antes: no se queda sobre el nuevo.
        // Los avisos del propio abrir llegan después del evento.
        session.ProjectOpened += (_, _) => DismissStaleNotification();
        session.ProjectEdited += (_, _) => _visuals.ForgetRemovedMedia();
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(EditorSession.FilePath))
            {
                RememberProject();
            }
        };
        registry.Changed += (_, _) => SaveShortcuts();

        _notificationTimer = _dispatcher.CreateTimer();
        _notificationTimer.Interval = TimeSpan.FromSeconds(6);
        _notificationTimer.IsRepeating = false;
        _notificationTimer.Tick += (_, _) =>
        {
            if (!_closed)
            {
                Notification.IsOpen = false;
            }
        };
        Notification.Closed += (_, e) =>
        {
            if (e.Reason == InfoBarCloseReason.CloseButton)
            {
                _autosave?.DismissRecovery(_notificationAction);
            }

            if (_showingProgress)
            {
                // Cerrada a mano mientras corre: no se vuelve a abrir por el avance de esa misma acción.
                _showingProgress = false;
                _dismissedAction = _longActions.Current?.ActionId;
            }
            else
            {
                ShowLongActions();
            }
        };

        // El transporte se copia del reproductor a la sesión a un ritmo fijo (30 Hz por defecto, --ui-hz).
        _transportTimer = _dispatcher.CreateTimer();
        _transportTimer.Interval = TimeSpan.FromSeconds(1.0 / Math.Max(1, options.UiHz));
        _transportTimer.Tick += (_, _) => session.UpdateTransport(_engine.Snapshot);
        if (options.UiHz <= 0)
        {
            CompositionTarget.Rendering += OnRendering;
        }
        else
        {
            _transportTimer.Start();
        }

        // Los ajustes se guardan poco después de cambiar (no solo al cerrar): un apagón no se lleva los últimos.
        _settingsTimer = _dispatcher.CreateTimer();
        _settingsTimer.Interval = TimeSpan.FromSeconds(2);
        _settingsTimer.Tick += (_, _) => SaveSettingsIfChanged();
        _settingsTimer.Tick += (_, _) => OnWorkflowTick();

        // Autoguardado (no en las mediciones ni en la autoprueba): el mismo temporizador decide si toca una copia.
        if (!options.IsAutomated)
        {
            var autosave = new AutosaveService(session, dialogs, AutosaveService.DefaultRoot)
            {
                Interval = TimeSpan.FromMinutes(settings.Current.AutosaveMinutes),
            };
            _autosave = autosave;
            if (autosave.Start())
            {
                _settingsTimer.Tick += (_, _) => autosave.Tick();
            }
        }

        _settingsTimer.Tick += (_, _) => UpdateSaveStatus();
        session.HistoryChanged += (_, _) => UpdateSaveStatus();
        _settingsTimer.Start();

        LibrarySplitter.Resized += (_, size) => settings.Current.LibraryWidth = size;
        InspectorSplitter.Resized += (_, size) => settings.Current.InspectorWidth = size;
        Root.SizeChanged += (_, e) =>
        {
            FitSidePanels(e.NewSize.Width);
            ApplyTimelineShare();
        };
        TimelineSplitter.MinSize = TimelineProportion.MinHeight;
        TimelineSplitter.Resized += (_, size) => settings.Current.TimelineShare = TimelineProportion.ShareOf(size, Root.ActualHeight);
        TimelineSplitter.DoubleClicked += (_, _) => SetTimelineShare(TimelineProportion.Toggle(settings.Current.TimelineShare));
        // Un aviso abierto empuja la página modal hacia abajo en lugar de taparle la cabecera.
        Notification.SizeChanged += (_, e) => ModalFrame.Margin = new Thickness(48, 56 + e.NewSize.Height, 48, 40);
        Activated += OnActivated;
        SizeChanged += (_, _) => ApplyUiScale();
        AppWindow.Closing += OnClosing;
        Closed += OnClosed;
        ConfigureAgentGate(closing: false);

        settings.SaveFailed += warning => _dispatcher.RunLater(() => session.Notify(NotificationSeverity.Warning, "Ajustes", warning));
        foreach (string? warning in new[] { settingsWarning, shortcutsWarning })
        {
            if (warning is not null)
            {
                session.Notify(NotificationSeverity.Warning, "Ajustes", warning);
            }
        }

        if (options.Files.Count > 0 || options.SelfTest || options.ChaosSeed is not null || options.ScriptPath is not null || options.CliRun is not null)
        {
            UiTask.Run(OpenStartupFilesAsync(options.Files));
        }

        StartupTrace.Watch(Program.Metrics, OnStartupUsable);
        if (StartupSplash.IsShown)
        {
            // Por si WinUI no pintara mientras está oculta: a los 3 s se muestra igual.
            DispatcherQueueTimer reveal = _dispatcher.CreateTimer();
            reveal.Interval = TimeSpan.FromSeconds(3);
            reveal.IsRepeating = false;
            reveal.Tick += (_, _) => StartupSplash.Reveal(_hwnd);
            reveal.Start();
        }

        Program.Metrics.Milestone("ventana_lista");
    }

    /// <summary>
    /// Lo que no hace falta para ver la ventana empieza después de su primer cuadro: el motor (FFmpeg y la GPU, si no
    /// arrancó antes para abrir archivos), los módulos de IA y la limpieza de cachés y exportaciones a medias.
    /// </summary>
    private void OnStartupUsable()
    {
        StartupSplash.Reveal(_hwnd);
        if (_options.Files.Count == 0)
        {
            _engine.Start();
            Program.Metrics.Milestone("motor_lanzado");
        }

        UiTask.Run(Task.Run(_modules.Refresh));
        UiTask.Run(_visuals.TrimDiskCacheAsync());
        UiTask.Run(OfferExportQueueAsync(Task.Run(() => Rodaje.Export.Running.ExportRunner.CleanupStale())));
        UiTask.Run(OfferTourAsync());
        StartUpdateCheck();
        if (_options.StartupProbe)
        {
            UiTask.Run(StartupTrace.FinishProbeAsync(Program.Metrics, _options.LogPath, _options.Files.Count > 0, () => _engine.FailureMessage, Close, code => Program.ExitCode = code));
        }
    }

    public XamlRoot? XamlRoot => Root.XamlRoot;

    internal EditorSession Session => _services.Session;

    internal ShortcutRouter Router => _router;

    internal KeyboardShortcutHost Keyboard => _keyboard;

    /// <summary>«Secuencia › Calcular de entrada a salida»: el tramo marcado, o la secuencia entera si no hay marcas.</summary>
    private void RequestRenderCache()
    {
        EditorSession session = _services.Session;
        if (session.IsSourceActive)
        {
            return;
        }

        (Time start, Time end) = session.SequenceIn is { } markIn && session.SequenceOut is { } markOut && markOut > markIn
            ? (markIn, markOut)
            : (Time.Zero, session.Sequence.Duration);
        _renderCache.Request(start, end);
    }

    private void ShowPreferences() => UiTask.Run(ShowPreferencesAsync());

    private async Task ShowPreferencesAsync(int? section = null)
    {
        if (Root.XamlRoot is not { } root) return;
        var view = new PreferencesView { ClearRenderCache = _renderCache.ClearAsync };
        SaveLayout();
        AppSettings current = _settings.Current;
        view.Attach(current, _router.Registry, new WorkspaceProfile
        {
            LibraryWidth = current.LibraryWidth, InspectorWidth = current.InspectorWidth, TimelineShare = current.TimelineShare,
            InspectorTab = Inspector.CurrentTabName, HiddenInspectorTabs = [.. current.HiddenInspectorTabs],
        });
        if (section is int index) view.SelectSection(index);
        ContentDialog dialog = view.CreateDialog(root);
        if (await DialogGate.ShowAsync(dialog) != ContentDialogResult.Primary)
        {
            view.Discard();
            return;
        }

        PreviewQuality quality = _settings.Current.PreviewQuality;
        view.Apply();
        Library.ApplyViewSettings();
        if (_settings.Current.PreviewQuality != quality)
        {
            _services.SetPreviewQuality(_settings.Current.PreviewQuality);
        }

        _services.Session.NewProjectTracks = _settings.Current.NewProjectTracks;
        ProjectPaths.Mappings = _settings.Current.PathMappings;
        _services.Session.NewProjectFormat = _settings.Current.NewProjectFormat;
        _services.Session.LinkedAudioTracks = _settings.Current.LinkedAudioTracks;
        _services.Player.SetProxyUsage(_settings.Current.ProxyUsage);
        _services.Player.TenBitViewer = _settings.Current.TenBitViewer;
        _services.Player.HdrViewer = _settings.Current.HdrViewer;
        _renderCache.Configure(_options.IsAutomated ? Services.RenderCache.RenderCacheMode.Off : _settings.Current.RenderCacheMode,
            _settings.Current.RenderCacheFolder, _settings.Current.RenderCacheCapGb);
        _router.Registry.Preset = _settings.Current.ShortcutPreset;
        ConfigureAgentGate(closing: false);
        if (_autosave is { } autosave)
        {
            autosave.Interval = TimeSpan.FromMinutes(_settings.Current.AutosaveMinutes);
        }

        if (view.WorkspaceToApply is { } workspace)
        {
            ApplyWorkspace(workspace);
        }

        if (view.ProfileImported)
        {
            _shortcutStore.Save(_router.Registry);
            TitleBar.RefreshWorkspaces();
        }

        ApplyUiScale();
        _settings.SaveIfChanged();
    }

    internal nint Hwnd => _hwnd;

    internal Button ExportButton => TitleBar.ExportButton;

    internal HyperlinkButton UpstreamCredit => TitleBar.UpstreamCredit;

    internal SwapChainPanel VideoPanel => Player.VideoPanel;

    internal PlayerView PlayerPane => Player;

    internal Services.Settings.AppSettings Settings => _settings.Current;

    /// <summary>Para la autoprueba: lo que muestra la barra de avisos.</summary>
    internal (bool Open, string Title, bool Progress, string? Button) NotificationState =>
        (Notification.IsOpen, Notification.Title, NotificationProgress.Visibility == Visibility.Visible,
            NotificationButton.Visibility == Visibility.Visible ? NotificationButton.Content as string : null);

    internal Services.LongActions.LongActionService LongActions => _longActions;

    internal Views.Inspector.InspectorView InspectorPane => Inspector;
    internal Views.Library.LibraryView LibraryPane => Library;

    internal ExportView? ExportPage => _exportView;

    internal ShortcutsView? ShortcutsPage => _shortcutsView;

    internal PluginsView? PluginsPage => _pluginsView;

    /// <summary>El desplegable de herramientas rápidas, para la autoprueba.</summary>
    internal Views.Tools.ToolsBar QuickTools => Timeline.QuickToolsMenu;

    internal void SelectTrackHeader(string? trackId) => Timeline.SelectHeader(trackId);

    internal ExportJobList Exports => _exports;

    internal ModuleManager Modules => _modules;

    public void ShowPage(ShellPage page)
    {
        JobsButton.Flyout?.Hide();
        UserControl view;
        if (page == ShellPage.Shortcuts)
        {
            if (_shortcutsView is null)
            {
                _shortcutsView = new ShortcutsView();
                _shortcutsView.Attach(_services);
            }

            view = _shortcutsView;
            ModalTitle.Text = "Atajos de teclado y ratón";
        }
        else if (page == ShellPage.Export)
        {
            if (ModalContent.Content is ExportView)
            {
                // Ctrl+E con Exportar ya abierta no la rehace: se perdería lo cambiado en Avanzado.
                return;
            }

            if (_exportView is null)
            {
                _exportView = new ExportView(_services, _exports, _hwnd);
                _exportView.CloseRequested += (_, _) => ClosePage();
                _exportView.Started += (_, entry) => OnExportStarted(entry);
            }

            view = _exportView;
            ModalTitle.Text = "Exportar";
            UiTask.Run(OpenExportAsync(_exportView));
        }
        else
        {
            if (_pluginsView is null)
            {
                _pluginsView = new PluginsView();
                _pluginsView.Attach(_services);
            }

            view = _pluginsView;
            ModalTitle.Text = "Complementos";
        }

        if (ModalContent.Content is PluginsView previous && !ReferenceEquals(previous, view)) previous.CancelCommunity();
        ModalContent.Content = view;
        ModalLayer.Visibility = Visibility.Visible;

        // Con una página encima, el editor de detrás no recibe teclas; Esc (la cierra) y Archivo siguen.
        _pageShortcuts ??= _router.Restrict(action => action.Group == ShortcutGroups.File);
    }

    public void ClosePage()
    {
        if (ModalContent.Content is PluginsView plugins) plugins.CancelCommunity();
        ModalLayer.Visibility = Visibility.Collapsed;
        ModalContent.Content = null;
        _pageShortcuts?.Dispose();
        _pageShortcuts = null;
    }

    public void SetPlayerFullScreen(bool fullScreen)
    {
        if (fullScreen == _playerFullScreen)
        {
            return;
        }

        _playerFullScreen = fullScreen;
        if (fullScreen)
        {
            _layoutBeforeFullScreen = (LibraryColumn.Width, InspectorColumn.Width, TimelineRow.Height);
            LibraryColumn.Width = InspectorColumn.Width = TimelineRow.Height = new GridLength(0);
        }
        else
        {
            (LibraryColumn.Width, InspectorColumn.Width, TimelineRow.Height) = _layoutBeforeFullScreen;
        }

        var splitter = new GridLength(fullScreen ? 0 : 4);
        MainArea.ColumnDefinitions[1].Width = splitter;
        MainArea.ColumnDefinitions[3].Width = splitter;
        Root.RowDefinitions[3].Height = new GridLength(fullScreen ? 0 : 8);
        Visibility chrome = fullScreen ? Visibility.Collapsed : Visibility.Visible;
        foreach (UIElement element in new UIElement[] { TitleBar, Library, LibrarySplitter, Inspector, InspectorSplitter, TimelineSplitter, Timeline })
        {
            element.Visibility = chrome;
        }

        // De fondo (autoprueba, caos) la ventana no puede saltar a la pantalla: solo cambia el diseño.
        if (!_options.RunsInBackground)
        {
            AppWindow.SetPresenter(fullScreen ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Overlapped);
        }

        Player.SetFullScreen(fullScreen);
        FitSidePanels();
        if (fullScreen)
        {
            ShowHint(Services.Onboarding.OnboardingGuide.FirstFullScreen);
        }
    }

    private async Task OpenExportAsync(ExportView view)
    {
        try
        {
            await view.OpenAsync();
        }
#pragma warning disable CA1031 // Si la sonda o el diálogo fallan, se avisa y el editor sigue.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            string? report = Program.WriteCrash(ex.ToString());
            ClosePage();
            ReportUnexpectedError(UnexpectedErrorNotice.Describe(report));
        }
    }

    private void OnExportStarted(ExportEntry entry)
    {
        ShowGlobalPanel(Views.Inspector.InspectorView.Tab.Jobs);
        if (_exports.IsPaused)
        {
            Session.Notify(NotificationSeverity.Warning, "La cola está en pausa", $"La cola está en pausa: «{entry.Title}» espera.",
                new NotificationAction("Reanudar la cola", () => _exports.IsPaused = false));
            return;
        }

        string mode = entry.Request.Settings.Performance == Rodaje.Export.ExportPerformance.Fastest ? "con alto rendimiento" : "en segundo plano";
        Session.Notify(NotificationSeverity.Informational, "Exportando",
            $"«{entry.Title}» se exporta {mode}; puedes seguir editando. El avance está en Trabajos.");
    }

    private bool InterceptKey(KeyChord chord)
    {
        // Con los atajos suspendidos (la página de atajos captura una tecla), Esc es de quien captura.
        if (_router.IsSuspended)
        {
            return false;
        }

        if (Player.HandleMaskKey(chord))
        {
            return true;
        }

        if (chord == new KeyChord(0x1B))
        {
            if (_playerFullScreen)
            {
                SetPlayerFullScreen(false);
                return true;
            }

            if (ModalLayer.Visibility == Visibility.Visible)
            {
                ClosePage();
                return true;
            }

            if (Session.IsInGesture)
            {
                Session.CancelGesture();
                return true;
            }

            if (DialogGate.IsOpen)
            {
                return false;
            }

            DependencyObject? focused = Root.XamlRoot is { } root ? Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root) as DependencyObject : null;
            for (; focused is not null; focused = VisualTreeHelper.GetParent(focused))
            {
                if (focused is TextBox or PasswordBox or RichEditBox or AutoSuggestBox or NumberBox or ComboBox or Slider or IFocusedShortcutTarget)
                {
                    return false;
                }
            }

            return Session.EscapeTimeline();
        }

        return false;
    }

    private async Task OpenStartupFilesAsync(IReadOnlyList<string> files)
    {
        if (_options.CliRun is { } cliRun)
        {
            await AgentCliRun.RunAsync(this, cliRun);
            return;
        }
        if (_options.ScriptPath is { } script)
        {
            await ScriptRun.RunAsync(this, script);
            return;
        }

        if (_options.ChaosSeed is { } seed)
        {
            // Los archivos son el corpus: los importa el propio caos, como un usuario.
            await ChaosRun.RunAsync(this, _engine, seed, _options.ChaosMinutes, files, _options.ChaosApiPercent);
            return;
        }

        if (files.Count > 0)
        {
            await Session.OpenFilesAsync(files);
        }

        if (_options.MeasureSeconds is { } seconds)
        {
            await new MeasurementRun(this, _engine, Program.Metrics).RunAsync(seconds, _options.Scenario);
        }
        else if (_options.SelfTest)
        {
            await SelfTestRun.RunAsync(this, _engine, Program.Metrics);
        }
    }

    private void RestoreLayout()
    {
        AppSettings s = _settings.Current;
        LibraryColumn.Width = new GridLength(s.LibraryWidth);
        InspectorColumn.Width = new GridLength(s.InspectorWidth);
        uint dpi = WindowDpi();
        double width = s.WindowWidth > 0 ? s.WindowWidth : 1440;
        double height = s.WindowHeight > 0 ? s.WindowHeight : 900;
        // 1440×900 en un portátil, o el tamaño guardado en un monitor más grande, no pueden pasar bajo la barra de tareas.
        ScreenRect fit = FitInWorkArea(new ScreenRect(AppWindow.Position.X, AppWindow.Position.Y, (int)(width * dpi / 96), (int)(height * dpi / 96)));
        width = fit.Width * 96.0 / dpi;
        height = fit.Height * 96.0 / dpi;
        // Hasta el primer diseño no se sabe el alto de las demás filas: se estima y SizeChanged lo corrige.
        TimelineRow.Height = new GridLength(TimelineProportion.Height(s.TimelineShare, height, 100));
        MoveAndResize(fit);
        if (s.WindowMaximized && !_options.RunsInBackground && AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Maximize();
        }

        FitSidePanels(width);
    }

    /// <summary>
    /// Escala de la interfaz (Preferencias › Personalización): la raíz se dibuja escalada y mide el tamaño de la ventana
    /// dividido por la escala, así todo se recoloca de verdad. Los diálogos y menús flotantes quedan al 100 %.
    /// </summary>
    private void ApplyUiScale()
    {
        double scale = _settings.Current.UiScale / 100.0;
        if (scale == 1 && Root.RenderTransform is null)
        {
            UpdateDragRegion();
            return;
        }

        uint dpi = WindowDpi();
        double width = AppWindow.ClientSize.Width * 96.0 / Math.Max(1u, dpi);
        double height = AppWindow.ClientSize.Height * 96.0 / Math.Max(1u, dpi);
        if (scale == 1 || width <= 0 || height <= 0)
        {
            Root.RenderTransform = null;
            Root.Width = double.NaN;
            Root.Height = double.NaN;
            Root.HorizontalAlignment = HorizontalAlignment.Stretch;
            Root.VerticalAlignment = VerticalAlignment.Stretch;
        }
        else
        {
            Root.RenderTransform = new ScaleTransform { ScaleX = scale, ScaleY = scale };
            Root.HorizontalAlignment = HorizontalAlignment.Left;
            Root.VerticalAlignment = VerticalAlignment.Top;
            Root.Width = width / scale;
            Root.Height = height / scale;
        }

        // La barra no cambia de tamaño al escalar (la raíz mide lo mismo dividido por la escala): la región se recalcula aquí.
        UpdateDragRegion();
    }

    /// <summary>
    /// Con la ventana estrecha los paneles laterales ceden (primero la biblioteca, luego el panel derecho) para que el
    /// reproductor conserve su mínimo y nada quede fuera de la ventana; al ensancharla vuelven a los anchos elegidos.
    /// </summary>
    private void FitSidePanels(double? availableWidth = null)
    {
        uint dpi = WindowDpi();
        double winWidth = dpi > 0 ? AppWindow.Size.Width * 96.0 / dpi : AppWindow.Size.Width;
        double width = availableWidth > 0 ? availableWidth.Value : (winWidth > 0 ? winWidth : Root.ActualWidth);
        if (_playerFullScreen || width <= 0)
        {
            return;
        }

        AppSettings s = _settings.Current;
        var (library, inspector) = SidePanelLayout.Fit(width, s.LibraryWidth, s.InspectorWidth);
        Library.Visibility = LibrarySplitter.Visibility = library > 0 ? Visibility.Visible : Visibility.Collapsed;
        Inspector.Visibility = InspectorSplitter.Visibility = inspector > 0 ? Visibility.Visible : Visibility.Collapsed;
        MainArea.ColumnDefinitions[1].Width = new GridLength(library > 0 ? 4 : 0);
        MainArea.ColumnDefinitions[3].Width = new GridLength(inspector > 0 ? 4 : 0);
        LibraryColumn.Width = new GridLength(library);
        InspectorColumn.Width = new GridLength(inspector);
    }

    /// <summary>
    /// El alto de la línea de tiempo sale de su proporción del alto de la ventana (<see cref="TimelineProportion"/>), así
    /// se adapta al cambiar el tamaño; no con el visor a pantalla completa ni con el mezclador, que tienen su propio alto.
    /// </summary>
    private void ApplyTimelineShare()
    {
        if (_playerFullScreen || Mixer.Visibility == Visibility.Visible || Root.ActualHeight <= 0)
        {
            return;
        }

        double others = 0;
        for (int i = 0; i < Root.RowDefinitions.Count; i++)
        {
            if (i != 2 && i != 4)
            {
                others += Root.RowDefinitions[i].ActualHeight;
            }
        }

        TimelineRow.Height = new GridLength(TimelineProportion.Height(_settings.Current.TimelineShare, Root.ActualHeight, others));
    }

    /// <summary>Ver › Distribución y el doble clic en el separador.</summary>
    internal void SetTimelineShare(double share)
    {
        if (_playerFullScreen)
        {
            SetPlayerFullScreen(false);
        }

        _settings.Current.TimelineShare = TimelineProportion.Normalize(share);
        ApplyTimelineShare();
    }

    private void SaveLayout()
    {
        AppSettings s = _settings.Current;
        // Con el visor a pantalla completa el presenter no dice si la ventana estaba maximizada: se queda lo guardado antes.
        // De fondo la ventana nunca se maximiza: tampoco se guarda su estado.
        if (AppWindow.Presenter.Kind != AppWindowPresenterKind.FullScreen && !_options.RunsInBackground)
        {
            bool maximized = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };
            s.WindowMaximized = maximized;
            if (!maximized && AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored })
            {
                uint dpi = WindowDpi();
                s.WindowWidth = AppWindow.Size.Width * 96.0 / dpi;
                s.WindowHeight = AppWindow.Size.Height * 96.0 / dpi;
            }
        }

        // Los anchos de los paneles laterales y la proporción de la línea de tiempo se guardan al soltar su separador.
        s.ShortcutPreset = _router.Registry.Preset;
    }

    private void SaveSettingsIfChanged()
    {
        // En pantalla completa o minimizada los paneles miden 0: se guarda lo de antes.
        if (_closed || !_activatedOnce || _playerFullScreen || AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized })
        {
            return;
        }

        SaveLayout();
        _settings.SaveIfChanged();
    }

    /// <summary>«Guardado hace N min» en la barra de estado; con cambios sin guardar y una copia más nueva, la copia.</summary>
    private void UpdateSaveStatus()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        TimeSpan? sinceSave = Session.LastSavedAt is { } saved ? now - saved : null;
        TimeSpan? sinceCopy = _autosave?.LastCopyAt is { } copied ? now - copied : null;
        string text = SaveAge.Format(sinceSave, sinceCopy, Session.IsDirty);
        if (SaveStatusText.Text != text)
        {
            SaveStatusText.Text = text;
        }
    }

    private void RememberProject()
    {
        if (_options.CliRun is null && Session.FilePath is { } path)
        {
            _settings.Current.AddRecentProject(path);
            _settings.Current.LastProjectFolder = Path.GetDirectoryName(path);
        }

        TitleBar.RefreshRecentProjects(_settings.Current); // También sin archivo: «Mostrar en el Explorador» deja de enseñar la ruta anterior.
    }

    private void SaveShortcuts()
    {
        try
        {
            _shortcutStore.Save(_router.Registry);
        }
        catch (IOException ex)
        {
            Session.Notify(NotificationSeverity.Warning, "Atajos", "No se pudieron guardar los atajos: " + ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            Session.Notify(NotificationSeverity.Warning, "Atajos", "No se pudieron guardar los atajos: " + ex.Message);
        }
    }

    /// <summary>
    /// <see cref="InfoBar"/> solo toma los colores de la severidad al entrar en ella: sin salir y volver, tras cambiar de
    /// tema quedaba el fondo del anterior con el texto del nuevo, también en los avisos siguientes.
    /// </summary>
    private void RefreshNotificationColors()
    {
        InfoBarSeverity severity = Notification.Severity;
        Notification.Severity = severity == InfoBarSeverity.Informational ? InfoBarSeverity.Success : InfoBarSeverity.Informational;
        Notification.Severity = severity;
    }

    private void ShowNotification(EditorNotification notification)
    {
        if (_closed)
        {
            return;
        }

        _showingProgress = false;
        NotificationProgress.Visibility = Visibility.Collapsed;
        _progressView.Operation = null;
        NotificationButton.IsEnabled = true;
        Notification.Severity = notification.Severity switch
        {
            NotificationSeverity.Success => InfoBarSeverity.Success,
            NotificationSeverity.Warning => InfoBarSeverity.Warning,
            NotificationSeverity.Error => InfoBarSeverity.Error,
            _ => InfoBarSeverity.Informational,
        };
        Notification.Title = notification.Title;
        Notification.Message = notification.Message;
        _notificationAction = notification.Action;
        NotificationButton.Content = notification.Action?.Text;
        NotificationButton.Visibility = notification.Action is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(NotificationButton, notification.Action?.Text ?? "");
        _notificationSecondaryAction = notification.SecondaryAction;
        NotificationSecondaryButton.Content = notification.SecondaryAction?.Text;
        NotificationSecondaryButton.Visibility = notification.SecondaryAction is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(NotificationSecondaryButton, notification.SecondaryAction?.Text ?? "");
        Notification.IsOpen = true;
        FrameworkElementAutomationPeer.FromElement(Notification)?.RaiseNotificationEvent(
            AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent, notification.Message, "rodaje.aviso");
        _notificationTimer.Stop();
        if (notification.Severity is NotificationSeverity.Informational or NotificationSeverity.Success)
        {
            // Con botón dura más: da tiempo a leerlo y a decidir si se deshace.
            _notificationTimer.Interval = TimeSpan.FromSeconds(notification.Action is null && notification.SecondaryAction is null ? 6 : 10);
            _notificationTimer.Start();
        }
    }

    private void DismissStaleNotification()
    {
        if (_showingProgress || !Notification.IsOpen || _notificationAction is not null || _notificationSecondaryAction is not null
            || Notification.Severity is not (InfoBarSeverity.Warning or InfoBarSeverity.Error))
        {
            return;
        }

        _notificationTimer.Stop();
        Notification.IsOpen = false;
    }

    private void OnNotificationButtonClick(object sender, RoutedEventArgs e)
    {
        if (_showingProgress)
        {
            if (_longActions.Current is { CanCancel: true } running)
            {
                _longActions.Cancel(running.ActionId);
                NotificationButton.IsEnabled = false;
            }

            return;
        }

        NotificationAction? action = _notificationAction;
        _notificationAction = null;
        _notificationSecondaryAction = null;
        _notificationTimer.Stop();
        Notification.IsOpen = false;
        action?.Run();
    }

    private void OnNotificationSecondaryButtonClick(object sender, RoutedEventArgs e)
    {
        NotificationAction? action = _notificationSecondaryAction;
        _notificationAction = null;
        _notificationSecondaryAction = null;
        _notificationTimer.Stop();
        Notification.IsOpen = false;
        action?.Run();
    }

    /// <summary>
    /// El avance de la acción larga más reciente en la barra de avisos: título, mensaje, barra (indeterminada si no se sabe
    /// cuánto falta) y «Cancelar» si la acción lo admite. Un aviso nuevo la tapa; cuando no queda nada en marcha se cierra.
    /// </summary>
    private void ShowLongActions()
    {
        if (_closed)
        {
            return;
        }

        _revealTimer.Stop();
        if (_longActions.NextReveal is { } wait)
        {
            // Una acción que pidió esperar (abrir, importar) aparece si dura más que eso; las instantáneas no parpadean.
            _revealTimer.Interval = wait + TimeSpan.FromMilliseconds(20);
            _revealTimer.Start();
        }

        LongActionStatus? current = _longActions.Current;
        if (current is null)
        {
            _dismissedAction = null;
            _shownActions.Clear();
            if (_showingProgress)
            {
                _showingProgress = false;
                NotificationProgress.Visibility = Visibility.Collapsed;
                _progressView.Operation = null;
                Notification.IsOpen = false;
            }

            return;
        }

        if (current.ActionId == _dismissedAction)
        {
            return;
        }

        _dismissedAction = null;
        _shownActions.IntersectWith(_longActions.Running.Select(r => r.ActionId));
        bool started = _shownActions.Add(current.ActionId);
        if (!started && !_showingProgress && Notification.IsOpen)
        {
            // Llegó un aviso después de que empezó: se queda a la vista; el botón de la barra dice que sigue en marcha.
            return;
        }

        // Una acción que acaba de empezar tapa el aviso anterior: es lo que la persona acaba de pedir.
        bool fresh = started || !_showingProgress;
        _showingProgress = true;
        _notificationAction = null;
        _notificationSecondaryAction = null;
        NotificationSecondaryButton.Visibility = Visibility.Collapsed;
        _notificationTimer.Stop();
        Notification.Severity = InfoBarSeverity.Informational;
        Notification.Title = current.Title;
        Notification.Message = current.Message.Length > 0 ? current.Message : "En marcha…";
        NotificationProgress.Visibility = Visibility.Visible;
        _progressView.Operation = current.Operation;
        NotificationButton.Content = "Cancelar";
        NotificationButton.Visibility = current.CanCancel ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(NotificationButton, "Cancelar");
        if (fresh)
        {
            NotificationButton.IsEnabled = true;
            Notification.IsOpen = true;
            FrameworkElementAutomationPeer.FromElement(Notification)?.RaiseNotificationEvent(
                AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent, current.Title + ": en marcha", "rodaje.avance");
        }
    }

    private void UpdateJobsButton(int activeJobs)
    {
        int active = activeJobs + _longActions.Running.Count;
        JobsButtonText.Text = active > 0 ? $"Trabajos ({active})" : "Trabajos";
        JobsProgress.Visibility = active > 0 ? Visibility.Visible : Visibility.Collapsed;
        LongActionStatus? only = active == 1 && _longActions.Running.Count == 1 ? _longActions.Current : null;
        ExportEntry? export = active == 1 ? _exports.Entries.SingleOrDefault(e => !e.IsFinished) : null;
        double? fraction = ExportFeedback.Fraction(active, only?.LiveProgress, export?.Progress);
        JobsProgress.IsIndeterminate = fraction is null;
        JobsProgress.Value = fraction ?? 0;
        string tip = export is null ? "Trabajos en segundo plano" : ExportText.Status(export.Progress);
        if (ToolTipService.GetToolTip(JobsButton) is not ToolTip tooltip)
        {
            tooltip = new ToolTip();
            ToolTipService.SetToolTip(JobsButton, tooltip);
        }

        if (!Equals(tooltip.Content, tip)) tooltip.Content = tip;
    }

    private void ShowGlobalPanel(Views.Inspector.InspectorView.Tab tab)
    {
        Button button = tab == Views.Inspector.InspectorView.Tab.History ? HistoryButton : JobsButton;
        // Recién abierta la ventana el botón aún no tiene XamlRoot y ShowAt lanza (Ctrl+H al arrancar; modo caos, ronda 4).
        if (tab is Views.Inspector.InspectorView.Tab.History or Views.Inspector.InspectorView.Tab.Jobs && button.XamlRoot is not null)
        {
            button.Flyout?.ShowAt(button);
        }
    }

    /// <summary>Corrida automática sin <c>--visible</c> (<see cref="AppOptions.RunsInBackground"/>).</summary>
    internal bool RunsInBackground => _options.RunsInBackground;


    private void OnActivated(object sender, WindowActivatedEventArgs args) => OnFirstActivation();

    private void OnFirstActivation()
    {
        if (_activatedOnce)
        {
            return;
        }

        _activatedOnce = true;
        Program.Metrics.Milestone("ventana_activada");
        // Escala de la interfaz: si aún no se conoce (0), GridLength con infinito lanzaría.
        double scale = Root.XamlRoot?.RasterizationScale is double s && s > 0 && double.IsFinite(s) ? s : 1;
        TitleBar.CaptionInset.Width = new GridLength(Math.Max(0, CaptionButtonsWidth() / scale));
        UpdateDragRegion();
        Theme.ThemeResources.FollowWindows(_dispatcher, () => _settings.Current);
        if (_options.InviteLink is { } link)
        {
            // Rodaje se abrió con un enlace de invitación: «Unirse a una sala» sale con él ya pegado, cuando la ventana está lista.
            DispatcherQueueTimer opening = _dispatcher.CreateTimer();
            opening.Interval = TimeSpan.FromSeconds(1.5);
            opening.IsRepeating = false;
            opening.Tick += (_, _) => UiTask.Run(Views.Collab.JoinDialog.ShowAsync(_services, _hwnd, link));
            opening.Start();
        }
    }

    private void OnRendering(object? sender, object e) => Session.UpdateTransport(_engine.Snapshot);

    private static void OnNextFrame(Action action)
    {
        EventHandler<object>? handler = null;
        handler = (_, _) =>
        {
            CompositionTarget.Rendering -= handler;
            action();
        };
        CompositionTarget.Rendering += handler;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "Importar";
        }
    }

    private void OnDrop(object sender, DragEventArgs e) => UiTask.Run(OnDropAsync(e));

    private async Task OnDropAsync(DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        try
        {
            // Como soltar en la biblioteca: los paquetes se instalan y una carpeta entra con sus medios.
            await Views.Library.LibraryView.DropFilesAsync(_services, e.DataView);
        }
#pragma warning disable CA1031 // Soltar archivos no debe tumbar la aplicación: el error se muestra en la ventana.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            ReportUnexpectedError(UnexpectedErrorNotice.Describe(Program.WriteCrash(ex.ToString())));
        }
    }

    /// <summary>Avisa de un error que nadie esperaba, con el texto de <see cref="UnexpectedErrorNotice.Describe"/>.</summary>
    internal void ReportUnexpectedError(string notice) => Session.Notify(NotificationSeverity.Error, UnexpectedErrorNotice.Title, notice);

    private void OnCloseModal(object sender, RoutedEventArgs e) => ClosePage();

    /// <summary>
    /// «Recuperar» si la sesión anterior dejó cambios sin guardar, con <paramref name="also"/> en el mismo aviso (ver
    /// <see cref="AutosaveService.OfferRecoveryAsync"/>); <c>null</c> si no hay nada que recuperar.
    /// </summary>
    internal Task<NotificationAction?> OfferRecoveryAsync(NotificationAction? also) =>
        _autosave is { IsActive: true } autosave ? autosave.OfferRecoveryAsync(also) : Task.FromResult<NotificationAction?>(null);

    // args.Cancel se pone dentro del evento; las preguntas van después.
    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowClose || _options.IsAutomated)
        {
            return;
        }

        args.Cancel = true;
        UiTask.Run(ConfirmCloseAsync());
    }

    // Archivo › Salir: Window.Close() no lanza AppWindow.Closing, así que pasa por las mismas preguntas que la X.
    private void RequestClose()
    {
        if (_options.IsAutomated)
        {
            Close();
        }
        else
        {
            UiTask.Run(ConfirmCloseAsync());
        }
    }

    /// <summary>
    /// Para la X, Alt+F4 y Archivo › Salir: pregunta por los cambios sin guardar y por los trabajos en curso, y cierra.
    /// </summary>
    private async Task ConfirmCloseAsync()
    {
        if (_closing)
        {
            return;
        }

        if (DialogGate.IsOpen)
        {
            // Las preguntas no caben con otro diálogo abierto: sin el aviso parecería que la X no hace nada.
            Session.Notify(NotificationSeverity.Informational, ClosingNotice.DialogOpenTitle, ClosingNotice.DialogOpen);
            return;
        }

        _closing = true;
        try
        {
            // Con el proyecto guardado, cerrar con una exportación, un módulo de IA o una acción larga en curso los mataría sin avisar.
            if (await Session.ConfirmDiscardChangesAsync()
                && (ClosingNotice.Describe(JobsPanel.ActiveCount + _longActions.Running.Count + Services.Agents.AgentDispatcher.ActiveJobs(_services.Session)) is not { } busy
                    || await _dialogs.ConfirmAsync(ClosingNotice.Title, busy, ClosingNotice.Confirm))
                && (Services.Collab.CollabClosing.Describe(_services.Collab?.Room.State) is not { } room
                    || await _dialogs.ConfirmAsync(Services.Collab.CollabClosing.Title, room.Text, room.Confirm)))
            {
                // Salir de la sala antes de cerrar: los demás ven que se fue y no una caída de la conexión.
                if (_services.Collab is { } collab)
                {
                    await collab.Room.LeaveAsync();
                }

                await Services.Agents.AgentDispatcher.CloseJobsAsync(_services.Session);
                _allowClose = true;
                Close();
            }
        }
#pragma warning disable CA1031 // Si preguntar falla, la ventana sigue abierta con el trabajo, no se cae.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            ReportUnexpectedError(UnexpectedErrorNotice.Describe(Program.WriteCrash(ex.ToString())));
        }
        finally
        {
            _closing = false;
        }
    }

    // Cerrar la ventana con la lista de un desplegable abierta (o un menú) terminaba a veces en 0xC000027B al
    // desmontar XAML, sin informe (modo caos: semillas 10, 49, 75 y 3010). Se cierran antes.
    private void CloseOpenPopups()
    {
        if (Content?.XamlRoot is not { } root)
        {
            return;
        }

        foreach (Microsoft.UI.Xaml.Controls.Primitives.Popup popup in Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(root))
        {
            // Un diálogo no: ocultarlo despierta a quien lo esperaba (Preferencias aplicaría el tema sobre la ventana ya cerrada).
            if (popup.Child is ContentDialog)
            {
                continue;
            }

            try
            {
                popup.IsOpen = false;
            }
            catch (System.Runtime.InteropServices.COMException ex)
            {
                Program.Log.Append("Al cerrar, un emergente no se dejó cerrar: " + ex.Message);
            }
        }
    }

    /// <summary>Abre, cierra o rehace la puerta de agentes según Preferencias (D-068). Solo existe en Windows.</summary>
    partial void ConfigureAgentGate(bool closing);

    private void OnClosed(object sender, WindowEventArgs args)
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        _pluginsView?.CancelCommunity();
        ChaosRun.Mark("OnClosed");
        Views.Inspector.DispatcherQueueLater.StopAfterWindowClosed();
        CloseOpenPopups();
        _notificationTimer.Stop();
        _services.Collab?.Dispose();
        UiTask.Run(Services.Agents.AgentDispatcher.CloseJobsAsync(_services.Session));
        ConfigureAgentGate(closing: true);
        _revealTimer.Stop();
        StartupSplash.Close();
        CompositionTarget.Rendering -= OnRendering;
        _transportTimer.Stop();
        _settingsTimer.Stop();
        _keyboard.Dispose();
        foreach (IDisposable binding in _bindings)
        {
            binding.Dispose();
        }

        bool wasFullScreen = _playerFullScreen;
        if (wasFullScreen)
        {
            Player.SetFullScreen(false);
        }

        SaveLayout();
        _settings.Save();

        ChaosRun.Mark("ajustes guardados");
        Player.CloseExternal();
        _autosave?.Complete();
        _exports.Dispose();
        _renderCache.Dispose();
        // Pide shutdown a los módulos abiertos; si alguno no sale, lo mata (y el Job Object cubre el resto).
        // Un fallo al cerrarlos (Wait lo relanza como AggregateException) se informa y no salta el resto del cierre.
        try
        {
            _modules.CloseOnExitAsync().Wait();
        }
#pragma warning disable CA1031 // Ver arriba.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            UiTask.Report(ex, notify: false);
        }

        // El panel suelta la cadena de intercambio antes de que el motor libere la GPU y su hilo de render.
        ChaosRun.Mark("módulos cerrados");
        Player.DetachViewer();
        ChaosRun.Mark("visor suelto");
        _engine.Dispose();
        ChaosRun.Mark("motor liberado");
        _visuals.Dispose();
        _instance.Dispose();
        MeasurementRun.WriteReportIfMeasuring(_options, _engine, Program.Metrics, VideoPanel.CompositionScaleX);
        ChaosRun.Mark("OnClosed terminado");
        // Desmontar XAML con un desplegable abierto tumbaba a veces el proceso con 0xC000027B, sin informe (modo caos,
        // semillas 10, 49, 75, 84 y 3010). Aquí ya está todo guardado y liberado: no queda nada que desmontar que importe.
        Program.ExitAfterWindowClosed();
    }

    /// <summary>Un módulo de GPU baja la vista previa como una exportación con poca VRAM (proxies y Mitad), con el mismo contador.</summary>
    private sealed class ModulePreviewYield(PreviewYield preview) : IModulePreview
    {
        private static readonly Rodaje.Export.Running.ExportPerformanceProfile LowerOnly = new(
            ThreadPriority.Normal, System.Diagnostics.ProcessPriorityClass.Normal, 0, 0, PausePreview: false, PreviewProxies: true);

        public IDisposable Lower() => preview.Yield(LowerOnly);
    }

    /// <summary>
    /// El mezclador ocupa el lugar de la línea de tiempo, con alto para sus faders (al menos 520 px si la ventana deja 240
    /// al visor); otra vez vuelve a la línea de tiempo con su proporción.
    /// </summary>
    internal void ToggleMixer()
    {
        bool show = Mixer.Visibility != Visibility.Visible;
        Mixer.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Timeline.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        if (show)
        {
            double room = Root.ActualHeight - 240 - 80;
            TimelineRow.Height = new GridLength(Math.Max(TimelineRow.ActualHeight, Math.Min(520, room)));
        }
        else
        {
            ApplyTimelineShare();
        }
    }
}

using Rodaje.App.Services.Crashes;
using Rodaje.App.Services.Titles;
using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Engine.Presentation;

namespace Rodaje.App.Services;

/// <summary>Por qué cambió el proyecto.</summary>
public enum EditKind
{
    Execute,
    Undo,
    Redo,
    Jump,
    GestureCancelled,

    /// <summary>Se pasó a ver otra secuencia (entrar o salir de un clip compuesto); el proyecto no cambió.</summary>
    SequenceChanged,

    /// <summary>Un cambio de otra persona en una sala de colaboración, aplicado sin pasar por el historial.</summary>
    External,
}

public sealed class ProjectEditedEventArgs(EditKind kind, ICommand? command) : EventArgs
{
    public EditKind Kind { get; } = kind;

    /// <summary>El comando ejecutado, deshecho o rehecho; <c>null</c> en saltos del historial y en varios pasos juntos.</summary>
    public ICommand? Command { get; } = command;
}

/// <summary>Una fila del historial: el estado tras <see cref="Position"/> pasos aplicados.</summary>
/// <param name="Position">Lo que hay que pasar a <see cref="EditorSession.JumpToHistory"/> para volver a este estado.</param>
/// <param name="IsApplied">Está aplicado (no es un paso deshecho que se puede rehacer).</param>
/// <param name="IsCurrent">Es el estado actual.</param>
/// <param name="IsSaved">Coincide con lo guardado en el archivo.</param>
public sealed record HistoryEntry(int Position, string Description, bool IsApplied, bool IsCurrent, bool IsSaved);

/// <summary>
/// Única fuente de verdad del editor: el proyecto, la secuencia que se ve, el historial, la selección, el transporte y el
/// archivo. Vive en el hilo de la interfaz: todo cambio pasa por aquí, y cada cambio llega al reproductor como una copia
/// del proyecto, así el hilo de render nunca lee el modelo mientras se edita.
/// </summary>
/// <remarks>
/// Las vistas leen <see cref="Project"/> y <see cref="Sequence"/> pero no los modifican: cada cambio es un
/// <see cref="ICommand"/> que pasa por <see cref="Execute"/>, y los gestos largos (arrastrar un clip o un deslizador) se
/// envuelven en <see cref="BeginGesture"/> y <see cref="EndGesture"/> para deshacerse en un paso.
/// </remarks>
public sealed partial class EditorSession : ObservableObject
{
    public const string UntitledName = "Sin título";

    private readonly IPlaybackEngine _playback;
    private readonly IMediaProber _prober;
    private readonly IEditorDialogs _dialogs;
    private readonly IIdGenerator _ids;
    private readonly int _threadId;
    private List<string> _selection = [];
    private PlaybackSnapshot _transport = PlaybackSnapshot.Empty;
    private (long Version, Time Position)? _pendingProgramSeek;
    private string _durationText = Timecode.Format(Time.Zero);
    private string _originDescription = "Proyecto nuevo";
    private string? _filePath;
    private int _busy;
    private Task _saving = Task.CompletedTask;
    private long _editVersion;
    internal long EditVersion => _editVersion;

    // Cuántas veces cambió el historial: dice si una excepción llegó antes o después de aplicar la edición.
    private long _historyChanges;

    // El último aviso y si quedó retraído por caducar: con IsStale se reevalúa tras cada edición y al cambiar de proyecto.
    private EditorNotification? _notice;
    private bool _noticeStale;

    // Durante un gesto el reproductor recibe como mucho una copia por cuadro: ya salió la de este cuadro, y hay cambios
    // que todavía no tiene.
    private bool _playbackFrame;
    private bool _playbackStale;

    public EditorSession(IPlaybackEngine playback, IMediaProber prober, IEditorDialogs dialogs, IIdGenerator? ids = null, NewProjectTracks? newProjectTracks = null, Settings.NewProjectFormat? newProjectFormat = null)
    {
        ArgumentNullException.ThrowIfNull(playback);
        ArgumentNullException.ThrowIfNull(prober);
        ArgumentNullException.ThrowIfNull(dialogs);
        _playback = playback;
        _prober = prober;
        _dialogs = dialogs;
        _ids = ids ?? GuidIdGenerator.Instance;
        NewProjectTracks = newProjectTracks ?? NewProjectTracks.Default;
        NewProjectFormat = newProjectFormat;
        _threadId = Environment.CurrentManagedThreadId;
        Project project = CreateEmptyProject();
        Project = project;
        SequenceId = project.Sequences[0].Id;
        History = new UndoStack(project);
        History.Changed += OnHistoryChanged;
        LoadPlayback(project.Clone(), SequenceId);
        ProjectOpened += (_, _) => RefreshDurationText();
        ProjectEdited += (_, _) => RefreshDurationText();
        SourceChanged += (_, _) => RefreshDurationText();
    }

    private void RefreshDurationText()
    {
        string text = Timecode.Format(PlaybackDuration);
        if (text != _durationText)
        {
            _durationText = text;
            OnPropertyChanged(nameof(DurationText));
        }
    }

    /// <summary>Se abrió otro proyecto (nuevo o desde archivo): las vistas deben reconstruirse enteras.</summary>
    public event EventHandler? ProjectOpened;

    /// <summary>Se escribió correctamente el proyecto, incluso si se editó durante el guardado.</summary>
    public event EventHandler? ProjectSaved;

    /// <summary>El proyecto cambió por un comando, deshacer, rehacer o un salto del historial.</summary>
    public event EventHandler<ProjectEditedEventArgs>? ProjectEdited;

    /// <summary>Cambió el historial o su punto guardado (también al guardar).</summary>
    public event EventHandler? HistoryChanged;

    public event EventHandler? SelectionChanged;

    public event EventHandler? PropertiesPanelRequested;

    public void RequestPropertiesPanel() => PropertiesPanelRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Cambió la posición, la duración o el estado de reproducción que publica el reproductor.</summary>
    public event EventHandler? TransportChanged;

    /// <summary>Un aviso para la persona (errores al abrir, guardar, importar o editar).</summary>
    public event EventHandler<EditorNotification>? Notified;

    /// <summary>
    /// El último aviso con <see cref="EditorNotification.IsStale"/> dejó de valer (lo que anunciaba ya no es así tras la
    /// edición o al abrir otro proyecto): la ventana lo cierra. Si vuelve a valer se repone por <see cref="Notified"/>.
    /// </summary>
    public event EventHandler<EditorNotification>? NotificationRetracted;

    public Project Project { get; private set; }

    public string SequenceId { get; private set; }

    public Sequence Sequence => Project.GetSequence(SequenceId);

    /// <summary>Pista principal (magnética): la primera de video, la de más abajo.</summary>
    public Track? MainTrack => Sequence.VideoTracks.FirstOrDefault();

    public UndoStack History { get; private set; }

    public TimelineState Timeline { get; } = new();

    /// <summary>Archivo del proyecto, o <c>null</c> si nunca se guardó.</summary>
    public string? FilePath
    {
        get => _filePath;
        private set
        {
            if (SetProperty(ref _filePath, value))
            {
                OnPropertyChanged(nameof(SaveStateText));
            }
        }
    }

    public string ProjectName => Project.Name;

    public bool IsDirty => !History.IsClean;

    /// <summary>Texto corto para la barra de título.</summary>
    public string SaveStateText => IsDirty ? "Sin guardar" : FilePath is null ? "Nuevo" : "Guardado";

    /// <summary>
    /// Cuándo se escribió por última vez el archivo del proyecto: al guardar, ahora; al abrir, la fecha del archivo.
    /// <c>null</c> si el proyecto nunca se guardó. La barra de estado lo muestra como «Guardado hace N min».
    /// </summary>
    public DateTimeOffset? LastSavedAt { get; private set; }

    // La fecha del archivo tras abrirlo o guardarlo aquí; otra distinta al guardar es que lo cambió otra ventana. Al abrir se
    // lee en segundo plano (una carpeta de red caída congelaba la ventana); null si no se supo a tiempo.
    private Task<DateTimeOffset?> _diskWrite = Task.FromResult<DateTimeOffset?>(null);

    private async Task ShowSavedAtAsync(Task<DateTimeOffset?> diskWrite)
    {
        DateTimeOffset? written = await diskWrite;
        if (ReferenceEquals(diskWrite, _diskWrite))
        {
            LastSavedAt = written;
        }
    }

    private static DateTimeOffset? LastWriteOf(string? path)
    {
        if (path is null)
        {
            return null;
        }

        try
        {
            return File.Exists(path) ? new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Hay una apertura, un guardado o una importación en curso.</summary>
    public bool IsBusy => _busy > 0;

    /// <summary>
    /// En una sala de colaboración, deshacer y rehacer son solo de lo propio (parches inversos) y sustituyen al historial de
    /// siempre, que restauraría la secuencia entera y borraría lo de los demás. <c>null</c> fuera de una sala.
    /// </summary>
    public ICollabHistory? CollabHistory { get; set; }

    /// <summary>
    /// Donde la sesión anuncia lo que tarda (abrir un proyecto, importar medios) para que la barra de avisos lo muestre con
    /// su avance; nulo en las pruebas y mientras la ventana no lo puso.
    /// </summary>
    internal LongActions.LongActionService? ProgressHost { get; set; }

    /// <summary>
    /// Se llama antes de cambiar de proyecto (nuevo o abrir otro): <c>false</c> si la persona decide no hacerlo (por ejemplo,
    /// porque iba a dejar una sala de colaboración). <c>null</c> fuera de una sala.
    /// </summary>
    public Func<Task<bool>>? BeforeProjectReplaced { get; set; }

    public bool CanUndo => CollabHistory?.CanUndo ?? History.CanUndo;

    public bool CanRedo => CollabHistory?.CanRedo ?? History.CanRedo;

    public string? UndoDescription => CollabHistory is { } c ? c.UndoDescription : History.UndoDescription;

    public string? RedoDescription => CollabHistory is { } c ? c.RedoDescription : History.RedoDescription;

    public bool IsInGesture => History.IsInGroup;

    /// <summary>El historial completo, del estado inicial al último paso que se puede rehacer.</summary>
    public IReadOnlyList<HistoryEntry> HistoryEntries
    {
        get
        {
            IReadOnlyList<ICommand> done = History.UndoCommands;
            IReadOnlyList<ICommand> undone = History.RedoCommands;
            int? clean = History.CleanIndex;
            var entries = new List<HistoryEntry>(1 + done.Count + undone.Count)
            {
                new(0, _originDescription, true, done.Count == 0, clean == 0),
            };
            for (int i = 0; i < done.Count; i++)
            {
                entries.Add(new HistoryEntry(i + 1, done[i].Description, true, i + 1 == done.Count, clean == i + 1));
            }

            for (int j = undone.Count - 1; j >= 0; j--)
            {
                int position = done.Count + (undone.Count - j);
                entries.Add(new HistoryEntry(position, undone[j].Description, false, false, clean == position));
            }

            return entries;
        }
    }

    public IReadOnlyList<string> SelectedClipIds => _selection;

    public PlaybackSnapshot Transport => _transport;

    public Time Position => _transport.Position;

    public Time Duration => _transport.Duration;

    public bool IsPlaying => _transport.IsPlaying;

    public string PositionText => Timecode.Format(_transport.Position);

    /// <summary>
    /// La duración que muestra el visor: la de lo que se reproduce (la secuencia o el medio de origen), al día tras abrir y
    /// tras cada edición sin esperar a que el reproductor publique la suya (en pausa podía quedarse en 0:00.000).
    /// </summary>
    public string DurationText => _durationText;

    /// <summary>Aplica el comando y lo guarda en el historial. Si la edición no es posible, avisa y devuelve <c>false</c>.</summary>
    public bool Execute(ICommand command)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(command);
        long changes = _historyChanges;
        try
        {
            ChangeHistory(EditKind.Execute, command, () => History.Execute(command));
        }
        catch (EditException ex) when (_historyChanges == changes)
        {
            Notify(NotificationSeverity.Warning, "No se pudo hacer", ClipLabels.NameClipsIn(Project, ex.Message));
            return false;
        }

        return true;
    }

    /// <summary>
    /// Como <see cref="Execute"/>, pero si la edición no es posible no avisa: un paso intermedio de un arrastre que no
    /// cabe se descarta en silencio. El comando deja el proyecto como estaba si falla.
    /// </summary>
    public bool TryExecute(ICommand command)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(command);
        long changes = _historyChanges;
        try
        {
            ChangeHistory(EditKind.Execute, command, () => History.Execute(command));
        }
        catch (Exception ex) when (ex is EditException or KeyNotFoundException && _historyChanges == changes)
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Como <see cref="Execute"/>, pero el motivo de un rechazo vuelve a quien llama en vez de salir como aviso: es la
    /// entrada de la puerta de agentes (D-068). <c>null</c> si se aplicó; si no, el proyecto queda como estaba.
    /// </summary>
    public string? ExecuteForResult(ICommand command)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(command);
        long changes = _historyChanges;
        try
        {
            ChangeHistory(EditKind.Execute, command, () => History.Execute(command));
        }
        catch (Exception ex) when (ex is EditException or KeyNotFoundException && _historyChanges == changes)
        {
            return ClipLabels.NameClipsIn(Project, ex.Message);
        }

        return null;
    }

    /// <summary>El generador de ids de la sesión, para quien arma comandos fuera de ella.</summary>
    internal IIdGenerator Ids => _ids;

    public bool Undo()
    {
        VerifyAccess();
        if (CollabHistory is { } collab)
        {
            return collab.Undo();
        }

        if (!History.CanUndo)
        {
            return false;
        }

        ICommand command = History.UndoCommands[^1];
        ChangeHistory(EditKind.Undo, command, () => History.Undo());
        return true;
    }

    public bool Redo()
    {
        VerifyAccess();
        if (CollabHistory is { } collab)
        {
            return collab.Redo();
        }

        if (!History.CanRedo)
        {
            return false;
        }

        ICommand command = History.RedoCommands[^1];
        ChangeHistory(EditKind.Redo, command, () => History.Redo());
        return true;
    }

    /// <summary>Deshace o rehace hasta quedar con <paramref name="position"/> pasos aplicados (ver <see cref="HistoryEntry.Position"/>).</summary>
    public bool JumpToHistory(int position)
    {
        VerifyAccess();
        if (History.IsInGroup || CollabHistory is not null)
        {
            if (CollabHistory is not null)
            {
                Notify(NotificationSeverity.Informational, "Mientras colaboras", "El historial es solo de tus cambios: usa Deshacer y Rehacer. Para volver atrás en un salto, sal de la sala.");
            }

            return false;
        }

        position = Math.Clamp(position, 0, History.Count + History.RedoCount);
        if (position == History.Count)
        {
            return false;
        }

        ChangeHistory(EditKind.Jump, null, () =>
        {
            while (History.Count > position)
            {
                History.Undo();
            }

            while (History.Count < position)
            {
                History.Redo();
            }
        });
        return true;
    }

    /// <summary>Fin de un gesto que se fundía (por ejemplo, soltar un deslizador): el siguiente cambio será otro paso.</summary>
    public void BreakMerge()
    {
        VerifyAccess();
        History.BreakMerge();
    }

    /// <summary>Empieza un gesto: todo lo que se ejecute hasta <see cref="EndGesture"/> se deshace en un paso.</summary>
    public void BeginGesture(string description)
    {
        VerifyAccess();
        History.BeginGroup(description);
    }

    /// <summary>Cierra el gesto abierto; si ya se canceló (Esc), no hace nada más que cortar la fusión.</summary>
    public void EndGesture()
    {
        VerifyAccess();
        if (History.IsInGroup)
        {
            History.EndGroup();
        }

        History.BreakMerge();
        if (_playbackStale)
        {
            ReloadPlayback();
        }
    }

    /// <summary>Revierte todo lo del gesto abierto (por ejemplo, Esc mientras se arrastra).</summary>
    public void CancelGesture()
    {
        VerifyAccess();
        if (!History.IsInGroup)
        {
            return;
        }

        ChangeHistory(EditKind.GestureCancelled, null, History.CancelGroup);
    }

    public void Select(IEnumerable<string> clipIds)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(clipIds);
        _wordSelection = null;
        SetSelection([.. clipIds.Distinct(StringComparer.Ordinal)]);
    }

    public void ToggleSelection(string clipId)
    {
        VerifyAccess();
        _wordSelection = null;
        List<string> next = [.. _selection];
        if (!next.Remove(clipId))
        {
            next.Add(clipId);
        }

        SetSelection(next);
    }

    public void ClearSelection()
    {
        VerifyAccess();
        _wordSelection = null;
        SetSelection([]);
    }

    public void Play() => _playback.Play();

    public void Pause() => _playback.Pause();

    public void TogglePlayPause() => _playback.TogglePlayPause();

    public void StepFrames(int frames) => _playback.StepFrames(frames);

    /// <summary>Mueve el cursor de reproducción, dentro de la secuencia.</summary>
    public void Seek(Time position)
    {
        Time end = PlaybackDuration;
        Time at = position < Time.Zero ? Time.Zero : position > end ? end : position;
        _playback.Seek(at);
        // Un corte inmediato debe respetar el destino aunque el visor aún muestre el
        // cuadro anterior. Una confirmación atrasada no desplaza la última solicitud.
        long version = _playback.SeekVersion;
        if (!IsSourceActive && version > _transport.SeekVersion)
        {
            _pendingProgramSeek = (version, at);
        }
    }

    private void LoadPlayback(Project project, string sequenceId)
    {
        _pendingProgramSeek = null;
        _playback.Load(project, sequenceId);
    }

    /// <summary>
    /// «Ir a tiempo»: lleva el cursor a lo escrito (<see cref="TimeInput"/>), con los saltos relativos desde la posición
    /// del programa. <c>false</c> si el texto no es un tiempo; entonces no se mueve.
    /// </summary>
    public bool GoToTime(string? text)
    {
        if (!TimeInput.TryParse(text, Sequence.FrameRate, ProgramPosition, out Time target))
        {
            return false;
        }

        Seek(target);
        return true;
    }

    public void SeekToStart() => Seek(Time.Zero);

    public void SeekToEnd() => Seek(PlaybackDuration);

    /// <summary>Copia el estado que publicó el reproductor; la ventana lo llama con su temporizador.</summary>
    public void UpdateTransport(PlaybackSnapshot snapshot)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(snapshot);
        PlaybackSnapshot previous = _transport;
        if (snapshot.Equals(previous))
        {
            return;
        }

        if (_pendingProgramSeek is { } pending && snapshot.SeekVersion >= pending.Version)
        {
            _pendingProgramSeek = null;
        }

        _transport = snapshot;
        OnPropertyChanged(nameof(Transport));
        if (snapshot.Position != previous.Position)
        {
            OnPropertyChanged(nameof(Position));
            OnPropertyChanged(nameof(PositionText));
        }

        if (snapshot.Duration != previous.Duration)
        {
            OnPropertyChanged(nameof(Duration));
            RefreshDurationText();
        }

        if (snapshot.IsPlaying != previous.IsPlaying)
        {
            OnPropertyChanged(nameof(IsPlaying));
        }

        TransportChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Muestra un aviso en la ventana, con botones opcionales si se dan <paramref name="action"/> y
    /// <paramref name="secondaryAction"/>. Con <paramref name="isStale"/> el aviso caduca solo cuando deja de valer.
    /// </summary>
    public void Notify(NotificationSeverity severity, string title, string message, NotificationAction? action = null,
        NotificationAction? secondaryAction = null, Func<bool>? isStale = null)
    {
        _notice = new EditorNotification(severity, title, message, action, secondaryAction, isStale);
        _noticeStale = false;
        Notified?.Invoke(this, _notice);
    }

    /// <summary>Reevalúa la caducidad del último aviso: lo retrae al dejar de valer y lo repone al volver a valer.</summary>
    private void RefreshNotice()
    {
        if (_notice?.IsStale is not { } isStale)
        {
            return;
        }

        if (isStale())
        {
            if (!_noticeStale)
            {
                _noticeStale = true;
                NotificationRetracted?.Invoke(this, _notice);
            }
        }
        else if (_noticeStale)
        {
            _noticeStale = false;
            Notified?.Invoke(this, _notice);
        }
    }

    /// <summary>Falla si se llama fuera del hilo que creó la sesión (el de la interfaz).</summary>
    public void VerifyAccess()
    {
        if (Environment.CurrentManagedThreadId != _threadId)
        {
            throw new InvalidOperationException("EditorSession solo se usa desde el hilo de la interfaz.");
        }
    }

    /// <summary>Pistas de los proyectos nuevos; la ventana lo actualiza desde los ajustes.</summary>
    public NewProjectTracks NewProjectTracks { get; set; } = NewProjectTracks.Default;

    /// <summary>La copia del proyecto que recibe el reproductor.</summary>
    private Project PlaybackProject() => IsSourceActive && SourceMedia is { } media ? SourceProject(media) : WithPreviewOff(Project.Clone());

    /// <summary>
    /// Programa una acción para el próximo cuadro de la interfaz. Con él, los pasos de un gesto llegan al reproductor como
    /// mucho una vez por cuadro (el primero enseguida); sin él, cada uno enseguida.
    /// </summary>
    public Action<Action>? NextFrame { get; init; }

    private void ReloadPlayback()
    {
        if (History.IsInGroup && NextFrame is { } nextFrame)
        {
            if (_playbackFrame)
            {
                _playbackStale = true;
                return;
            }

            _playbackFrame = true;
            nextFrame(OnPlaybackFrame);
        }

        _playbackStale = false;
        _playback.Reload(PlaybackProject());
    }

    private void OnPlaybackFrame()
    {
        _playbackFrame = false;
        if (_playbackStale)
        {
            ReloadPlayback();
        }
    }

    /// <summary>Formato de los proyectos nuevos (Preferencias › Personalización); nulo deja 1080p a 30.</summary>
    public Settings.NewProjectFormat? NewProjectFormat { get; set; }

    private Project CreateEmptyProject()
    {
        Project project = NewProjectTracks.CreateProject(UntitledName, _ids);
        if (NewProjectFormat is { } format)
        {
            Sequence sequence = project.Sequences[0];
            (sequence.Width, sequence.Height, sequence.FrameRate) = (format.Width, format.Height, format.FrameRate);
            // Un formato elegido en Preferencias se respeta como el de una plantilla: el primer video no lo pisa.
            if (format != Settings.NewProjectFormat.Factory)
            {
                _templateProject = project;
            }
        }

        return project;
    }

    /// <summary>
    /// Cambia de proyecto: historial nuevo, selección vacía y el reproductor desde el principio. Con
    /// <paramref name="unsaved"/>, el proyecto ya no es igual a su archivo (se corrigió al abrirlo) y empieza con cambios.
    /// </summary>
    private void ReplaceProject(Project project, string sequenceId, string? filePath, string originDescription, bool unsaved = false)
    {
        History.Changed -= OnHistoryChanged;
        Project = project;
        SequenceId = sequenceId;
        _sequencePath.Clear();
        ResetSource(forget: true);
        History = new UndoStack(project);
        if (unsaved)
        {
            // Antes de suscribirse: los avisos de abajo (y el autoguardado, en ProjectOpened) ya lo ven con cambios.
            History.MarkDirty();
        }

        History.Changed += OnHistoryChanged;
        _originDescription = originDescription;
        _selection = [];
        _selectedTransition = null;
        _editVersion++;
        FilePath = filePath;
        LastSavedAt = null;
        _diskWrite = filePath is null ? Task.FromResult<DateTimeOffset?>(null) : DiskProbe.WithinAsync(() => LastWriteOf(filePath), null);
        UiTask.Run(ShowSavedAtAsync(_diskWrite));
        _previewOff.Clear();
        _playbackStale = false;
        LoadPlayback(project.Clone(), sequenceId);
        RaiseHistoryProperties();
        OnPropertyChanged(nameof(Project));
        OnPropertyChanged(nameof(ProjectName));
        ProjectOpened?.Invoke(this, EventArgs.Empty);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        HistoryChanged?.Invoke(this, EventArgs.Empty);
        RefreshNotice();
    }

    /// <summary>
    /// Cambia el historial y pone la sesión al día (<see cref="AfterEdit"/>). Si algo lanza con el cambio ya hecho (un
    /// suscriptor de <see cref="HistoryChanged"/>, por ejemplo), la sesión igual se pone al día antes de que la excepción
    /// siga: si la red de la interfaz la atiende, el reproductor, la selección y las vistas no quedan con el proyecto de
    /// antes mientras el modelo y el historial ya tienen la edición (se puede deshacer).
    /// </summary>
    private void ChangeHistory(EditKind kind, ICommand? command, Action change)
    {
        long changes = _historyChanges;
        try
        {
            change();
        }
        catch when (_historyChanges != changes)
        {
            AfterEdit(kind, command);
            throw;
        }

        AfterEdit(kind, command);
    }

    private void AfterEdit(EditKind kind, ICommand? command)
    {
        _editVersion++;
        // Un salto del historial puede borrar a la vez el compuesto abierto y el medio del visor de origen.
        // Repara la ruta antes de que SourceChanged consulte la duración del programa.
        bool leftSequence = LeaveRemovedSequences();
        bool lostSource = IsSourceActive && SourceMedia is null;
        if (lostSource)
        {
            ResetSource(forget: true);
        }

        if (leftSequence)
        {
            OnPropertyChanged(nameof(SequenceId));
            OnPropertyChanged(nameof(SequencePath));
        }

        if (leftSequence || lostSource)
        {
            _playbackStale = false;
            LoadPlayback(PlaybackProject(), PlaybackSequenceId);
        }
        else
        {
            ReloadPlayback();
        }

        try
        {
            PruneSelection();
            OnPropertyChanged(nameof(ProjectName));
        }
        finally
        {
            var args = new ProjectEditedEventArgs(kind, command);
            try
            {
                RaiseEach(ProjectEdited, handler => ((EventHandler<ProjectEditedEventArgs>)handler)(this, args));
            }
            finally
            {
                RefreshNotice();
            }
        }
    }

    // Un suscriptor que lanza no deja sin aviso a los que siguen; la primera excepción sigue su camino al final.
    private static void RaiseEach(Delegate? handlers, Action<Delegate> invoke)
    {
        if (handlers is null)
        {
            return;
        }

        System.Runtime.ExceptionServices.ExceptionDispatchInfo? first = null;
        foreach (Delegate handler in handlers.GetInvocationList())
        {
            try
            {
                invoke(handler);
            }
#pragma warning disable CA1031 // Se vuelve a lanzar después de avisar a los demás.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                first ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);
            }
        }

        first?.Throw();
    }

    private void PruneSelection()
    {
        Sequence sequence = Sequence;
        List<string> kept = _selection.FindAll(id => sequence.FindClip(id) is not null);
        if (kept.Count != _selection.Count)
        {
            SetSelection(kept);
        }
        else if (PruneTransition())
        {
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void SetSelection(List<string> selection)
    {
        bool dropTransition = _selectedTransition is not null && (selection.Count > 0 || _selection.Count == 0);
        if (selection.SequenceEqual(_selection, StringComparer.Ordinal) && !dropTransition)
        {
            return;
        }

        if (dropTransition)
        {
            _selectedTransition = null;
            OnPropertyChanged(nameof(SelectedTransitionId));
        }

        _selection = selection;
        OnPropertyChanged(nameof(SelectedClipIds));
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Aplica un cambio que viene de fuera del historial (un parche de otra persona en una sala): lo hace <paramref name="mutate"/>
    /// sobre el proyecto, queda con cambios sin guardar y el reproductor y las vistas se ponen al día como tras cualquier edición.
    /// </summary>
    internal void ApplyExternalChange(Action mutate)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(mutate);
        mutate();
        if (!History.IsInGroup)
        {
            History.MarkDirty();
        }

        AfterEdit(EditKind.External, null);
    }

    private void OnHistoryChanged(object? sender, EventArgs e)
    {
        _historyChanges++;
        try
        {
            RaiseHistoryProperties();
        }
        finally
        {
            RaiseEach(HistoryChanged, handler => ((EventHandler)handler)(this, EventArgs.Empty));
        }
    }

    /// <summary>El historial de la sala cambió sin tocar el proyecto (un paso propio confirmado o a la espera): el menú se rehace.</summary>
    internal void RefreshCollabHistory()
    {
        VerifyAccess();
        try
        {
            RaiseHistoryProperties();
        }
        finally
        {
            RaiseEach(HistoryChanged, handler => ((EventHandler)handler)(this, EventArgs.Empty));
        }
    }

    private void RaiseHistoryProperties()
    {
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(SaveStateText));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(UndoDescription));
        OnPropertyChanged(nameof(RedoDescription));
        OnPropertyChanged(nameof(IsInGesture));
        OnPropertyChanged(nameof(HistoryEntries));
    }

    private void BeginBusy()
    {
        if (_busy++ == 0)
        {
            try
            {
                OnPropertyChanged(nameof(IsBusy));
            }
            catch
            {
                _busy--;
                throw;
            }
        }
    }

    private void EndBusy()
    {
        if (--_busy == 0)
        {
            OnPropertyChanged(nameof(IsBusy));
        }
    }
}

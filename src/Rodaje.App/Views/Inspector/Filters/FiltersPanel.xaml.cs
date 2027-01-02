using System.Collections.ObjectModel;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Rodaje.App.Services;
using Rodaje.App.Services.Crashes;
using Rodaje.App.Services.Effects;
using Rodaje.App.Services.Inspector;
using Rodaje.App.Services.Settings;
using Rodaje.App.Services.Titles;
using Rodaje.App.Shell;
using Rodaje.App.Views.Inspector.Properties;
using Rodaje.Core.Commands;
using Rodaje.Core.Effects;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;
using Rodaje.Packages;
using Rodaje.Render.Effects;

namespace Rodaje.App.Views.Inspector.Filters;

/// <summary>Un efecto de la pila tal como se muestra.</summary>
internal sealed partial class FilterItem : IEquatable<FilterItem>
{
    public FilterItem(EffectInstance effect, EffectSupport support, int index, int count, bool previewOff = false,
        EffectCostEstimate? cost = null, bool reorderable = true)
    {
        EffectId = effect.Id;
        Name = EffectCatalog.DisplayName(effect.Type);
        IsEnabled = effect.Enabled;
        IsDisabled = !effect.Enabled;
        EnabledGlyph = effect.Enabled ? "" : "";
        EnabledTip = (effect.Enabled ? "Desactivar «" : "Activar «") + Name + "»";
        TextOpacity = effect.Enabled ? 1 : 0.5;
        Note = support switch
        {
            EffectSupport.Pending => "Todavía no se aplica",
            EffectSupport.Shadowed => effect.Type == BuiltInEffects.Blend
                ? "Solo se aplica el primer modo de mezcla activo"
                : "Solo se aplica la primera transformación activa",
            EffectSupport.Unknown => "De un complemento que no está: se conserva sin aplicarse",
            _ when effect.Type == BuiltInEffects.Blend => EffectUi.BlendModeName(
                effect.Options.GetValueOrDefault(BuiltInEffects.BlendOptions.Mode, "normal")),
            _ => "",
        };
        NoteVisibility = Note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        CanMoveUp = reorderable && index > 0;
        CanMoveDown = reorderable && index < count - 1;
        IsPreviewOff = previewOff;
        bool image = cost is { Milliseconds: > 0 };
        CompareVisibility = image && effect.Enabled ? Visibility.Visible : Visibility.Collapsed;
        CostVisibility = image ? Visibility.Visible : Visibility.Collapsed;
        HandleVisibility = reorderable ? Visibility.Visible : Visibility.Collapsed;
        if (cost is { } c)
        {
            CostGlyph = c.Level switch
            {
                CostLevel.High => "●●●",
                CostLevel.Medium => "●●○",
                _ => "●○○",
            };
            string level = c.Level switch
            {
                CostLevel.High => "alto",
                CostLevel.Medium => "medio",
                _ => "bajo",
            };
            CostTip = string.Create(Services.Format.SpanishNumbers.Format,
                $"Costo {level}: unos {c.Milliseconds:0.00} ms de GPU por fotograma en la resolución de la secuencia (medido en una RTX 3050).");
            CostBrush = Theme.ThemeResources.Brush(c.Level == CostLevel.High ? "KeyframeBrush" : "TextMutedBrush");
        }
    }

    public bool IsPreviewOff { get; }

    public Visibility CompareVisibility { get; }

    public Visibility CostVisibility { get; }

    public Visibility HandleVisibility { get; }

    public string CostGlyph { get; } = "";

    public string CostTip { get; } = "";

    public Microsoft.UI.Xaml.Media.Brush? CostBrush { get; }

    public string EffectId { get; }

    public string Name { get; }

    public override string ToString() => Name;

    public bool IsEnabled { get; }

    public bool IsDisabled { get; }

    public string EnabledGlyph { get; }

    public string EnabledTip { get; }

    public double TextOpacity { get; }

    public string Note { get; }

    public Visibility NoteVisibility { get; }

    public bool CanMoveUp { get; }

    public bool CanMoveDown { get; }

    public bool Equals(FilterItem? other) =>
        other is not null && EffectId == other.EffectId && Name == other.Name && IsEnabled == other.IsEnabled
        && Note == other.Note && CanMoveUp == other.CanMoveUp && CanMoveDown == other.CanMoveDown
        && IsPreviewOff == other.IsPreviewOff && CostGlyph == other.CostGlyph && CostTip == other.CostTip
        && HandleVisibility == other.HandleVisibility;

    public override bool Equals(object? obj) => Equals(obj as FilterItem);

    public override int GetHashCode() => HashCode.Combine(EffectId, IsEnabled, Note, CanMoveUp, CanMoveDown);
}

/// <summary>
/// Pila de filtros del clip seleccionado y los parámetros del filtro elegido. Todo cambio es un comando deshacible;
/// restablecer y quitar keyframes avisan como en Propiedades (D-024).
/// </summary>
internal sealed partial class FiltersPanel : UserControl, IEditorView
{

    private readonly List<ParameterRow> _rows = [];
    /// <summary>Lo que muestra ahora el desplegable de LUT (nulo: «Cargar .cube…»; ver <see cref="ComboBoxChoices"/>).</summary>
    private ChoiceList<string?> _lutValues = new();
    private EditorServices? _services;
    private ClipPropertyEditor? _editor;
    private string? _clipId;
    private TrackKind _kind;
    private IReadOnlyList<EffectDescriptor> _addable = [];
    private string? _effectId;
    private string? _rowsType;
    private ParameterSpec.Context _rowsContext;
    private (PackageScan Scan, string Current)? _lutShown;
    private ParameterRow? _dragRow;
    private Time _shownPosition;
    private bool _updating;
    private readonly ClosedListRetry _lutRetry = new();

    public FiltersPanel()
    {
        InitializeComponent();
        LutBox.RetryWhenClosed(_lutRetry, Refresh);
        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
        {
            PublishCropEditing();
            if (Visibility == Visibility.Visible)
            {
                QueuePresetRefresh();
            }
            else
            {
                SetMaskView(false);
            }
        });
        Wheels.WheelChanged += OnWheelChanged;
        CurveEditor.CurveChanged += OnCurveChanged;
    }

    public ObservableCollection<FilterItem> Items { get; } = [];

    public void Attach(EditorServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        StackSection.Remember(services.Settings);
        EditorSession session = services.Session;
        _editor = new ClipPropertyEditor(session);
        session.SelectionChanged += (_, _) => Refresh();
        session.ProjectEdited += (_, _) => Refresh();
        session.ProjectOpened += (_, _) => Refresh();
        session.TransportChanged += (_, _) =>
        {
            if (session.Position != _shownPosition && Details.Visibility == Visibility.Visible && Visibility == Visibility.Visible)
            {
                Refresh();
            }
        };
        services.Packages.Changed += (_, _) =>
        {
            Refresh();
            QueuePresetRefresh();
        };
        session.PreviewOffChanged += (_, _) => Refresh();
        PresetsSection.Remember(services.Settings);

        Refresh();
        Bindings.Update();
    }

    private (Track Track, Clip Clip)? Target() => _services is null ? null : InspectorTargets.First(_services.Session);

    /// <summary>Los seleccionados del mismo tipo de pista que el primero: los filtros de video no van a clips de audio ni al revés.</summary>
    private List<(Track Track, Clip Clip)> Targets() =>
        _services is not null && Target() is { } first ? InspectorTargets.Selected(_services.Session, t => t.Track.Kind == first.Track.Kind) : [];

    /// <summary>El filtro <paramref name="effectId"/> del clip de ahora y su equivalente (mismo id o mismo tipo) en los demás seleccionados.</summary>
    private List<(Clip Clip, string EffectId)> SameFilter(string effectId)
    {
        var list = new List<(Clip Clip, string EffectId)>();
        if (CurrentClip()?.Effects.Find(e => e.Id == effectId) is not { } primary)
        {
            return list;
        }

        foreach ((Track _, Clip clip) in Targets())
        {
            if (InspectorTargets.Equivalent(clip, effectId, primary.Type) is { } found)
            {
                list.Add((clip, found.Id));
            }
        }

        return list;
    }

    /// <summary>Un comando por clip seleccionado sobre su filtro equivalente, como un solo paso del historial.</summary>
    private bool RunOnSameFilter(string effectId, Func<string, string, string, ICommand> command) =>
        _services is { } services
        && InspectorTargets.AsOneStep(SameFilter(effectId).ConvertAll(t => command(services.Session.SequenceId, t.Clip.Id, t.EffectId))) is { } step
        && services.Session.Execute(step);

    private List<(Clip Clip, string? EffectId)> EditingTargets(string type)
    {
        var targets = Targets();
        if (targets.Count <= 1)
        {
            return Editing() is { } target ? [(target.Clip, (string?)target.EffectId)] : [];
        }

        var list = new List<(Clip Clip, string? EffectId)>();
        foreach ((Track _, Clip clip) in targets)
        {
            if (InspectorTargets.Equivalent(clip, _effectId, type) is { } found)
            {
                list.Add((clip, found.Id));
            }
        }

        return list;
    }

    private Clip? CurrentClip() =>
        _clipId is not null && _services?.Session.Sequence.FindClip(_clipId) is { } found ? found.Clip : null;

    private void Refresh()
    {
        if (_services is null || _editor is null)
        {
            return;
        }

        EditorSession session = _services.Session;
        (Track Track, Clip Clip)? target = Target();
        bool any = target is not null;
        EmptyText.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        Header.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        List.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        if (target is not { } found)
        {
            FinishChanges();
            LeaveClip();
            _clipId = null;
            _effectId = null;
            Items.Clear();
            NoFiltersText.Visibility = Visibility.Collapsed;
            Details.Visibility = Visibility.Collapsed;
            PublishCropEditing();
            return;
        }

        (Track track, Clip clip) = found;
        if (clip.Id != _clipId)
        {
            FinishChanges();
            _effectId = null;
            LeaveClip();
            QueuePresetRefresh();
        }

        _clipId = clip.Id;
        _shownPosition = session.Position;
        var targets = Targets();
        bool multi = targets.Count > 1;
        TrackKind commonKind = targets.All(t => t.Track.Kind == TrackKind.Audio) ? TrackKind.Audio : TrackKind.Video;
        ClipTitle.Text = multi ? $"{targets.Count} clips seleccionados" : ClipLabels.Name(session.Project, clip, "Clip");
        TransformHeaderButton.Visibility = !multi && clip.Effects.Any(effect => effect.Type == BuiltInEffects.Transform)
            ? Visibility.Visible
            : Visibility.Collapsed;
        ToolTipService.SetToolTip(ClipTitle, ClipTitle.Text);
        TitleNote.Visibility = !multi && clip.Generator is not null ? Visibility.Visible : Visibility.Collapsed;
        if (_kind != commonKind || _addable.Count == 0)
        {
            _kind = commonKind;
            _addable = EffectCatalog.For(commonKind);
            _updating = true;
            AddBox.Items.Clear();
            foreach (EffectDescriptor descriptor in _addable)
            {
                AddBox.Items.Add(descriptor.Name);
            }

            AddBox.SelectedIndex = -1;
            _updating = false;
        }

        ShowList(track, clip);
        ShowDetails(clip);
    }

    private void ShowList(Track track, Clip clip)
    {
        var targets = Targets();
        bool multi = targets.Count > 1;
        var next = new List<FilterItem>(clip.Effects.Count);
        for (int i = 0; i < clip.Effects.Count; i++)
        {
            EffectInstance effect = clip.Effects[i];
            if (Shows(effect))
            {
                if (multi && !targets.All(t => t.Clip.Effects.Any(e => e.Type == effect.Type && Shows(e))))
                {
                    continue;
                }

                next.Add(new FilterItem(effect, EffectCatalog.Support(clip, effect, track.Kind), i, clip.Effects.Count,
                    _services!.Session.IsPreviewOff(effect.Id), track.Kind == TrackKind.Video ? Cost(effect) : null, reorderable: !multi));
            }
        }

        if (_effectId is null || !clip.Effects.Exists(e => e.Id == _effectId && Shows(e)))
        {
            _effectId = next.Count > 0 ? next[0].EffectId : null;
        }

        _updating = true;
        // Arrastrar un deslizador edita el proyecto en cada paso: solo se rehace la lista si cambió.
        if (next.Count != Items.Count || !next.Zip(Items).All(p => p.First.Equals(p.Second)))
        {
            Items.Clear();
            foreach (FilterItem item in next)
            {
                Items.Add(item);
            }
        }

        List.SelectedItem = Items.FirstOrDefault(i => i.EffectId == _effectId);
        List.CanReorderItems = !multi;
        _updating = false;
        NoFiltersText.Visibility = next.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        int active = next.Count(i => i.IsEnabled);
        StackSection.Summary = next.Count switch
        {
            0 => "ninguno",
            1 => active == 1 ? "1 filtro" : "1 filtro, desactivado",
            _ => active == next.Count ? $"{next.Count} filtros" : $"{next.Count} filtros, {active} activos",
        };
    }

    private void ShowDetails(Clip clip)
    {
        EffectInstance? effect = _effectId is null ? null : clip.Effects.Find(e => e.Id == _effectId);
        PublishCropEditing();
        if (effect is null || _editor is not { } editor || _services is null)
        {
            Details.Visibility = Visibility.Collapsed;
            return;
        }

        Details.Visibility = Visibility.Visible;
        DetailsSection.Title = EffectUi.Name(effect.Type);
        EffectDefinition? definition = EffectRegistry.Find(effect.Type);
        Sequence sequence = _services.Session.Sequence;
        var context = new ParameterSpec.Context(sequence.Width, sequence.Height, clip.Duration.ToSeconds());
        if (_rowsType != effect.Type || _rowsContext != context)
        {
            BuildRows(effect.Type, context);
        }

        bool inside = editor.IsPlayheadInside(clip);
        int keyframes = 0;
        var editingTargets = EditingTargets(effect.Type);
        bool multi = editingTargets.Count > 1;
        foreach (ParameterRow row in _rows)
        {
            ParameterState state = editor.Read(clip, effect.Type, row.Spec.Name, row.Spec.DefaultValue, effect.Id);
            keyframes += state.KeyframeCount;
            bool mixed = multi && editor.IsMixed(editingTargets, effect.Type, row.Spec.Name, row.Spec.DefaultValue);
            row.Show(state, inside, mixed);
        }

        DetailsSection.KeyframeSummary = keyframes == 0 ? "" : KeyframeDialog.Count(keyframes);
        ResetAllButton.Visibility = _rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ResetAllButton.IsEnabled = multi
            ? ClipPropertyEditor.CanReset(editingTargets, effect.Type, Defaults())
            : ClipPropertyEditor.CanReset(clip, effect.Type, Defaults(), effect.Id);

        string note = definition switch
        {
            null => "Este filtro es de un complemento que no está instalado: se conserva en el proyecto sin aplicarse.",
            { Stage: EffectStage.Deferred } => "Se guarda con el proyecto; el motor todavía no lo aplica.",
            { Type: BuiltInEffects.Blend } => "El modo se elige en Propiedades, sección «Opacidad y mezcla».",
            _ => "",
        };
        if (effect.Options.TryGetValue(BuiltInEffects.CommonOptions.Source, out string? source))
        {
            note = (note + " Copiado de «" + LutReference.DisplayName(source, _services.Packages.Installed) + "».").Trim();
        }

        if (!effect.Enabled)
        {
            note = ("Está desactivado: los cambios se guardan pero no se ven. " + note).Trim();
        }

        note = KeyframeHint.Prepend(note, inside, keyframes > 0);
        DetailsNote.Text = note;
        DetailsNote.Visibility = note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowLut(effect);
        ShowImageOptions(clip, effect);
        ShowChoices(effect);
        ShowColorTools(clip, effect);
        ShowRowVisibility(effect);
    }

    /// <summary>Las máscaras tienen su pestaña: aquí no se listan.</summary>
    private void OnEditTransformClick(object sender, RoutedEventArgs e) => _services?.Session.RequestPropertiesPanel();

    private static bool Shows(EffectInstance effect) => effect.Type is not (BuiltInEffects.Mask or BuiltInEffects.Track or BuiltInEffects.Transform or BuiltInEffects.Blend);

    private void BuildRows(string type, ParameterSpec.Context context)
    {
        FinishChanges();
        ParameterRows.Children.Clear();
        _rows.Clear();
        foreach (ParameterSpec spec in ParameterSpec.ForEffect(type, context).Where(s => !HidesRow(type, s.Name)))
        {
            var row = new ParameterRow();
            row.Configure(spec);
            row.Changing += OnRowChanging;
            row.ChangeEnded += OnRowChangeEnded;
            row.Committed += OnRowCommitted;
            row.KeyframeToggled += OnRowKeyframeToggled;
            row.NavigateRequested += OnRowNavigate;
            row.InterpolationChosen += OnRowInterpolation;
            row.ResetRequested += OnRowReset;
            row.KeyframesClearRequested += OnRowClearKeyframes;
            _rows.Add(row);
            ParameterRows.Children.Add(row);
        }

        if (type == BuiltInEffects.Compressor)
        {
            // El compresor tiene su propia pestaña, con curva, medidores, escucha y sidechain.
            var open = new Button { Content = "Abrir en Dinámica", Margin = new Thickness(12, 4, 12, 4) };
            open.Click += (_, _) =>
            {
                if (_services is not null && _clipId is not null)
                {
                    _services.Session.ShowDynamics(new Services.Audio.DynamicsOwner(Services.Audio.DynamicsOwnerKind.Clip, _clipId));
                }
            };
            ParameterRows.Children.Add(open);
        }

        _rowsType = type;
        _rowsContext = context;
        BuildChoices(type);
    }

    private void ShowLut(EffectInstance effect)
    {
        if (effect.Type != BuiltInEffects.Color || _services is null)
        {
            LutRow.Visibility = Visibility.Collapsed;
            _lutShown = null;
            return;
        }

        LutRow.Visibility = Visibility.Visible;
        PackageScan installed = _services.Packages.Installed;
        string current = effect.Options.GetValueOrDefault(BuiltInEffects.ColorOptions.Lut, "");
        if (_lutShown is { } shown && ReferenceEquals(shown.Scan, installed) && shown.Current == current)
        {
            return;
        }

        // Con la lista abierta no se toca: el próximo refresco la pone al día.
        if (_lutRetry.Defer(LutBox.IsDropDownOpen))
        {
            return;
        }

        _lutShown = (installed, current);
        (ChoiceList<string?> luts, int selected) = LutChoices.Build(installed, current);
        _updating = true;
        _lutValues = ComboBoxChoices.Show(LutBox, _lutValues, luts, selected);
        _updating = false;
    }

    private IEnumerable<(string Name, double DefaultValue)> Defaults() => _rows.Select(r => (r.Spec.Name, r.Spec.DefaultValue));

    private void FinishChanges()
    {
        foreach (ParameterRow row in _rows)
        {
            row.FinishChange();
        }
    }

    private void Run(Func<string, string, ICommand> command)
    {
        if (_services is not null && _clipId is not null)
        {
            _services.Session.Execute(command(_services.Session.SequenceId, _clipId));
        }
    }

    private int IndexOf(string effectId) => CurrentClip()?.Effects.FindIndex(e => e.Id == effectId) ?? -1;

    private void OnAddSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || AddBox.SelectedIndex < 0 || _services is null || _clipId is null)
        {
            return;
        }

        string type = _addable[AddBox.SelectedIndex].Type;
        // Volver a «Añadir» y refrescar el panel (que puede rehacer este desplegable) van después del evento: tocar el
        // desplegable dentro de su propio SelectionChanged lo rompe (tarea 91).
        DispatcherQueue.RunAfterEvent(() => AddEffect(type));
    }

    private void AddEffect(string type)
    {
        _updating = true;
        AddBox.SelectedIndex = -1;
        _updating = false;
        if (_services is null)
        {
            return;
        }

        var targets = Targets();
        if (targets.Count == 0)
        {
            return;
        }

        if (targets.Count > 1)
        {
            var command = Edits.AddEffectOnClips(_services.Session.SequenceId, targets.Select(t => t.Clip.Id), type);
            if (_services.Session.Execute(command))
            {
                if (command.CreatedIds.Count > 0)
                {
                    _effectId = command.CreatedIds[0];
                }
                Refresh();
            }
            return;
        }

        if (_clipId is null)
        {
            return;
        }

        var singleCmd = Edits.AddEffect(_services.Session.SequenceId, _clipId, type);
        if (_services.Session.Execute(singleCmd))
        {
            _effectId = singleCmd.CreatedIds[0];
            Refresh();
        }
    }

    private void OnLutSelected(object sender, SelectionChangedEventArgs e)
    {
        // Elegir edita y refresca el panel, que puede rehacer este desplegable (y «Cargar .cube…» abre un diálogo): va después
        // del evento.
        DispatcherQueue.Choose(_lutValues, LutBox.SelectedIndex, _updating, value =>
            _effectId is not { } effectId || _services is null ? null : () => ChooseLut(effectId, value));
    }

    private void ChooseLut(string effectId, string? value)
    {
        if (_effectId != effectId || _clipId is null || _services is null)
        {
            return;
        }

        if (value is null)
        {
            _lutShown = null;
            string? path = PickCube();
            if (path is null)
            {
                Refresh();
                return;
            }

            value = LutReference.ForFile(path);
        }

        if (!RunOnSameFilter(effectId, (sequence, clip, effect) => EffectCommands.SetLut(sequence, clip, effect, value)))
        {
            _lutShown = null;
            Refresh();
        }
    }

    private string? PickCube()
    {
        nint owner = XamlRoot?.ContentIslandEnvironment is { } environment ? Win32Interop.GetWindowFromWindowId(environment.AppWindowId) : 0;
        string? folder = _services is { } services
            ? FileDialogFolderPolicy.OpenFolder(services.Settings.Current)
            : Services.AppDataPaths.UserFolder(Environment.SpecialFolder.MyDocuments);
        try
        {
            IReadOnlyList<string> picked = FileDialogs.Open(owner, "Cargar LUT", multiple: false, folder, ("Tablas de color", "*.cube"), FileDialogs.AllFilter);
            if (_services is { } current && picked.Count > 0)
            {
                FileDialogFolderPolicy.RememberOpen(current.Settings.Current, picked[0]);
            }
            return picked.Count > 0 ? picked[0] : null;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            _services?.Session.Notify(NotificationSeverity.Error, "No se pudo abrir el selector de archivos", ex.Message);
            return null;
        }
    }

    private void OnListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Delete || e.Handled || List.SelectedItem is not FilterItem item
            || (XamlRoot is { } root && FocusManager.GetFocusedElement(root) is TextBox or RichEditBox or PasswordBox))
        {
            return;
        }

        string id = item.EffectId;
        e.Handled = true;
        DispatcherQueue.RunAfterEvent(() => Remove(id));
    }

    private void OnListSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || List.SelectedItem is not FilterItem item || item.EffectId == _effectId)
        {
            return;
        }

        FinishChanges();
        _effectId = item.EffectId;
        if (CurrentClip() is { } clip)
        {
            ShowDetails(clip);
        }
    }

    // Los botones y el menú de una fila editan y la lista se rehace (quita la fila del botón): después del clic (tarea 91).
    private void OnEnabledClick(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string effectId } toggle)
        {
            bool enabled = toggle.IsChecked != true;
            DispatcherQueue.RunAfterEvent(() => SetEnabled(toggle, effectId, enabled));
        }
    }

    private void SetEnabled(ToggleButton toggle, string effectId, bool enabled)
    {
        if (!RunOnSameFilter(effectId, (sequence, clip, effect) => Edits.SetEffectEnabled(sequence, clip, effect, enabled)))
        {
            // Falló (pista bloqueada): la fila no se rehace si el modelo no cambió.
            toggle.IsChecked = enabled;
        }
    }

    private void OnMoveUpClick(object sender, RoutedEventArgs e) => DispatcherQueue.RunAfterEvent(() => Move(sender, -1));

    private void OnMoveDownClick(object sender, RoutedEventArgs e) => DispatcherQueue.RunAfterEvent(() => Move(sender, 1));

    private void Move(object sender, int delta)
    {
        if (sender is FrameworkElement { Tag: string effectId } && IndexOf(effectId) is int index and >= 0)
        {
            Run((sequence, clip) => Edits.MoveEffect(sequence, clip, effectId, index + delta));
        }
    }

    private void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
        {
            DispatcherQueue.RunAfterEvent(() => Remove(id));
        }
    }

    private void Remove(string effectId)
    {
        int index = Items.ToList().FindIndex(i => i.EffectId == effectId);
        if (Targets().Count > 1 && _services is not null && SameFilter(effectId) is { Count: > 0 } toRemove)
        {
            _services.Session.Execute(Edits.RemoveEffectFromClips(_services.Session.SequenceId, toRemove.ConvertAll(t => (t.Clip.Id, t.EffectId))));
            Refresh();
        }
        else
        {
            Run((sequence, clip) => Edits.RemoveEffect(sequence, clip, effectId));
        }

        if (index >= 0 && Items.Count > 0)
        {
            List.SelectedIndex = Math.Min(index, Items.Count - 1);
        }
    }

    // La lista ya movió la fila; se pasa al modelo con un comando y la lista se rehace desde ahí, después del evento.
    private void OnDragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        if (args.Items.Count == 1 && args.Items[0] is FilterItem item)
        {
            int target = Items.IndexOf(item);
            DispatcherQueue.RunAfterEvent(() => Reorder(item, target));
        }
    }

    private void Reorder(FilterItem item, int target)
    {
        if (target >= 0 && target != IndexOf(item.EffectId))
        {
            Run((sequence, clip) => Edits.MoveEffect(sequence, clip, item.EffectId, target));
        }
        else
        {
            Refresh();
        }
    }

    private (Clip Clip, string Type, string EffectId)? Editing() =>
        CurrentClip() is { } clip && _effectId is { } id && clip.Effects.Find(e => e.Id == id) is { } effect
            ? (clip, effect.Type, id)
            : null;

    private void OnRowChanging(object? sender, double value)
    {
        if (sender is not ParameterRow row || _editor is not { } editor || Editing() is not { } target)
        {
            return;
        }

        if (!ReferenceEquals(_dragRow, row) || !editor.IsDragging)
        {
            _dragRow = row;
            var targets = EditingTargets(target.Type);
            if (targets.Count > 1)
            {
                editor.BeginChange(targets, target.Type, row.Spec.Name, row.Spec.Description);
            }
            else
            {
                editor.BeginChange(target.Clip, target.Type, row.Spec.Name, row.Spec.Description, target.EffectId);
            }
        }

        editor.Change(value);
    }

    private void OnRowChangeEnded(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(sender, _dragRow))
        {
            return;
        }

        _dragRow = null;
        _editor?.EndChange();
        Refresh();
    }

    private void OnRowCommitted(object? sender, double value)
    {
        if (sender is ParameterRow row && _editor is { } editor && Editing() is { } target)
        {
            var targets = EditingTargets(target.Type);
            if (targets.Count > 1)
            {
                editor.SetValue(targets, target.Type, row.Spec.Name, value, row.Spec.Description);
            }
            else
            {
                editor.SetValue(target.Clip, target.Type, row.Spec.Name, value, row.Spec.Description, target.EffectId);
            }
        }
    }

    private void OnRowKeyframeToggled(object? sender, EventArgs e)
    {
        if (sender is ParameterRow row && _editor is { } editor && Editing() is { } target)
        {
            editor.ToggleKeyframe(target.Clip, target.Type, row.Spec.Name, row.Spec.DefaultValue, target.EffectId);
        }
    }

    private void OnRowNavigate(object? sender, int direction)
    {
        if (sender is ParameterRow row && _editor is { } editor && Editing() is { } target)
        {
            editor.GoToKeyframe(target.Clip, target.Type, row.Spec.Name, direction, target.EffectId);
        }
    }

    private void OnRowInterpolation(object? sender, Interpolation interpolation)
    {
        if (sender is ParameterRow row && _editor is { } editor && Editing() is { } target)
        {
            editor.SetInterpolation(target.Clip, target.Type, row.Spec.Name, interpolation, target.EffectId);
        }
    }

    private void OnRowReset(object? sender, EventArgs e) => UiTask.Run(OnRowResetAsync(sender, e));

    private async Task OnRowResetAsync(object? sender, EventArgs e)
    {
        if (sender is ParameterRow row && _editor is { } editor && Editing() is { } target)
        {
            _dragRow = null;
            var targets = EditingTargets(target.Type);
            if (targets.Count > 1)
            {
                await editor.ResetAsync(targets, target.Type, [(row.Spec.Name, row.Spec.DefaultValue)], row.Spec.ResetDescription,
                    KeyframeDialog.ForReset(XamlRoot, row.Spec.Label));
            }
            else
            {
                await editor.ResetAsync(target.Clip, target.Type, [(row.Spec.Name, row.Spec.DefaultValue)], row.Spec.ResetDescription,
                    KeyframeDialog.ForReset(XamlRoot, row.Spec.Label), target.EffectId);
            }
        }
    }

    private void OnRowClearKeyframes(object? sender, EventArgs e) => UiTask.Run(OnRowClearKeyframesAsync(sender, e));

    private async Task OnRowClearKeyframesAsync(object? sender, EventArgs e)
    {
        if (sender is ParameterRow row && _editor is { } editor && Editing() is { } target)
        {
            _dragRow = null;
            string label = row.Spec.Label;
            await editor.ClearKeyframesAsync(target.Clip, target.Type, row.Spec.Name,
                "Quitar keyframes de " + char.ToLowerInvariant(label[0]) + label[1..], KeyframeDialog.ForClear(XamlRoot, label), target.EffectId);
        }
    }

    private void OnResetAllClick(object sender, RoutedEventArgs e) => UiTask.Run(OnResetAllClickAsync(sender, e));

    private async Task OnResetAllClickAsync(object sender, RoutedEventArgs e)
    {
        if (_editor is not { } editor || Editing() is not { } target)
        {
            return;
        }

        FinishChanges();
        _dragRow = null;
        string name = EffectUi.Name(target.Type);
        var targets = EditingTargets(target.Type);
        if (targets.Count > 1)
        {
            await editor.ResetAsync(targets, target.Type, [.. Defaults()], "Restablecer " + name,
                KeyframeDialog.ForResetAll(XamlRoot, "«" + name + "»"));
        }
        else
        {
            await editor.ResetAsync(target.Clip, target.Type, [.. Defaults()], "Restablecer " + name,
                KeyframeDialog.ForResetAll(XamlRoot, "«" + name + "»"), target.EffectId);
        }
    }
}

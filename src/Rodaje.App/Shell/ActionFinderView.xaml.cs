using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Rodaje.App.Services;
using Rodaje.App.Services.Shortcuts;
using Rodaje.App.Views.Inspector;
using Rodaje.Engine.Presentation;
using Windows.System;

namespace Rodaje.App.Shell;

internal sealed partial class ActionResult
{
    public ActionResult(ShortcutAction action, string keys, bool pinned)
    {
        Id = action.Id;
        Label = action.Label;
        Detail = action.Description.Length == 0 ? action.Group : $"{action.Group} · {action.Description}";
        Keys = keys;
        PinVisibility = pinned ? Visibility.Visible : Visibility.Collapsed;
    }

    public ActionResult(ProjectHit hit)
    {
        Hit = hit;
        Id = hit.Id;
        Label = hit.Label;
        Detail = hit.Detail;
        Keys = hit.At is { } at ? Timecode.Format(at) : "";
        PinVisibility = Visibility.Collapsed;
    }

    public string Id { get; }
    public string Label { get; }

    public override string ToString() => Label;
    public string Detail { get; }
    public ProjectHit? Hit { get; }
    public Visibility KeyVisibility => Keys.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    public string Hint => $"{Label}\n{Detail}";
    public string Keys { get; }
    public Visibility PinVisibility { get; }
}

internal sealed partial class ActionFinderView : UserControl
{
    private readonly ShortcutRegistry _registry;
    private readonly ActionFinder _finder;
    private readonly IReadOnlyList<string> _recent;
    private readonly List<string> _pinned;
    private readonly Func<ProjectFinder> _createIndex;
    private ProjectFinder? _index;
    private IReadOnlyList<ProjectHit> _hits = [];
    private const int PageSize = 60;
    private int _start;

    public ActionFinderView(ShortcutRegistry registry, IReadOnlyList<string> recent, IReadOnlyList<string> pinned, Func<ProjectFinder> createIndex)
    {
        _registry = registry;
        _finder = new ActionFinder(registry);
        _recent = recent;
        _pinned = [.. pinned];
        _createIndex = createIndex;
        InitializeComponent();
        Refresh();
        Loaded += (_, _) =>
        {
            if (XamlRoot is not { } root) return;
            LayoutRoot.Height = Math.Clamp(root.Size.Height - 210, 160, 438);
            LayoutRoot.Width = Math.Clamp(root.Size.Width - 112, 240, 480);
            Query.Focus(FocusState.Programmatic);
        };
    }

    public event EventHandler<ActionResult>? Chosen;
    public event EventHandler<string>? TitleChanged;

    public IReadOnlyList<string> Pinned => _pinned;

    private void OnQueryChanged(object sender, TextChangedEventArgs args) => Refresh();

    private void OnModeChanged(object sender, RoutedEventArgs args) => SetProjectMode(ProjectMode.IsChecked == true);

    internal void SetProjectMode(bool project)
    {
        ProjectMode.IsChecked = project;
        TitleChanged?.Invoke(this, project ? "Buscar en el proyecto" : "Buscar acciones");
        Query.PlaceholderText = project ? "Clips, texto, notas, marcas o medios" : "Acciones y ajustes, por ejemplo «proxies»";
        PinAction.Visibility = project ? Visibility.Collapsed : Visibility.Visible;
        Refresh();
        Query.Focus(FocusState.Programmatic);
        Query.SelectAll();
    }

    private void Refresh(string? keepSelected = null)
    {
        if (Results is null) return;
        if (ProjectMode?.IsChecked == true)
        {
            _index ??= _createIndex();
            _hits = _index.Find(Query.Text);
            ShowPage(0);
            return;
        }
        Pages.Visibility = Visibility.Collapsed;
        Hints.Text = "↑ ↓  Elegir     Intro  Ejecutar     Esc  Cerrar";
        var rows = new List<ActionResult>();
        foreach (ShortcutAction action in _finder.Find(Query.Text, _recent, _pinned))
        {
            rows.Add(new ActionResult(action, _registry.GetKeyText(action.Id), _pinned.Contains(action.Id)));
        }
        Results.ItemsSource = rows;
        Empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (rows.Count > 0) SelectRow(keepSelected is null ? 0 : Math.Max(0, rows.FindIndex(r => r.Id == keepSelected)));
        UpdatePin();
    }

    private void OnNextPage(object sender, RoutedEventArgs e) => ShowPage(_start + PageSize);
    private void OnPreviousPage(object sender, RoutedEventArgs e) => ShowPage(_start - PageSize);

    private void ShowPage(int start)
    {
        _start = Math.Max(0, start);
        var rows = _hits.Skip(_start).Take(PageSize).Select(h => new ActionResult(h)).ToList();
        Results.ItemsSource = rows;
        Empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (rows.Count > 0) SelectRow(0);
        Pages.Visibility = _hits.Count > PageSize ? Visibility.Visible : Visibility.Collapsed;
        Previous.IsEnabled = _start > 0;
        Next.IsEnabled = _start + rows.Count < _hits.Count;
        Hints.Text = rows.Count == 0 ? "Ctrl+F  Volver a acciones" : $"{_start + 1}–{_start + rows.Count} de {_hits.Count}     Intro  Ir al resultado";
    }

    private void OnResultChanged(object sender, SelectionChangedEventArgs args) => DispatcherQueue.RunAfterEvent(UpdatePin);

    private void UpdatePin()
    {
        if (PinAction is null || PinLabel is null) return;
        var row = Results.SelectedItem as ActionResult;
        PinAction.IsEnabled = row is { Hit: null };
        PinLabel.Text = row?.PinVisibility == Visibility.Visible ? "Desfijar" : "Fijar";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(PinAction, $"{PinLabel.Text} {row?.Label}".TrimEnd());
    }

    private void OnPreviewKey(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key is not (VirtualKey.D or VirtualKey.F) || KeyboardShortcutHost.CurrentModifiers() != KeyModifiers.Control) return;
        args.Handled = true;
        if (args.KeyStatus.WasKeyDown) return;
        if (args.Key == VirtualKey.F) SetProjectMode(ProjectMode.IsChecked != true);
        else TogglePin();
    }

    private void OnPinAction(object sender, RoutedEventArgs args) => TogglePin();

    internal void TogglePin()
    {
        if (Results.SelectedItem is not ActionResult { Hit: null } row) return;
        if (!_pinned.Remove(row.Id)) _pinned.Insert(0, row.Id);
        Refresh(row.Id);
        Query.Focus(FocusState.Programmatic);
    }

    private void SelectRow(int index)
    {
        Results.SelectedIndex = index;
        Results.ScrollIntoView(Results.SelectedItem);
    }

    private void OnQueryKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key is not (VirtualKey.Up or VirtualKey.Down or VirtualKey.Enter)) return;
        args.Handled = true;
        if (Results.Items.Count == 0) return;
        if (args.Key == VirtualKey.Enter)
        {
            if (Results.SelectedItem is ActionResult row) Chosen?.Invoke(this, row);
            return;
        }
        int delta = args.Key == VirtualKey.Up ? -1 : 1;
        SelectRow(Math.Clamp(Results.SelectedIndex + delta, 0, Results.Items.Count - 1));
    }

    private void OnResultClick(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is ActionResult row)
        {
            DispatcherQueue.RunAfterEvent(() =>
            {
                if (IsLoaded && Results.Items.Contains(row)) Chosen?.Invoke(this, row);
            });
        }
    }
}

#pragma warning disable CA1001 // La ventana libera los servicios compartidos en OnClosed.
internal sealed partial class MainWindow
#pragma warning restore CA1001
{
    private readonly List<string> _recentActions = [];

    private async Task FindActionAsync()
    {
        if (DialogGate.IsOpen) return;
        long version = 0;
        var finder = new ActionFinderView(_router.Registry, _recentActions, _settings.Current.PinnedActions, () =>
        {
            version = Session.EditVersion;
            return new ProjectFinder(Session.Project, Session.Sequence, Library.Organization);
        });
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = "Buscar acciones",
            Content = finder,
            CloseButtonText = "Cerrar",
        };
        ActionResult? selected = null;
        finder.TitleChanged += (_, title) => dialog.Title = title;
        finder.Chosen += (_, row) =>
        {
            selected = row;
            dialog.Hide();
        };

        // Esperar al cierre libera la puerta para las acciones que abren otro diálogo.
        using (_router.Suspend()) await DialogGate.ShowAsync(dialog);
        if (!finder.Pinned.SequenceEqual(_settings.Current.PinnedActions))
        {
            _settings.Current.PinnedActions = [.. finder.Pinned];
            _settings.SaveIfChanged();
        }
        if (selected is null) return;
        // La sección anterior puede desaparecer con la acción. El teclado vuelve
        // al montaje antes de abrir la vista o el diálogo que se haya elegido.
        Timeline.TakeKeyboardFocus();
        if (selected.Hit is { } hit)
        {
            if (version != Session.EditVersion || !GoToHit(hit))
                Session.Notify(NotificationSeverity.Informational, "Cambió el proyecto", "Vuelve a buscar para ver el resultado actualizado.");
        }
        else if (_router.Invoke(selected.Id))
        {
            ActionFinder.Remember(_recentActions, selected.Id);
        }
        else
        {
            Session.Notify(NotificationSeverity.Informational, "No disponible", "Esta acción no está disponible en este momento.");
        }
    }

    internal bool GoToHit(ProjectHit hit)
    {
        if (_playerFullScreen) Player.SetFullScreen(false);
        if (hit.At is not { } at)
        {
            return hit.Target switch
            {
                ProjectTarget.Media => Library.ShowMedia(hit.Id),
                ProjectTarget.Folder => Library.ShowFolder(hit.Id),
                ProjectTarget.Subclip => Library.ShowSubclip(hit.Id),
                ProjectTarget.Collection => Library.ShowCollection(hit.Id),
                _ => false,
            };
        }
        if (Mixer.Visibility == Visibility.Visible) ToggleMixer();
        Session.ShowProgram();
        if (hit.Target is ProjectTarget.Marker or ProjectTarget.Region)
        {
            if (!Library.RevealMark(hit.Id, hit.Target == ProjectTarget.Region)) return false;
        }
        else Session.Select([hit.Id]);
        Session.Seek(at);
        return true;
    }
}

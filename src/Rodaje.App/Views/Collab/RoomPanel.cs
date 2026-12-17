using Dathinel.Sala;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Rodaje.App.Services;
using Rodaje.App.Services.Collab;
using Rodaje.App.Services.Crashes;
using Rodaje.App.Shell;
using Rodaje.App.Theme;
using Rodaje.App.Views.Inspector;
using Windows.UI.Text;

namespace Rodaje.App.Views.Collab;

/// <summary>
/// El panel de la sala (el contenido del menú que cuelga del botón «Sala»): las solicitudes de entrada con su tarjeta de
/// aprobación, quién está y qué puede hacer, los últimos avisos y salir. Se vuelve a pintar entero cuando cambia lo que
/// enseña (son pocas filas), pero nunca con un menú «…» abierto, y el foco del teclado vuelve al mismo botón.
/// </summary>
internal sealed class RoomPanel
{
    private const int MaxNotices = 6;

    private readonly EditorServices _services;
    private readonly CollabHost _collab;
    private readonly Func<Task> _invite;
    private readonly List<RoomNotice> _notices = [];
    private readonly StackPanel _root = new() { Spacing = 12, MinWidth = 380, MaxWidth = 460 };
    private string _diagnosis = "";
    private TextBlock? _diagnosisText;
    private Button? _copyDiagnosis;
    private DispatcherQueueTimer? _timer;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private CollabEngine? _recoveryEngine;
    private bool _showUnsettled;
    private string _recoveryProblem = "";
    private readonly RoomPanelRenderGate _gate = new();
    // Los botones del último pintado por su etiqueta («editar:<clave>»): para devolver el foco al que lo tenía.
    private readonly Dictionary<string, Button> _tagged = new(StringComparer.Ordinal);

    public bool HasUnsettled => _recoveryEngine?.Unsettled.Items.Count > 0;
    public event Action? RecoveryChanged;

    public RoomPanel(EditorServices services, CollabHost collab, Func<Task> invite)
    {
        _services = services;
        _collab = collab;
        _invite = invite;
        collab.Room.Noticed += n => AddNotice(n);
        collab.EditingChanged += AttachRecovery;
        AttachRecovery();
        Render(collab.Room.State);
    }

    public FrameworkElement Content => _root;

    /// <summary>Mientras el panel está abierto, el diagnóstico se pone al día cada segundo (es barato).</summary>
    public void StartDiagnostics()
    {
        if (_timer is not null)
        {
            return;
        }

        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => UiTask.Run(RefreshDiagnosticsAsync());
        _timer.Start();
        UiTask.Run(RefreshDiagnosticsAsync());
    }

    public void StopDiagnostics()
    {
        _timer?.Stop();
        _timer = null;
        // El panel se cerró: ningún menú suyo sigue abierto. Si quedó algo por pintar, se pinta ya.
        if (_gate.Reset())
        {
            Render(Room.State);
        }
    }

    private async Task RefreshDiagnosticsAsync()
    {
        Dathinel.Sala.Diagnostico? d = await Room.DiagnosticAsync();
        string text = d?.ParaTelefono() ?? "";
        if (text == _diagnosis)
        {
            return;
        }

        _diagnosis = text;
        // Cambia cada segundo («Actividad: hace N s»): rehacer el panel entero cerraba el menú «…» de una persona
        // a medio elegir (y su «Pasar anfitrión a…» no llegaba). Solo se cambia el texto.
        if (_diagnosisText?.Parent is not null && _copyDiagnosis is not null)
        {
            _diagnosisText.Text = text.Length > 0 ? text : "Midiendo la conexión…";
            _copyDiagnosis.IsEnabled = text.Length > 0;
        }
        else
        {
            Render(Room.State);
        }
    }

    private RoomService Room => _collab.Room;

    private void AttachRecovery()
    {
        // El motor se dispone al terminar la sala, pero su lista y su registro siguen disponibles para consultar y descartar.
        if (_collab.Engine is { } engine && !ReferenceEquals(engine, _recoveryEngine))
        {
            if (_recoveryEngine is { } previous) previous.UnsettledChanged -= OnUnsettledChanged;
            _recoveryEngine = engine;
            engine.UnsettledChanged += OnUnsettledChanged;
            _recoveryProblem = "";
        }

        OnUnsettledChanged();
    }

    private void OnUnsettledChanged() => _ = _dispatcher.RunLater(() =>
    {
        Render(Room.State);
        RecoveryChanged?.Invoke();
    });

    private void AddNotice(RoomNotice notice)
    {
        _notices.Insert(0, notice);
        if (_notices.Count > MaxNotices)
        {
            _notices.RemoveAt(_notices.Count - 1);
        }

        Render(Room.State);
    }

    public void Render(RoomState state)
    {
        // Repintar destruye los botones: cerraba el menú «…» a medio elegir y quitaba el foco del teclado con cada aviso.
        if (!_gate.ShouldRender(RoomPanelView.Signature(state, _notices, _recoveryEngine?.Unsettled.Items ?? [], _showUnsettled, _recoveryProblem, _collab.DefaultRole)))
        {
            return;
        }

        (string Tag, FocusState How)? focused = Focused();
        _tagged.Clear();
        _root.Children.Clear();
        _diagnosisText = null;
        _copyDiagnosis = null;
        Build(state);
        if (focused is { } had && _tagged.TryGetValue(had.Tag, out Button? again))
        {
            // Recién creado todavía no admite el foco: se le da al cargarse, igual que lo tenía (teclado o ratón).
            again.Loaded += (_, _) => again.Focus(had.How);
        }
    }

    /// <summary>El botón del panel que tiene el foco (su etiqueta y cómo lo tiene); <c>null</c> si el foco está en otra parte.</summary>
    private (string Tag, FocusState How)? Focused()
    {
        if (_root.XamlRoot is not { } xamlRoot || Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(xamlRoot) is not Button { Tag: string tag } button)
        {
            return null;
        }

        return _tagged.TryGetValue(tag, out Button? known) && ReferenceEquals(known, button) && button.FocusState != FocusState.Unfocused
            ? (tag, button.FocusState)
            : null;
    }

    /// <summary>Apunta el botón con su etiqueta estable (la misma en cada pintado) para poder devolverle el foco.</summary>
    private Button Tagged(Button button, string tag)
    {
        button.Tag = tag;
        _tagged[tag] = button;
        return button;
    }

    private void Build(RoomState state)
    {
        RenderUnsettled(state);
        if (state.Phase == RoomPhase.Closed)
        {
            _root.Children.Add(Text("No estás en ninguna sala.", FontWeights.SemiBold));
            _root.Children.Add(InviteDialog.Hint("Invita a otras personas desde Colaborar › Invitar, o únete a la sala de alguien con su invitación."));
            return;
        }

        string host = state.Members.FirstOrDefault(m => m.IsHost)?.Alias ?? "";
        _root.Children.Add(Text(state.IsHost ? "Tu sala" : host.Length > 0 ? $"Sala de {host}" : "Sala", FontWeights.SemiBold, ThemeResources.Size("TitleFontSize")));
        _root.Children.Add(InviteDialog.Hint(StatusLine(state)));

        if (RoomRecoveryView.HostNotice(state, state.StandbyKey) is { } hostNotice)
        {
            _root.Children.Add(InviteDialog.Hint(hostNotice));
            if (RoomRecoveryView.CanTakeHost(state, state.StandbyKey))
            {
                var takeHost = Tagged(new Button { Content = "Tomar el anfitrión" }, "tomar");
                takeHost.Click += (_, _) => UiTask.Run(() => RunAsync(Room.TakeHostAsync()));
                _root.Children.Add(takeHost);
            }
        }

        foreach (RoomRequest request in state.Requests)
        {
            _root.Children.Add(RequestCard(request, state));
        }

        if (state.Members.Count > 0)
        {
            _root.Children.Add(Text($"En la sala: {state.OnlineCount} " + (state.OnlineCount == 1 ? "persona" : "personas") + " (máximo 8)", FontWeights.SemiBold));
            foreach (RoomMember member in state.Members)
            {
                _root.Children.Add(MemberRow(member, state));
            }
        }

        if (_notices.Count > 0)
        {
            _root.Children.Add(Text("Últimos avisos", FontWeights.SemiBold));
            foreach (RoomNotice n in _notices)
            {
                var line = InviteDialog.Hint($"{n.At.ToLocalTime():HH:mm}  {n.Text}");
                if (n.IsProblem)
                {
                    line.Foreground = ThemeResources.Brush("TextBrush");
                }

                _root.Children.Add(line);
            }
        }

        if (state.InRoom)
        {
            _root.Children.Add(Text("Conexión", FontWeights.SemiBold));
            _diagnosisText = InviteDialog.Hint(_diagnosis.Length > 0 ? _diagnosis : "Midiendo la conexión…");
            _root.Children.Add(_diagnosisText);
            var copyDiagnosis = Tagged(new Button { Content = "Copiar diagnóstico", IsEnabled = _diagnosis.Length > 0 }, "copiar");
            _copyDiagnosis = copyDiagnosis;
            copyDiagnosis.Click += (_, _) =>
            {
                if (CollabClipboard.TrySetText(_diagnosis))
                {
                    _services.Session.Notify(NotificationSeverity.Success, "Diagnóstico copiado", "No lleva datos personales: puedes leérselo por teléfono a quien te ayuda.");
                }
            };
            _root.Children.Add(copyDiagnosis);
            _root.Children.Add(InviteDialog.Hint("Copia un resumen sin datos personales para leérselo por teléfono a quien te ayuda."));
        }

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (state.IsHost && state.Phase == RoomPhase.Hosting)
        {
            var invite = Tagged(new Button { Content = "Invitar a otras personas…" }, "invitar");
            invite.Click += (_, _) => UiTask.Run(_invite());
            actions.Children.Add(invite);
        }

        if (state.Phase != RoomPhase.Ended)
        {
            var leave = Tagged(new Button { Content = state.IsHost ? "Cerrar la sala para todos" : "Salir de la sala" }, "salir");
            leave.Click += (_, _) => UiTask.Run(LeaveAsync(state.IsHost));
            actions.Children.Add(leave);
        }
        else
        {
            var done = Tagged(new Button { Content = "Entendido" }, "entendido");
            done.Click += (_, _) => UiTask.Run(Room.LeaveAsync());
            actions.Children.Add(done);
        }

        _root.Children.Add(actions);
    }

    private static string StatusLine(RoomState state) => state.Phase switch
    {
        RoomPhase.Hosting => state.Requests.Count > 0 ? "Hay personas esperando que las dejes entrar." : "Quien tenga tu invitación puede pedir entrar; tú decides.",
        RoomPhase.Connected => state.CanEdit ? "Conectado. Puedes editar." : "Conectado. Solo puedes mirar.",
        RoomPhase.Reconnecting => "Sin conexión con quien hospeda la sala. Tus cambios se guardan aquí y se enviarán al volver. Rodaje reintenta solo.",
        RoomPhase.Ended => state.Problem ?? "La sala terminó.",
        _ => "Abriendo la sala…",
    };

    private Border RequestCard(RoomRequest request, RoomState state)
    {
        string label = RoomPanelView.RequestName(request, state);
        int pending = state.Requests.Count;
        var card = new StackPanel { Spacing = 8 };
        card.Children.Add(Text($"{request.Alias} quiere entrar", FontWeights.SemiBold, ThemeResources.Size("TitleFontSize")));
        card.Children.Add(Text("Palabras de comprobación: " + request.Phrase, FontWeights.SemiBold));
        if (label != request.Alias)
        {
            card.Children.Add(Text($"Otra persona usa el nombre {request.Alias}. Compara las palabras de comprobación antes de aceptar.", FontWeights.SemiBold));
        }

        card.Children.Add(InviteDialog.Hint("Acepta solo si conoces a esta persona y las palabras de comprobación coinciden con las que ella ve."));
        if (pending > 1)
        {
            card.Children.Add(InviteDialog.Hint($"Hay {pending} personas esperando."));
        }

        var edit = Tagged(new Button { Content = "Dejar entrar para editar" }, "editar:" + request.Key);
        var view = Tagged(new Button { Content = "Dejar entrar solo para mirar" }, "mirar:" + request.Key);
        var reject = Tagged(new Button { Content = "Rechazar" }, "rechazar:" + request.Key);
        // Con varias tarjetas, el nombre accesible dice a quién se deja entrar.
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(edit, RoomPanelView.ApproveEditName(label));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(view, RoomPanelView.ApproveViewName(label));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(reject, RoomPanelView.RejectName(label));
        (_collab.DefaultRole == Rol.Editar ? edit : view).Style = ThemeResources.Style("AccentButtonStyle");
        edit.Click += (_, _) => Act(Room.ApproveAsync(request.Key, Rol.Editar));
        view.Click += (_, _) => Act(Room.ApproveAsync(request.Key, Rol.Mirar));
        reject.Click += (_, _) => Act(Room.RejectAsync(request.Key));
        var buttons = new StackPanel { Spacing = 8 };
        buttons.Children.Add(edit);
        buttons.Children.Add(view);
        buttons.Children.Add(reject);
        card.Children.Add(buttons);
        return new Border
        {
            Child = card,
            Padding = new Thickness(12),
            CornerRadius = ThemeResources.Corner("RodajeCornerRadius"),
            Background = ThemeResources.Brush("AccentSubtleBrush"),
            BorderBrush = ThemeResources.Brush("AccentBrush"),
            BorderThickness = new Thickness(1),
        };
    }

    private Grid MemberRow(RoomMember member, RoomState state)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var dot = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 12, Height = 12, Fill = CollabPalette.BrushOf(member.ColorIndex), Opacity = member.Online ? 1 : 0.35, VerticalAlignment = VerticalAlignment.Center };
        string tag = member.IsMe ? " (tú)" : "";
        string label = CollabNames.Label(member, state.Members);
        string who = member.IsHost ? " · quien hospeda" : "";
        string standby = RoomRecoveryView.IsStandby(member, state.StandbyKey) ? " · suplente" : "";
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = member.Alias + tag, TextTrimming = TextTrimming.CharacterEllipsis });
        if (label != member.Alias) text.Children.Add(InviteDialog.Hint(member.Phrase));
        text.Children.Add(InviteDialog.Hint((member.Online ? (member.Role == Rol.Editar ? "Puede editar" : "Solo puede mirar") + who : "Desconectado · puede volver sin pedir permiso") + standby));
        grid.Children.Add(dot);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        if (state.IsHost && !member.IsMe && state.Phase == RoomPhase.Hosting)
        {
            var more = Tagged(new Button { Content = "…", Padding = new Thickness(8, 2, 8, 2) }, "mas:" + member.Key);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(more, $"Opciones de {label}");
            ToolTipService.SetToolTip(more, $"Opciones de {label}");
            var menu = new MenuFlyout();
            // Con el menú abierto el panel no se repinta (lo cerraría a medio elegir): lo que llegue se pinta al cerrarlo.
            menu.Opened += (_, _) => _gate.Hold();
            menu.Closed += (_, _) =>
            {
                if (_gate.Release())
                {
                    Render(Room.State);
                }
            };
            var role = new MenuFlyoutItem { Text = member.Role == Rol.Editar ? "Cambiar a solo mirar" : "Cambiar a puede editar" };
            role.Click += (_, _) => Act(Room.SetRoleAsync(member.Key, member.Role == Rol.Editar ? Rol.Mirar : Rol.Editar));
            var kick = new MenuFlyoutItem { Text = "Expulsar de la sala…" };
            kick.Click += (_, _) => UiTask.Run(KickAsync(member));
            menu.Items.Add(role);
            if (RoomRecoveryView.CanHandOver(state, member))
            {
                var handOver = new MenuFlyoutItem { Text = "Pasar anfitrión a…" };
                handOver.Click += (_, _) => UiTask.Run(() => HandOverAsync(member));
                menu.Items.Add(handOver);
            }
            menu.Items.Add(kick);
            more.Flyout = menu;
            Grid.SetColumn(more, 2);
            grid.Children.Add(more);
        }

        return grid;
    }

    private async Task HandOverAsync(RoomMember member)
    {
        if (_services.Shell.XamlRoot is not { } root || DialogGate.IsOpen) return;
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "¿Pasar el anfitrión?",
            Content = InviteDialog.Hint(RoomRecoveryView.HandOverConfirmation(CollabNames.Label(member, Room.State.Members))),
            PrimaryButtonText = "Pasar anfitrión",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await DialogGate.ShowAsync(dialog) == ContentDialogResult.Primary)
        {
            await RunAsync(Room.HandOverAsync(member.Key));
        }
    }

    private void RenderUnsettled(RoomState state)
    {
        if (_recoveryEngine is not { } engine) return;
        IReadOnlyList<UnsettledChange> items = engine.Unsettled.Items;
        if (items.Count == 0)
        {
            _showUnsettled = false;
            return;
        }

        var show = Tagged(new Button { Content = RoomRecoveryView.UnsettledCount(items.Count) }, "no-entraron");
        show.Click += (_, _) =>
        {
            _showUnsettled = !_showUnsettled;
            Render(Room.State);
        };
        _root.Children.Add(show);
        if (!_showUnsettled) return;
        _root.Children.Add(Text("Cambios que no entraron", FontWeights.SemiBold));
        if (state.MyRole == Rol.Mirar)
            _root.Children.Add(InviteDialog.Hint("Necesitas permiso para editar si quieres conservar un cambio como nuevo. Mientras tanto, seguirá en esta lista."));
        if (_recoveryProblem.Length > 0) _root.Children.Add(InviteDialog.Hint(_recoveryProblem));
        foreach (UnsettledChange item in items)
        {
            var card = new StackPanel { Spacing = 8 };
            card.Children.Add(Text(item.Description, FontWeights.SemiBold));
            card.Children.Add(InviteDialog.Hint(item.Reason));
            var keep = Tagged(new Button { Content = "Conservar como nuevo", IsEnabled = state.InRoom && state.MyRole == Rol.Editar }, "conservar:" + item.Id);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(keep, RoomPanelView.KeepName(item.Description));
            keep.Click += (_, _) => UiTask.Run(() =>
            {
                bool kept = ReferenceEquals(engine, _collab.Engine) && engine.KeepUnsettled(item.Id);
                _recoveryProblem = kept ? "" : RoomRecoveryView.KeepFailed;
                Render(Room.State);
                return Task.CompletedTask;
            });
            var discard = Tagged(new Button { Content = "Descartar" }, "descartar:" + item.Id);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(discard, RoomPanelView.DiscardName(item.Description));
            discard.Click += (_, _) => UiTask.Run(() => DiscardUnsettledAsync(engine, item));
            card.Children.Add(keep);
            card.Children.Add(discard);
            _root.Children.Add(card);
        }
    }

    private async Task DiscardUnsettledAsync(CollabEngine engine, UnsettledChange item)
    {
        if (_services.Shell.XamlRoot is not { } root || DialogGate.IsOpen) return;
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "¿Descartar este cambio?",
            Content = InviteDialog.Hint("Se quitará de los cambios guardados y no podrás recuperarlo desde esta lista."),
            PrimaryButtonText = "Descartar",
            CloseButtonText = "Conservar en la lista",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await DialogGate.ShowAsync(dialog) == ContentDialogResult.Primary)
        {
            if (!ReferenceEquals(engine, _recoveryEngine)) return;
            engine.DiscardUnsettled(item.Id);
            _recoveryProblem = engine.Unsettled.Items.Any(i => i.Id == item.Id) ? RoomRecoveryView.DiscardFailed : "";
            Render(Room.State);
        }
    }

    private async Task KickAsync(RoomMember member)
    {
        if (_services.Shell.XamlRoot is not { } root || DialogGate.IsOpen)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = $"¿Quieres expulsar a {CollabNames.Label(member, Room.State.Members)} de la sala?",
            Content = new TextBlock
            {
                Text = CollabMessages.KickWarning,
                TextWrapping = TextWrapping.Wrap,
            },
            PrimaryButtonText = "Expulsar",
            CloseButtonText = "Mantener en la sala",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await DialogGate.ShowAsync(dialog) == ContentDialogResult.Primary)
        {
            await RunAsync(Room.KickAsync(member.Key));
        }
    }

    public async Task LeaveAsync(bool host)
    {
        if (_services.Shell.XamlRoot is not { } root || DialogGate.IsOpen)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = host ? "¿Quieres cerrar la sala para todos?" : "¿Quieres salir de la sala?",
            Content = new TextBlock
            {
                Text = host
                    ? "Todos los invitados se desconectarán y no podrán seguir editando juntos, pero cada uno conservará una copia del proyecto en su equipo."
                    : "Dejarás de ver los cambios de los demás. Tu copia del proyecto se quedará en tu equipo como un proyecto normal e independiente.",
                TextWrapping = TextWrapping.Wrap,
            },
            PrimaryButtonText = host ? "Cerrar la sala para todos" : "Salir de la sala",
            CloseButtonText = host ? "Mantener la sala abierta" : "Seguir en la sala",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await DialogGate.ShowAsync(dialog) == ContentDialogResult.Primary)
        {
            await Room.LeaveAsync();
        }
    }

    private void Act(Task task) => UiTask.Run(RunAsync(task));

    private async Task RunAsync(Task task)
    {
        try
        {
            await task;
        }
        catch (CollabException ex)
        {
            _services.Session.Notify(NotificationSeverity.Warning, "No se pudo hacer", ex.Message);
        }
    }

    private static TextBlock Text(string text, FontWeight weight, double size = 0) => new()
    {
        Text = text,
        FontWeight = weight,
        FontSize = size > 0 ? size : ThemeResources.Size("BodyFontSize"),
        TextWrapping = TextWrapping.Wrap,
    };
}

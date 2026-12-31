using Rodaje.App.Services.Crashes;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rodaje.App.Services.Settings;
using Rodaje.Core.Commands;
using Rodaje.Core.Editing;
using Rodaje.Core.Model;

namespace Rodaje.App.Services.Agents;

/// <summary>
/// Ejecuta las órdenes de un agente sobre la sesión, en el hilo de la interfaz y con las mismas reglas para todas las
/// entradas (tubería, <c>--cli</c>, <c>--mcp</c>, guiones). Cada edición entra al historial envuelta como
/// «Agente · …»: no se funde con un paso de la persona y se deshace con Ctrl+Z.
/// </summary>
internal sealed class AgentDispatcher(
    EditorSession session, AppSettings settings, IAgentPaths paths, Action<Action> post, IReadOnlyList<AgentOrder> orders, AgentAudit? audit = null)
{
    public const string StepPrefix = "Agente · ";
    private static readonly JsonElement NoArguments = JsonDocument.Parse("{}").RootElement.Clone();

    // Los pasos del historial que puso el agente: «deshacer» solo toca estos.
    private readonly ConditionalWeakTable<ICommand, object> _own = [];

    // La ventana puede cerrar sus trabajos sin depender de la puerta ni de una conexión concreta.
    private static readonly ConditionalWeakTable<EditorSession, AgentJobs> SessionJobs = new();
    public AgentJobs Jobs => SessionJobs.GetValue(session, _ => new AgentJobs(Note));
    public Views.Export.IExportRunner? ExportRunner { get; init; }
    public Func<string, CancellationToken, Rodaje.Media.Export.ExportReport>? InspectExport { get; init; }

    public static int ActiveJobs(EditorSession session) => SessionJobs.TryGetValue(session, out AgentJobs? jobs) && jobs.IsRunning ? 1 : 0;

    public static Task CloseJobsAsync(EditorSession session) => SessionJobs.TryGetValue(session, out AgentJobs? jobs)
        ? jobs.CloseAsync() : Task.CompletedTask;

    /// <summary>Cuánto puede tardar la interfaz en empezar una orden. Si vence antes, la orden no se hace.</summary>
    public TimeSpan StartTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Pregunta a la persona antes de borrar o sobrescribir. <c>null</c> de fondo: hace falta <c>confirmar</c>.</summary>
    public Func<string, Task<bool>>? AskPerson { get; init; }

    public IReadOnlyList<AgentOrder> Orders => orders;

    public async Task<JsonObject> ExecuteAsync(
        string name, JsonElement? arguments = null, bool simulate = false, bool confirm = false, string? project = null, CancellationToken cancellationToken = default)
    {
        string outcome = "ok";
        JsonObject? result = null;
        try
        {
            result = await RunAsync(name, arguments ?? NoArguments, simulate, confirm, project, cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch (AgentException ex)
        {
            outcome = ex.Code;
            throw;
        }
        catch (OperationCanceledException)
        {
            outcome = "cancelado";
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // El detalle (que puede traer rutas ajenas) va al registro, no al agente.
            outcome = $"{AgentErrorCodes.Internal}: {ex.GetType().Name}: {ex.Message}";
            throw new AgentException(AgentErrorCodes.Internal, $"Fallo interno ({ex.GetType().Name}). El detalle está en el registro de agentes.");
        }
        finally
        {
            audit?.Write(name, arguments, simulate, outcome, result?["creados"]);
        }
    }

    private async Task<JsonObject> RunAsync(string name, JsonElement arguments, bool simulate, bool confirm, string? project, CancellationToken cancellationToken)
    {
        AgentOrder order = orders.FirstOrDefault(o => o.Name == name)
            ?? throw new AgentException(AgentErrorCodes.UnknownOrder, $"No existe la orden «{name}». Pide «ordenes» para ver el catálogo.");
        if (arguments.ValueKind != JsonValueKind.Object)
        {
            throw new AgentException(AgentErrorCodes.Arguments, "Los argumentos tienen que ser un objeto JSON.");
        }

        if (simulate && order.Kind != AgentOrderKind.Edit)
        {
            throw new AgentException(AgentErrorCodes.NotSimulable, $"«{name}» no se puede simular: solo las órdenes de edición.");
        }

        switch (order.Kind)
        {
            case AgentOrderKind.Query:
                return await OnInterface(
                    () =>
                    {
                        CheckProject(project);
                        return order.Run!(Context(confirmed: false), arguments, cancellationToken);
                    },
                    cancellationToken).ConfigureAwait(false);
            case AgentOrderKind.Edit:
                return await OnInterface(() => Task.FromResult(Edit(order, arguments, simulate, project)), cancellationToken).ConfigureAwait(false);
            default:
                // Con la app abierta decide la persona: el «confirmar» del agente solo vale de fondo.
                bool trusted = confirm && AskPerson is null;
                try
                {
                    return await OnInterface(() => Act(order, arguments, trusted, project, cancellationToken), cancellationToken).ConfigureAwait(false);
                }
                catch (AgentException ex) when (ex.Code == AgentErrorCodes.NeedsConfirmation && AskPerson is { } ask)
                {
                    if (!await OnInterface(() => ask(ex.Message), cancellationToken).ConfigureAwait(false))
                    {
                        throw new AgentException(AgentErrorCodes.NotPossible, "La persona no dio permiso.");
                    }

                    return await OnInterface(() => Act(order, arguments, true, project, cancellationToken), cancellationToken).ConfigureAwait(false);
                }
        }
    }

    private AgentRunContext Context(bool confirmed) => new(session, settings, paths, confirmed)
    {
        Jobs = Jobs, ExportRunner = ExportRunner, InspectExport = InspectExport,
    };

    /// <summary>Anota en el registro algo que no es una orden (una conexión negada, por ejemplo).</summary>
    public void Note(string what, string result) => audit?.Write(what, null, false, result);

    private Task<JsonObject> Act(AgentOrder order, JsonElement arguments, bool confirmed, string? project, CancellationToken cancellationToken)
    {
        CheckWritable(project);
        if (order.Name == "deshacer" && !(session.History.UndoCommands is [.., var done] && _own.TryGetValue(done, out _)))
        {
            throw new AgentException(AgentErrorCodes.NotPossible, "El último paso del historial no es del agente.");
        }

        if (order.Name == "rehacer" && !(session.History.RedoCommands is [.., var undone] && _own.TryGetValue(undone, out _)))
        {
            throw new AgentException(AgentErrorCodes.NotPossible, "El paso que se rehacería no es del agente.");
        }

        // La persona puede editar mientras una acción lee medios o exporta. Una diferencia
        // entre las pilas de antes y después no identifica al autor del paso.
        var context = Context(confirmed) with { OwnStep = step => _own.AddOrUpdate(step, step) };
        return order.Run!(context, arguments, cancellationToken);
    }

    private JsonObject Edit(AgentOrder order, JsonElement arguments, bool simulate, string? project)
    {
        if (simulate)
        {
            CheckProject(project);
            Project copy = session.Project.Clone();
            ICommand trial = Build(order, new AgentEditContext(copy, session.SequenceId, settings, session.Ids), arguments);
            (int clips, double seconds) before = Measure(copy.GetSequence(session.SequenceId));
            try
            {
                new UndoStack(copy).Execute(trial);
            }
            catch (Exception ex) when (ex is EditException or KeyNotFoundException)
            {
                throw new AgentException(AgentErrorCodes.NotPossible, ex.Message);
            }

            (int clips, double seconds) after = Measure(copy.GetSequence(session.SequenceId));
            JsonObject simulated = Describe(trial);
            simulated.Remove("creados"); // Los ids de una simulación no existirán nunca.
            simulated["simulado"] = true;
            simulated["antes"] = new JsonObject { ["clips"] = before.clips, ["duracion"] = before.seconds };
            simulated["despues"] = new JsonObject { ["clips"] = after.clips, ["duracion"] = after.seconds };
            return simulated;
        }

        CheckWritable(project);
        ICommand command = Build(order, new AgentEditContext(session.Project, session.SequenceId, settings, session.Ids), arguments);
        CompositeCommand step = new(StepPrefix + command.Description, [command]);
        string? refused;
        try
        {
            refused = session.ExecuteForResult(step);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && session.History.UndoCommands is [.., var last] && ReferenceEquals(last, step))
        {
            // La edición entró y falló algo al refrescar: decir «error» haría que el agente la repitiera.
            _own.Add(step, step);
            JsonObject applied = Describe(command);
            applied["aplicado"] = true;
            applied["aviso"] = ex.Message;
            return applied;
        }

        if (refused is not null)
        {
            throw new AgentException(AgentErrorCodes.NotPossible, refused);
        }

        _own.Add(step, step);
        return Describe(command);
    }

    private static ICommand Build(AgentOrder order, AgentEditContext context, JsonElement arguments)
    {
        try
        {
            return order.Build!(context, arguments);
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new AgentException(AgentErrorCodes.Arguments, ex.Message);
        }
    }

    private static JsonObject Describe(ICommand command)
    {
        JsonArray created = [];
        if (command is SequenceEditCommand edit)
        {
            foreach (string id in edit.CreatedIds)
            {
                created.Add((JsonNode?)JsonValue.Create(id));
            }
        }

        return new JsonObject { ["descripcion"] = command.Description, ["creados"] = created };
    }

    private static (int Clips, double Seconds) Measure(Sequence sequence) =>
        (sequence.AllTracks.Sum(t => t.Clips.Count), sequence.Duration.ToSeconds());

    private void CheckProject(string? project)
    {
        if (project is not null && project != session.Project.Id)
        {
            throw new AgentException(AgentErrorCodes.ProjectChanged, "El proyecto abierto ya no es ese: pide «estado» otra vez.");
        }
    }

    private void CheckWritable(string? project)
    {
        EnsureWritable(session);
        CheckProject(project);
    }

    internal static void EnsureWritable(EditorSession session)
    {
        if (session.IsInGesture || session.IsBusy)
        {
            throw new AgentException(AgentErrorCodes.Busy, "La persona está editando o hay una operación de archivo en curso. Reintenta en un momento.");
        }

        if (session.CollabHistory is not null)
        {
            throw new AgentException(AgentErrorCodes.InRoom, "Hay una sala de colaboración abierta: la puerta de agentes no escribe dentro de una sala.");
        }
    }

    /// <summary>
    /// Corre <paramref name="work"/> en el hilo de la interfaz. Si la interfaz no llega a empezarlo en
    /// <see cref="StartTimeout"/>, falla con <c>tiempo-agotado</c> y el trabajo ya no corre nunca: ese error significa
    /// siempre «no se hizo».
    /// </summary>
    private async Task<T> OnInterface<T>(Func<Task<T>> work, CancellationToken cancellationToken)
    {
        TaskCompletionSource<T> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        StartFlag flag = new();
        using CancellationTokenRegistration canceled = cancellationToken.Register(() =>
        {
            if (flag.TryExpire())
            {
                done.TrySetCanceled(cancellationToken);
            }
        });
        try
        {
            post(() => UiTask.Run(StartAsync()));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            throw new AgentException(AgentErrorCodes.TimedOut, "La ventana de Rodaje se está cerrando.");
        }

        // WaitAsync retira el temporizador al terminar. Un Task.Delay independiente mantenía
        // vivos durante 30 s los argumentos y la respuesta completa de cada consulta de secuencia.
        try
        {
            return await done.Task.WaitAsync(StartTimeout, CancellationToken.None).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            if (flag.TryExpire())
            {
                throw new AgentException(AgentErrorCodes.TimedOut, "Rodaje no llegó a empezar la orden a tiempo. No se hizo.");
            }

            // Una operación ya iniciada (por ejemplo exportar) conserva su resultado y su propio plazo.
            return await done.Task.ConfigureAwait(false);
        }

        async Task StartAsync()
        {
            if (!flag.TryStart())
            {
                return;
            }

            // Quien pidió la orden ya se fue (canceló, cortó o se cerró la puerta): no se empieza.
            if (cancellationToken.IsCancellationRequested)
            {
                done.TrySetCanceled(cancellationToken);
                return;
            }

            try
            {
                done.TrySetResult(await work());
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                done.TrySetException(ex);
            }
        }
    }

    private sealed class StartFlag
    {
        private int _state;

        public bool TryStart() => Interlocked.CompareExchange(ref _state, 1, 0) == 0;

        public bool TryExpire() => Interlocked.CompareExchange(ref _state, 2, 0) == 0;
    }
}

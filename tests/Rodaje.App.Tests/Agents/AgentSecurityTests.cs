using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rodaje.App.Services;
using Rodaje.App.Services.Agents;
using Rodaje.App.Services.Settings;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Commands;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;
using Rodaje.Modules.Protocol;

namespace Rodaje.App.Tests.Agents;

/// <summary>La seguridad de la puerta de agentes (D-068), con órdenes de prueba en lugar del catálogo real.</summary>
// Abren puertas reales en este proceso: una detrás de otra, para que «sin interruptor no hay tubería» no vea las ajenas.
[Collection("Puerta de agentes")]
public sealed class AgentSecurityTests
{
    private static readonly IReadOnlyList<AgentOrder> Orders =
    [
        new("marca", AgentOrderKind.Edit, "Pone un marcador", "t")
        {
            Build = (ctx, a) => Edits.AddMarker(ctx.SequenceId, Time.FromSeconds(a.GetProperty("t").GetDouble()), ids: ctx.Ids),
        },
        new("estado", AgentOrderKind.Query, "Estado", "")
        {
            Run = (ctx, _, _) => Task.FromResult(new JsonObject { ["proyecto"] = ctx.Session.Project.Id }),
        },
        new("borra", AgentOrderKind.Action, "Borra algo", "")
        {
            Run = (ctx, _, _) => ctx.Confirmed
                ? Task.FromResult(new JsonObject { ["hecho"] = true })
                : throw new AgentException(AgentErrorCodes.NeedsConfirmation, "Esto borra un medio."),
        },
        new("ruta", AgentOrderKind.Action, "Autoriza una ruta", "ruta")
        {
            Run = (ctx, a, _) => Task.FromResult(new JsonObject { ["ruta"] = ctx.Paths.Authorize(a.GetProperty("ruta").GetString()!) }),
        },
        new("accion-con-paso", AgentOrderKind.Action, "Deja un paso en el historial", "")
        {
            Run = (ctx, _, _) =>
            {
                var step = Edits.AddMarker(ctx.Session.SequenceId, Time.FromSeconds(3));
                bool applied = ctx.Session.Execute(step);
                if (applied) ctx.OwnStep?.Invoke(step);
                return Task.FromResult(new JsonObject { ["hecho"] = applied });
            },
        },
        new("deshacer", AgentOrderKind.Action, "Deshace", "")
        {
            Run = (ctx, _, _) => Task.FromResult(new JsonObject { ["hecho"] = ctx.Session.Undo() }),
        },
    ];

    private static EditorSession NewSession() => new(new FakePlayback(), new FakeProber(), new FakeDialogs(), new SequentialIdGenerator());

    private static Action<Action> PostHere()
    {
        SynchronizationContext ui = SynchronizationContext.Current!;
        return a => ui.Post(_ => a(), null);
    }

    private static AgentDispatcher Dispatcher(EditorSession session, IAgentPaths? paths = null, AgentAudit? audit = null, Func<string, Task<bool>>? ask = null) =>
        new(session, new AppSettings(), paths ?? new AgentPaths([]), PostHere(), Orders, audit) { AskPerson = ask };

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private static async Task<string> CodeOf(Func<Task> call) => (await Assert.ThrowsAsync<AgentException>(call)).Code;

    [Fact]
    public void Una_edicion_entra_como_paso_del_agente_y_el_agente_la_deshace() => UiThread.Run(async () =>
    {
        EditorSession session = NewSession();
        AgentDispatcher agent = Dispatcher(session);

        JsonObject result = await agent.ExecuteAsync("marca", Json("""{"t": 1}"""));

        Assert.Single(session.Sequence.Markers);
        Assert.StartsWith(AgentDispatcher.StepPrefix, session.UndoDescription, StringComparison.Ordinal);
        Assert.Single(result["creados"]!.AsArray());

        await agent.ExecuteAsync("deshacer");
        Assert.Empty(session.Sequence.Markers);
    });

    [Fact]
    public void El_agente_no_deshace_un_paso_de_la_persona() => UiThread.Run(async () =>
    {
        EditorSession session = NewSession();
        Assert.True(session.Execute(Edits.AddMarker(session.SequenceId, Time.FromSeconds(2))));

        Assert.Equal(AgentErrorCodes.NotPossible, await CodeOf(() => Dispatcher(session).ExecuteAsync("deshacer")));
        Assert.Single(session.Sequence.Markers);
    });

    [Fact]
    public void Durante_un_gesto_de_la_persona_no_se_escribe() => UiThread.Run(async () =>
    {
        EditorSession session = NewSession();
        session.BeginGesture("Arrastre");

        Assert.Equal(AgentErrorCodes.Busy, await CodeOf(() => Dispatcher(session).ExecuteAsync("marca", Json("""{"t": 1}"""))));

        session.CancelGesture();
        Assert.Empty(session.Sequence.Markers);
        Assert.False(session.CanUndo);
    });

    [Fact]
    public void Dentro_de_una_sala_no_se_escribe_pero_si_se_consulta() => UiThread.Run(async () =>
    {
        EditorSession session = NewSession();
        session.CollabHistory = new RoomHistory();
        AgentDispatcher agent = Dispatcher(session);

        Assert.Equal(AgentErrorCodes.InRoom, await CodeOf(() => agent.ExecuteAsync("marca", Json("""{"t": 1}"""))));
        Assert.Equal(AgentErrorCodes.InRoom, await CodeOf(() => agent.ExecuteAsync("deshacer")));
        Assert.Empty(session.Sequence.Markers);
        Assert.Equal(session.Project.Id, (string?)(await agent.ExecuteAsync("estado"))["proyecto"]);
    });

    [Fact]
    public void Simular_no_toca_el_proyecto() => UiThread.Run(async () =>
    {
        EditorSession session = NewSession();
        AgentDispatcher agent = Dispatcher(session);

        JsonObject result = await agent.ExecuteAsync("marca", Json("""{"t": 1}"""), simulate: true);

        Assert.True((bool)result["simulado"]!);
        Assert.False(result.ContainsKey("creados"));
        Assert.Empty(session.Sequence.Markers);
        Assert.False(session.CanUndo);
        Assert.Equal(AgentErrorCodes.NotSimulable, await CodeOf(() => agent.ExecuteAsync("borra", simulate: true)));
    });

    [Fact]
    public void Si_la_interfaz_no_empieza_a_tiempo_la_orden_no_se_hace_nunca() => UiThread.Run(async () =>
    {
        EditorSession session = NewSession();
        List<Action> held = [];
        AgentDispatcher agent = new(session, new AppSettings(), new AgentPaths([]), held.Add, Orders) { StartTimeout = TimeSpan.FromMilliseconds(100) };

        Assert.Equal(AgentErrorCodes.TimedOut, await CodeOf(() => agent.ExecuteAsync("marca", Json("""{"t": 1}"""))));

        // La interfaz despierta tarde: el trabajo encolado ya no hace nada.
        Assert.Single(held);
        held[0]();
        Assert.Empty(session.Sequence.Markers);
    });

    [Fact]
    public void Una_orden_cancelada_antes_de_empezar_no_se_hace() => UiThread.Run(async () =>
    {
        EditorSession session = NewSession();
        List<Action> held = [];
        AgentDispatcher agent = new(session, new AppSettings(), new AgentPaths([]), held.Add, Orders);
        using CancellationTokenSource gone = new();

        Task<JsonObject> call = agent.ExecuteAsync("marca", Json("""{"t": 1}"""), cancellationToken: gone.Token);
        await gone.CancelAsync();
        held[0]();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        Assert.Empty(session.Sequence.Markers);
    });

    [Fact]
    public void Cancelar_una_orden_encolada_no_espera_a_que_desbloquee_la_interfaz() => UiThread.Run(async () =>
    {
        EditorSession session = NewSession();
        List<Action> held = [];
        AgentDispatcher agent = new(session, new AppSettings(), new AgentPaths([]), held.Add, Orders)
        {
            StartTimeout = TimeSpan.FromMilliseconds(100),
        };
        using CancellationTokenSource stop = new();
        Task<JsonObject> call = agent.ExecuteAsync("marca", Json("""{"t":1}"""), cancellationToken: stop.Token);
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);

        Assert.Single(held)();
        Assert.Empty(session.Sequence.Markers);
    });

    [Fact]
    public void Cerrar_la_puerta_dos_veces_no_falla() => UiThread.Run(async () =>
    {
        using TempDirectory data = new();
        AgentGate gate = AgentGate.Open(new AppSettings { AgentGate = true }, NewSession(), PostHere(), data.Path)!;
        await gate.DisposeAsync();
        await gate.DisposeAsync();

        Assert.False(File.Exists(gate.DiscoveryPath));
    });

    [Fact]
    public void Cerrar_la_puerta_espera_a_las_conexiones_que_cancelo() => UiThread.Run(async () =>
    {
        using TempDirectory data = new();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        AgentOrder waiting = new("espera", AgentOrderKind.Query, "Espera", "")
        {
            Run = async (_, _, token) =>
            {
                entered.SetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }
                finally
                {
                    canceled.SetResult();
                    await release.Task;
                }

                return new JsonObject();
            },
        };
        await using AgentGate gate = AgentGate.Open(new AppSettings { AgentGate = true }, NewSession(), PostHere(), data.Path,
            orders: [waiting])!;
        await using ModuleClient client = await Connect(gate.PipeName);
        await client.InvokeAsync("autenticar", Json($$"""{"token":"{{gate.Token}}"}"""));
        Task<ModuleResult> call = client.InvokeAsync("consultar", Json("""{"que":"espera"}"""));
        await entered.Task;
        Task closing = gate.DisposeAsync().AsTask();
        try
        {
            await canceled.Task;
            Assert.False(closing.IsCompleted);
        }
        finally
        {
            release.SetResult();
            await closing;
            _ = await Record.ExceptionAsync(() => call);
        }

        Assert.False(File.Exists(gate.DiscoveryPath));
    });

    [Fact]
    public void El_agente_deshace_el_paso_que_dejo_una_accion() => UiThread.Run(async () =>
    {
        EditorSession session = NewSession();
        AgentDispatcher agent = Dispatcher(session);

        await agent.ExecuteAsync("accion-con-paso");
        Assert.Single(session.Sequence.Markers);

        await agent.ExecuteAsync("deshacer");
        Assert.Empty(session.Sequence.Markers);
    });

    [Fact]
    public void El_plazo_de_inicio_no_corta_una_orden_ya_iniciada() => UiThread.Run(async () =>
    {
        var finish = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        AgentOrder action = new("lenta", AgentOrderKind.Action, "", "") { Run = (_, _, _) => finish.Task };
        var agent = new AgentDispatcher(NewSession(), new AppSettings(), new AgentPaths([]), run => run(), [action])
        {
            StartTimeout = TimeSpan.Zero,
        };
        Task<JsonObject> call = agent.ExecuteAsync(action.Name);
        Assert.False(call.IsCompleted);
        finish.SetResult(new JsonObject { ["hecho"] = true });
        Assert.True((bool)(await call)["hecho"]!);
    });

    [Fact]
    public void Exportar_no_se_apropia_de_una_edicion_de_la_persona() => UiThread.Run(async () =>
    {
        EditorSession session = NewSession();
        var finish = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        var export = AgentCatalog.Find("exportar")! with { Run = (_, _, _) => finish.Task };
        var agent = new AgentDispatcher(session, new AppSettings(), new AgentPaths([]), run => run(), [.. Orders, export]);
        Task<JsonObject> call = agent.ExecuteAsync(export.Name);
        Assert.False(call.IsCompleted);
        Assert.True(session.Execute(Edits.AddMarker(session.SequenceId, Time.FromSeconds(2))));
        finish.SetResult(new JsonObject());
        await call;
        Assert.Equal(AgentErrorCodes.NotPossible, await CodeOf(() => agent.ExecuteAsync("deshacer")));
        Assert.Single(session.Sequence.Markers);
    });

    [Fact]
    public void Un_nombre_con_prefijo_no_convierte_un_paso_de_la_persona_en_uno_del_agente() => UiThread.Run(async () =>
    {
        using var h = new AgentCatalogTests.Harness();
        var agent = h.Dispatcher();
        var marker = Edits.AddMarker(h.Session.SequenceId, Time.FromSeconds(2), ids: h.Ids);
        Assert.True(h.Session.Execute(new CompositeCommand(AgentDispatcher.StepPrefix + "Marca", [marker])));
        Assert.Equal(AgentErrorCodes.NotPossible, await CodeOf(() => agent.ExecuteAsync("deshacer")));
        Assert.Single(h.Session.Sequence.Markers);
        Assert.True(h.Session.Undo());
        Assert.Equal(AgentErrorCodes.NotPossible, await CodeOf(() => agent.ExecuteAsync("rehacer")));
    });

    [Theory]
    [InlineData("editar", AgentErrorCodes.NotPossible)]
    [InlineData("gesto", AgentErrorCodes.Busy)]
    [InlineData("sala", AgentErrorCodes.InRoom)]
    [InlineData("cancelar", null)]
    public void Abrir_revisa_de_nuevo_el_destino_despues_de_leer(string mode, string? code) => UiThread.Run(async () =>
    {
        using var h = new AgentCatalogTests.Harness();
        using var stop = new CancellationTokenSource();
        Project before = h.Session.Project;
        string path = h.Directory.File("otro.rodaje");
        ProjectSerializer.Save(before, path);
        h.Session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(EditorSession.IsBusy) || h.Session.IsBusy) return;
            switch (mode)
            {
                case "editar":
                    Assert.True(h.Session.Execute(Edits.AddMarker(h.Session.SequenceId, Time.FromSeconds(2), ids: h.Ids)));
                    break;
                case "gesto": h.Session.BeginGesture("Arrastre"); break;
                case "sala": h.Session.CollabHistory = new RoomHistory(); break;
                case "cancelar": stop.Cancel(); break;
            }
        };
        var args = new JsonObject { ["ruta"] = path };
        var call = h.Dispatcher().ExecuteAsync("proyecto.abrir", Json(args.ToJsonString()), cancellationToken: stop.Token);
        if (code is null) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        else Assert.Equal(code, await CodeOf(() => call));
        Assert.Same(before, h.Session.Project);
        Assert.Null(h.Session.FilePath);
        if (mode == "editar") Assert.Single(h.Session.Sequence.Markers);
        if (mode == "gesto") h.Session.CancelGesture();
    });

    [Fact]
    public void Quitar_y_reimportar_anotan_sus_propios_pasos() => UiThread.Run(async () =>
    {
        using var h = new AgentCatalogTests.Harness();
        h.Prober.Video(h.MediaPath);
        var agent = h.Dispatcher();
        var paths = new JsonObject { ["rutas"] = new JsonArray(h.MediaPath) };
        await agent.ExecuteAsync("medios.importar", Json(paths.ToJsonString()));
        string id = Assert.Single(h.Session.Project.Media).Id;
        await agent.ExecuteAsync("medios.quitar", Json(new JsonObject { ["medio"] = id }.ToJsonString()), confirm: true);
        Assert.Empty(h.Session.Project.Media);
        await agent.ExecuteAsync("deshacer");
        Assert.Single(h.Session.Project.Media);
        await agent.ExecuteAsync("deshacer");
        Assert.Empty(h.Session.Project.Media);
    });

    private sealed class PausedProber(FakeProber inner) : IMediaProber
    {
        public readonly TaskCompletionSource Reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Resume = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public MediaProbeResult Probe(string path)
        {
            Reading.TrySetResult();
            if (!Resume.Task.Wait(TimeSpan.FromSeconds(30))) throw new TimeoutException();
            return inner.Probe(path);
        }
    }

    [Theory]
    [InlineData("existente")]
    [InlineData("ilegible")]
    [InlineData("nuevo")]
    [InlineData("sala")]
    public void Una_importacion_en_curso_respeta_el_paso_de_la_persona_y_la_sala(string mode) => UiThread.Run(async () =>
    {
        var inner = new FakeProber();
        var prober = new PausedProber(inner);
        using var h = new AgentCatalogTests.Harness(populated: true, prober: prober);
        string path = mode == "existente" ? h.MediaPath : h.Directory.File("otro.mp4");
        if (mode != "ilegible") inner.Video(path);
        var agent = h.Dispatcher();
        var args = new JsonObject { ["rutas"] = new JsonArray(path) };
        var call = agent.ExecuteAsync("medios.importar", Json(args.ToJsonString()));
        try
        {
            await prober.Reading.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(h.Session.Execute(Edits.AddMarker(h.Session.SequenceId, Time.FromSeconds(2), ids: h.Ids)));
            if (mode == "sala") h.Session.CollabHistory = new RoomHistory();
        }
        finally { prober.Resume.TrySetResult(); }

        if (mode == "sala")
        {
            Assert.Equal(AgentErrorCodes.InRoom, await CodeOf(() => call));
            h.Session.CollabHistory = null;
        }
        else
        {
            await call;
            if (mode == "nuevo") await agent.ExecuteAsync("deshacer");
        }
        Assert.Single(h.Session.Project.Media);
        Assert.Equal(AgentErrorCodes.NotPossible, await CodeOf(() => agent.ExecuteAsync("deshacer")));
        Assert.Single(h.Session.Sequence.Markers);
    });

    [Fact]
    public void Accion_ConPasoDeLaPersonaDuranteLaEspera_NoSeApropiaDelHistorial() => UiThread.Run(async () =>
    {
        EditorSession session = NewSession();
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        AgentOrder action = new("accion-con-espera", AgentOrderKind.Action, "", "")
        {
            Run = async (ctx, _, _) =>
            {
                var step = Edits.AddMarker(ctx.Session.SequenceId, Time.FromSeconds(3), ids: ctx.Session.Ids);
                Assert.True(ctx.Session.Execute(step));
                ctx.OwnStep?.Invoke(step);
                waiting.SetResult();
                await resume.Task;
                return new JsonObject();
            },
        };
        var agent = new AgentDispatcher(session, new AppSettings(), new AgentPaths([]), PostHere(), [.. Orders, action]);
        Task<JsonObject> call = agent.ExecuteAsync(action.Name);
        await waiting.Task;
        try
        {
            Assert.False(call.IsCompleted);
            Assert.True(session.Execute(Edits.AddMarker(session.SequenceId, Time.FromSeconds(7), ids: session.Ids)));
        }
        finally
        {
            resume.SetResult();
            await call;
        }

        ICommand person = session.History.UndoCommands[^1];
        Assert.Equal(AgentErrorCodes.NotPossible, await CodeOf(() => agent.ExecuteAsync("deshacer")));
        Assert.Equal(2, session.History.Count);
        Assert.Same(person, session.History.UndoCommands[^1]);
        Assert.Equal([Time.FromSeconds(3), Time.FromSeconds(7)], session.Sequence.Markers.Select(m => m.Time));
        Assert.Equal(0, session.History.RedoCount);
    });

    [Fact]
    public void Accion_ConHistorialLleno_ConservaLaPropiedadDelPasoYLoDeshace() => UiThread.Run(async () =>
    {
        EditorSession session = NewSession();
        Assert.Equal(500, session.History.Limit);
        for (int i = 0; i < 500; i++)
        {
            Assert.True(session.Execute(Edits.AddMarker(session.SequenceId, Time.FromSeconds(i + 10), ids: session.Ids)));
        }

        Assert.Equal(500, session.History.Count);
        var before = session.Sequence.Markers.Select(m => m.Time).ToArray();
        AgentDispatcher agent = Dispatcher(session);
        await agent.ExecuteAsync("accion-con-paso");
        Assert.Equal(500, session.History.Count);
        Assert.Equal(501, session.Sequence.Markers.Count);
        await agent.ExecuteAsync("deshacer");
        Assert.Equal(before, session.Sequence.Markers.Select(m => m.Time));
        Assert.Equal(499, session.History.Count);
        Assert.Equal(1, session.History.RedoCount);
    });

    [Fact]
    public void Borrar_pide_confirmacion_a_la_persona_o_en_la_llamada() => UiThread.Run(async () =>
    {
        EditorSession session = NewSession();

        Assert.Equal(AgentErrorCodes.NeedsConfirmation, await CodeOf(() => Dispatcher(session).ExecuteAsync("borra")));
        Assert.True((bool)(await Dispatcher(session).ExecuteAsync("borra", confirm: true))["hecho"]!);
        Assert.Equal(AgentErrorCodes.NotPossible, await CodeOf(() => Dispatcher(session, ask: _ => Task.FromResult(false)).ExecuteAsync("borra")));
        // Con la app abierta el agente no se confirma a sí mismo: decide la persona.
        Assert.Equal(AgentErrorCodes.NotPossible, await CodeOf(() => Dispatcher(session, ask: _ => Task.FromResult(false)).ExecuteAsync("borra", confirm: true)));
        Assert.True((bool)(await Dispatcher(session, ask: _ => Task.FromResult(true)).ExecuteAsync("borra"))["hecho"]!);
    });

    [Fact]
    public void Errores_de_orden_argumentos_y_proyecto() => UiThread.Run(async () =>
    {
        EditorSession session = NewSession();
        AgentDispatcher agent = Dispatcher(session);

        Assert.Equal(AgentErrorCodes.UnknownOrder, await CodeOf(() => agent.ExecuteAsync("formatear-disco")));
        Assert.Equal(AgentErrorCodes.Arguments, await CodeOf(() => agent.ExecuteAsync("marca", Json("{}"))));
        Assert.Equal(AgentErrorCodes.Arguments, await CodeOf(() => agent.ExecuteAsync("marca", Json("[1]"))));
        Assert.Equal(AgentErrorCodes.ProjectChanged, await CodeOf(() => agent.ExecuteAsync("marca", Json("""{"t": 1}"""), project: "otro")));
        Assert.Empty(session.Sequence.Markers);
    });

    [Fact]
    public void Solo_valen_las_rutas_de_una_carpeta_autorizada()
    {
        using TempDirectory allowed = new();
        using TempDirectory other = new();
        AgentPaths paths = new([allowed.Path]);

        Assert.Equal(allowed.File("clip.mp4"), paths.Authorize(allowed.File("clip.mp4")));
        Assert.Equal(AgentErrorCodes.OutsideFolder, Assert.Throws<AgentException>(() => paths.Authorize(other.File("clip.mp4"))).Code);
        Assert.Equal(AgentErrorCodes.OutsideFolder, Assert.Throws<AgentException>(() => paths.Authorize(Path.Combine(allowed.Path, "..", "fuera.mp4"))).Code);
        Assert.Equal(AgentErrorCodes.OutsideFolder, Assert.Throws<AgentException>(() => paths.Authorize(allowed.Path + "-vecina\\clip.mp4")).Code);
        Assert.Equal(AgentErrorCodes.Arguments, Assert.Throws<AgentException>(() => paths.Authorize("clip.mp4")).Code);
        Assert.Equal(AgentErrorCodes.Arguments, Assert.Throws<AgentException>(() => paths.Authorize(@"\\?\" + allowed.File("clip.mp4"))).Code);
        Assert.Equal(AgentErrorCodes.Arguments, Assert.Throws<AgentException>(() => paths.Authorize(allowed.File("clip.mp4:oculto"))).Code);
        Assert.Equal(AgentErrorCodes.Arguments, Assert.Throws<AgentException>(() => paths.Authorize(@"\\servidor\recurso\clip.mp4:oculto")).Code);
        Assert.Equal(AgentErrorCodes.OutsideFolder, Assert.Throws<AgentException>(() => new AgentPaths([]).Authorize(allowed.File("clip.mp4"))).Code);
    }

    [Fact]
    public void Una_union_dentro_de_la_carpeta_autorizada_no_vale()
    {
        using TempDirectory allowed = new();
        using TempDirectory other = new();
        string link = allowed.File("enlace");
        try
        {
            Directory.CreateSymbolicLink(link, other.Path);
        }
        catch (IOException)
        {
            return; // Sin permiso para crear enlaces en este equipo.
        }
        catch (UnauthorizedAccessException)
        {
            return;
        }

        Assert.Equal(AgentErrorCodes.OutsideFolder, Assert.Throws<AgentException>(() => new AgentPaths([allowed.Path]).Authorize(Path.Combine(link, "clip.mp4"))).Code);
    }

    [Fact]
    public void Sin_el_interruptor_la_app_no_abre_ninguna_tuberia() => UiThread.Run(async () =>
    {
        using TempDirectory data = new();
        AppSettings settings = new();

        Assert.False(settings.AgentGate);
        await using AgentGate? gate = AgentGate.Open(settings, NewSession(), PostHere(), data.Path, orders: Orders);

        Assert.Null(gate);
        Assert.DoesNotContain(Directory.GetFiles(@"\\.\pipe\"), p => Path.GetFileName(p).StartsWith(AgentGate.PipePrefix + Environment.ProcessId + "-", StringComparison.Ordinal));
        Assert.False(Directory.Exists(Path.Combine(data.Path, "agentes")));
    });

    [Fact]
    public void Con_el_interruptor_la_puerta_atiende_solo_con_el_token() => UiThread.Run(async () =>
    {
        using TempDirectory data = new();
        EditorSession session = NewSession();
        string discovery;
        string pipeName;
        string token;
        await using (AgentGate gate = AgentGate.Open(new AppSettings { AgentGate = true }, session, PostHere(), data.Path, orders: Orders)!)
        {
            discovery = gate.DiscoveryPath;
            pipeName = gate.PipeName;
            token = gate.Token;

            // El archivo de la puerta dice dónde y con qué token; se lee compartiendo, porque la app lo tiene abierto.
            using (FileStream file = new(discovery, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (JsonDocument published = JsonDocument.Parse(file))
            {
                Assert.Equal(pipeName, published.RootElement.GetProperty("tuberia").GetString());
                Assert.Equal(token, published.RootElement.GetProperty("token").GetString());
            }

            // Un cliente que conecta y cuelga no deja la puerta sorda.
            for (int i = 0; i < 3; i++)
            {
                await using NamedPipeClientStream rude = new(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await rude.ConnectAsync(10_000);
            }

            // Antes de autenticar no se atiende nada, y la conexión se corta.
            await using (ModuleClient early = await Connect(pipeName))
            {
                Assert.Equal(AgentErrorCodes.Unauthenticated, (await Assert.ThrowsAsync<ModuleCallException>(() => early.InvokeAsync("ejecutar", Json("""{"orden": "marca", "args": {"t": 1}}""")))).Code);
                await Assert.ThrowsAnyAsync<Exception>(() => early.InvokeAsync("autenticar", Json($$"""{"token": "{{token}}"}""")).WaitAsync(TimeSpan.FromSeconds(20)));
            }

            await using (ModuleClient wrong = await Connect(pipeName))
            {
                Assert.Equal(AgentErrorCodes.Unauthenticated, (await Assert.ThrowsAsync<ModuleCallException>(() => wrong.InvokeAsync("autenticar", Json("""{"token": "0000"}""")))).Code);
            }

            Assert.Empty(session.Sequence.Markers);

            await using (ModuleClient good = await Connect(pipeName))
            {
                await good.InvokeAsync("autenticar", Json($$"""{"token": "{{token}}"}"""));
                ModuleResult catalog = await good.InvokeAsync("ordenes");
                Assert.Equal(Orders.Count, catalog.Value!.Value.GetProperty("ordenes").GetArrayLength());
                foreach (string invalid in new[]
                {
                    """{"orden":"marca","args":{"t":1},"simular":"true"}""",
                    """{"orden":"marca","args":{"t":1},"simular":true,"simular":false}""",
                    """{"orden":"marca","args":{"t":1},"simulaar":true}""",
                    """{"orden":"marca","args":{"t":1},"confirmar":1}""",
                    """{"orden":"marca","args":{"t":1},"proyecto":123}""",
                })
                {
                    Assert.Equal(AgentErrorCodes.Arguments, (await Assert.ThrowsAsync<ModuleCallException>(() =>
                        good.InvokeAsync("ejecutar", Json(invalid)))).Code);
                }
                Assert.Empty(session.Sequence.Markers);
                await good.InvokeAsync("ejecutar", Json("""{"orden":"marca","args":{"t":1},"simular":null,"confirmar":null}"""));
                Assert.Single(session.Sequence.Markers);
                Assert.Equal(AgentErrorCodes.Arguments, (await Assert.ThrowsAsync<ModuleCallException>(() => good.InvokeAsync("consultar", Json("""{"que": "marca"}""")))).Code);
                Assert.Equal(session.Project.Id, (await good.InvokeAsync("consultar", Json("""{"que": "estado"}"""))).Value!.Value.GetProperty("proyecto").GetString());
            }

            string audit = await File.ReadAllTextAsync(Path.Combine(data.Path, "agentes", "registro.jsonl"));
            Assert.Contains("\"marca\"", audit, StringComparison.Ordinal);
            Assert.Contains("puerta.negada", audit, StringComparison.Ordinal);
            Assert.DoesNotContain(token, audit, StringComparison.Ordinal);
        }

        // Al cerrar no queda ni el archivo ni la tubería.
        Assert.False(File.Exists(discovery));
        Assert.DoesNotContain(Directory.GetFiles(@"\\.\pipe\"), p => Path.GetFileName(p) == pipeName);
    });

    [Fact]
    public void Quien_no_se_autentica_a_tiempo_queda_fuera() => UiThread.Run(async () =>
    {
        using TempDirectory data = new();
        await using AgentGate gate = AgentGate.Open(new AppSettings { AgentGate = true }, NewSession(), PostHere(), data.Path, orders: Orders)!;
        gate.AuthTimeout = TimeSpan.FromMilliseconds(300);

        await using ModuleClient idle = await Connect(gate.PipeName);
        await Task.Delay(TimeSpan.FromSeconds(1));

        await Assert.ThrowsAnyAsync<Exception>(() => idle.InvokeAsync("autenticar", Json($$"""{"token": "{{gate.Token}}"}""")).WaitAsync(TimeSpan.FromSeconds(20)));
    });

    private static async Task<ModuleClient> Connect(string pipeName)
    {
        NamedPipeClientStream pipe = new(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(10_000);
        return await ModuleClient.ConnectAsync(pipe);
    }

    private sealed class RoomHistory : ICollabHistory
    {
        public bool CanUndo => false;

        public bool CanRedo => false;

        public string? UndoDescription => null;

        public string? RedoDescription => null;

        public bool Undo() => false;

        public bool Redo() => false;
    }
}

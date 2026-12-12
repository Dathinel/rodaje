using System.Text.Json.Nodes;
using Rodaje.App.Services.Agents;
using Rodaje.App.Tests.Support;
using Rodaje.App.Views.Export;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;
using Rodaje.Export;
using Rodaje.Media.Export;
using static Rodaje.App.Tests.Agents.AgentCatalogTests;

namespace Rodaje.App.Tests.Agents;

public sealed class AgentJobsTests
{
    [Fact]
    public void DevuelveIdAntesDelFinal_YLaCopiaNoCambia() => UiThread.Run(async () =>
    {
        using var h = new JobsHarness();
        string before = ProjectSerializer.Serialize(h.Editor.Session.Project);
        JsonObject started = await h.Export().WaitAsync(TimeSpan.FromSeconds(10));
        string id = (string)started["trabajo"]!;
        Assert.Matches("^t[1-9][0-9]*$", id);
        Assert.Equal(h.Path, (string?)started["ruta"]);
        Assert.False(started.ContainsKey("cuadros"));
        Assert.False(h.Dispatcher.Jobs.WaitAsync().IsCompleted);
        JsonObject running = await h.Call("trabajo.estado", id);
        Assert.Equal("en-curso", (string?)running["estado"]);
        Assert.InRange((double)running["progreso"]!, 0, 1);
        Assert.False(h.Editor.Session.IsBusy);
        await h.Dispatcher.ExecuteAsync("clip.cortar", Args("""{"clip":"clip-a","t":1}"""));
        Assert.Equal(before, ProjectSerializer.Serialize(Assert.Single(h.Runner.Started).Request.Project));

        h.Verified.Set();
        await h.Dispatcher.Jobs.WaitAsync();
        JsonObject finished = await h.Call("trabajo.estado", id);
        Assert.Equal("terminado", (string?)finished["estado"]);
        Assert.Equal(1, (double)finished["progreso"]!);
        Assert.Equal(240, (long)finished["cuadros"]!);
        Assert.Equal(8, (double)finished["duracion"]!);
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Call("trabajo.cancelar", id));
        Assert.Equal(AgentErrorCodes.NotPossible, error.Code);
        JsonObject record = Assert.Single(h.Ends());
        Assert.Equal(id, (string?)record["trabajo"]);
        Assert.Equal("terminado", (string?)record["estado"]);
        Assert.Equal(h.Path, (string?)record["ruta"]);
    });

    [Fact]
    public void Cancelar_LiberaElTurno_YElCierreCancela() => UiThread.Run(async () =>
    {
        using var h = new JobsHarness(slow: true);
        string first = (string)(await h.Export())["trabajo"]!;
        JsonObject canceled = await h.Call("trabajo.cancelar", first);
        Assert.Equal("cancelado", (string?)canceled["estado"]);
        Assert.False(canceled.ContainsKey("cuadros"));
        string second = (string)(await h.Export())["trabajo"]!;
        await AgentDispatcher.CloseJobsAsync(h.Editor.Session);
        Assert.Equal("cancelado", (string?)(await h.Call("trabajo.estado", second))["estado"]);
        Assert.Equal(2, h.Ends().Length);
    });

    [Fact]
    public void Cancelar_ConElArchivoYaEscrito_LoDejaTerminado() => UiThread.Run(async () =>
    {
        using var h = new JobsHarness();
        string id = (string)(await h.Export())["trabajo"]!;
        await h.Inspecting.Task;
        Task<JsonObject> cancel = h.Call("trabajo.cancelar", id);
        // La orden llega por el hilo de la interfaz: se suelta la comprobación cuando la cancelación ya está pedida.
        for (int i = 0; i < 1000 && !h.Dispatcher.Jobs.CancelRequested; i++) await Task.Delay(10);
        Assert.True(h.Dispatcher.Jobs.CancelRequested);
        h.Verified.Set();
        JsonObject state = await cancel;
        Assert.Equal("terminado", (string?)state["estado"]);
        Assert.True(state.ContainsKey("cuadros"));
    });

    [Fact]
    public void ApagarLaPuerta_CancelaElTrabajo_YDejaExportarDespues() => UiThread.Run(async () =>
    {
        using var h = new JobsHarness(slow: true);
        string id = (string)(await h.Export())["trabajo"]!;
        Assert.Equal(1, AgentDispatcher.ActiveJobs(h.Editor.Session));
        h.Dispatcher.Jobs.CancelRunning();
        await h.Dispatcher.Jobs.WaitAsync();
        Assert.Equal("cancelado", (string?)(await h.Call("trabajo.estado", id))["estado"]);
        Assert.Equal(0, AgentDispatcher.ActiveJobs(h.Editor.Session));
        await h.Export();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OtraExportacion_DevuelveOcupado(bool wait) => UiThread.Run(async () =>
    {
        using var h = new JobsHarness();
        await h.Export();
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Export(wait));
        Assert.Equal(AgentErrorCodes.Busy, error.Code);
        Assert.Single(h.Runner.Started);
    });

    [Theory]
    [InlineData("trabajo.estado")]
    [InlineData("trabajo.cancelar")]
    public void IdInexistente_UsaElCodigoDelCatalogo(string order) => UiThread.Run(async () =>
    {
        using var h = new JobsHarness();
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Call(order, "t-inexistente"));
        Assert.Equal(AgentErrorCodes.Arguments, error.Code);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Fallo_NoRevelaDetalle_YLoAudita(bool verifier) => UiThread.Run(async () =>
    {
        using var h = new JobsHarness(fail: !verifier);
        h.FailVerification = verifier;
        h.Verified.Set();
        string id = (string)(await h.Export())["trabajo"]!;
        await h.Dispatcher.Jobs.WaitAsync();
        JsonObject failed = await h.Call("trabajo.estado", id);
        Assert.Equal("fallido", (string?)failed["estado"]);
        Assert.Equal("No se pudo terminar la exportación. El detalle está en el registro de agentes.", (string?)failed["mensaje"]);
        Assert.DoesNotContain("secreto", failed.ToJsonString(), StringComparison.Ordinal);
        Assert.Contains("secreto", (string)Assert.Single(h.Ends())["detalle"]!, StringComparison.Ordinal);
    });

    [Fact]
    public void Lista_Ordenada_ConservaVeinteAcabadosYElActual() => UiThread.Run(async () =>
    {
        using var h = new JobsHarness(slow: true);
        var ids = new List<string>();
        for (int i = 0; i < 22; i++)
        {
            string id = (string)(await h.Export())["trabajo"]!;
            ids.Add(id);
            await h.Call("trabajo.cancelar", id);
        }
        string running = (string)(await h.Export())["trabajo"]!;
        JsonArray listed = (await h.Dispatcher.ExecuteAsync("trabajos"))["trabajos"]!.AsArray();
        Assert.Equal(ids.Skip(2).Append(running), listed.Select(j => (string)j!["trabajo"]!));
        Assert.Equal("en-curso", (string?)listed[^1]!["estado"]);
        Assert.All(listed.Take(20), j => Assert.Equal("cancelado", (string?)j!["estado"]));
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Call("trabajo.estado", ids[0]));
        Assert.Equal(AgentErrorCodes.Arguments, error.Code);
    });

    [Fact]
    public void DesconectarLaLlamada_NoCancelaElTrabajo() => UiThread.Run(async () =>
    {
        using var h = new JobsHarness();
        using var connection = new CancellationTokenSource();
        string id = (string)(await h.Dispatcher.ExecuteAsync("exportar", h.ExportArgs(false), cancellationToken: connection.Token))["trabajo"]!;
        await connection.CancelAsync();
        Assert.Equal("en-curso", (string?)(await h.Call("trabajo.estado", id))["estado"]);
        h.Verified.Set();
        await h.Dispatcher.Jobs.WaitAsync();
        Assert.Equal("terminado", (string?)(await h.Call("trabajo.estado", id))["estado"]);
    });

    [Theory]
    [InlineData(null)]
    [InlineData(true)]
    public void ExportacionNormal_EsperaYSigueSinId(bool? wait) => UiThread.Run(async () =>
    {
        using var h = new JobsHarness();
        Task<JsonObject> pending = h.Export(wait);
        await h.Inspecting.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(pending.IsCompleted);
        h.Verified.Set();
        JsonObject result = await pending;
        Assert.False(result.ContainsKey("trabajo"));
        Assert.Equal(240, (long)result["cuadros"]!);
        Assert.Empty((await h.Dispatcher.ExecuteAsync("trabajos"))["trabajos"]!.AsArray());
        Assert.Empty(h.Ends());
    });

    [Fact]
    public void ConsultasYCancelacion_DepuranLaRutaConLosPermisosActuales() => UiThread.Run(async () =>
    {
        using var h = new JobsHarness(slow: true);
        string id = (string)(await h.Export())["trabajo"]!;
        h.Editor.Paths.Resolve = _ => throw new AgentException(AgentErrorCodes.OutsideFolder, "Fuera");
        JsonObject state = await h.Call("trabajo.estado", id);
        JsonNode listed = Assert.Single((await h.Dispatcher.ExecuteAsync("trabajos"))["trabajos"]!.AsArray())!;
        JsonObject canceled = await h.Call("trabajo.cancelar", id);
        foreach (JsonNode result in new JsonNode[] { state, listed, canceled })
        {
            Assert.Null(result["ruta"]);
            Assert.Equal("salida.mp4", (string?)result["nombre"]);
            Assert.DoesNotContain(h.Editor.Directory.Path, result.ToJsonString(), StringComparison.Ordinal);
        }
    });

    [Fact]
    public void SimularYValidar_NoCreanTrabajo() => UiThread.Run(async () =>
    {
        using var h = new JobsHarness();
        AgentException simulated = await Assert.ThrowsAsync<AgentException>(() => h.Dispatcher.ExecuteAsync("exportar", h.ExportArgs(false), simulate: true));
        Assert.Equal(AgentErrorCodes.NotSimulable, simulated.Code);
        var invalid = JsonNode.Parse(h.ExportArgs(false).GetRawText())!.AsObject();
        invalid["esperar"] = "false";
        Assert.Equal(AgentErrorCodes.Arguments, (await Assert.ThrowsAsync<AgentException>(() => h.Dispatcher.ExecuteAsync("exportar", Args(invalid.ToJsonString())))).Code);
        await File.WriteAllTextAsync(h.Path, "original");
        Assert.Equal(AgentErrorCodes.NeedsConfirmation, (await Assert.ThrowsAsync<AgentException>(() => h.Export())).Code);
        h.Editor.Paths.Resolve = _ => throw new AgentException(AgentErrorCodes.OutsideFolder, "Fuera");
        Assert.Equal(AgentErrorCodes.OutsideFolder, (await Assert.ThrowsAsync<AgentException>(() => h.Export())).Code);
        Assert.Empty((await h.Dispatcher.ExecuteAsync("trabajos"))["trabajos"]!.AsArray());
        Assert.Empty(h.Runner.Started);
    });

    private sealed class JobsHarness : IDisposable
    {
        public Harness Editor { get; } = new(populated: true);
        public ManualResetEventSlim Verified { get; } = new();
        public TaskCompletionSource Inspecting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public SimulatedExportRunner Runner { get; }
        public AgentDispatcher Dispatcher { get; }
        public AgentAudit Audit { get; }
        public bool FailVerification { get; set; }
        public string Path => Editor.Directory.File("salida.mp4");

        public JobsHarness(bool slow = false, bool fail = false)
        {
            Runner = new SimulatedExportRunner
            {
                FramesPerSecond = slow ? 1 : 100000,
                Step = TimeSpan.FromMilliseconds(1),
                FailWith = fail ? new ExportException(ExportErrorCode.EncoderMissing, @"detalle secreto C:\privado\medio.mp4") : null,
            };
            SynchronizationContext ui = SynchronizationContext.Current!;
            Audit = new AgentAudit(Editor.Directory.Path);
            Dispatcher = new AgentDispatcher(Editor.Session, Editor.Settings, Editor.Paths, a => ui.Post(_ => a(), null), AgentCatalog.Orders, Audit)
            {
                ExportRunner = Runner,
                InspectExport = (_, ct) =>
                {
                    Inspecting.TrySetResult();
                    Verified.Wait(ct);
                    if (FailVerification) throw new IOException(@"ffprobe: secreto C:\privado\interno.txt");
                    return new ExportReport("mp4", 8, 123, true,
                        new ExportVideoReport("h264", null, 320, 180, "yuv420p", null, null, null, null, null, Rational.Fps30,
                            240, 0, 8, 30, 8, false), null, 0, new Dictionary<string, string>());
                },
            };
        }

        public System.Text.Json.JsonElement ExportArgs(bool? wait)
        {
            var args = new JsonObject { ["ruta"] = Path, ["codec"] = "h264", ["ancho"] = 320, ["alto"] = 180 };
            if (wait is { } value) args["esperar"] = value;
            return Args(args.ToJsonString());
        }

        public Task<JsonObject> Export(bool? wait = false) => Dispatcher.ExecuteAsync("exportar", ExportArgs(wait));
        public Task<JsonObject> Call(string name, string id) => Dispatcher.ExecuteAsync(name, Args(new JsonObject { ["id"] = id }.ToJsonString()));
        public JsonObject[] Ends() => !File.Exists(Audit.FilePath) ? [] : [.. File.ReadAllLines(Audit.FilePath)
            .Select(l => JsonNode.Parse(l)!.AsObject()).Where(l => (string?)l["orden"] == "trabajo.fin")
            .Select(l => JsonNode.Parse((string)l["resultado"]!)!.AsObject())];

        public void Dispose()
        {
            Verified.Set(); // La comprobación ya no se cancela: sin esto el cierre esperaría para siempre.
            Dispatcher.Jobs.CloseAsync().GetAwaiter().GetResult();
            Verified.Dispose();
            Editor.Dispose();
        }
    }
}

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Rodaje.App.Services;
using Rodaje.App.Services.Agents;
using Rodaje.App.Services.Settings;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Commands;
using Rodaje.Core.Effects;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.Agents;

public sealed partial class AgentCatalogTests
{
    internal static JsonElement Args(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    internal static AgentOrder Order(string name) => AgentCatalog.Find(name) ?? throw new InvalidOperationException(name);

    internal sealed class Paths : IAgentPaths
    {
        public List<string> Seen { get; } = [];
        public Func<string, string> Resolve { get; set; } = Path.GetFullPath;

        public string Authorize(string path)
        {
            Seen.Add(path);
            return Resolve(path);
        }
    }

    internal sealed class Harness : IDisposable
    {
        public TempDirectory Directory { get; } = new();
        public FakeProber Prober { get; } = new();
        public FakeDialogs Dialogs { get; } = new();
        public SequentialIdGenerator Ids { get; } = new();
        public AppSettings Settings { get; } = new();
        public Paths Paths { get; } = new();
        public EditorSession Session { get; }
        public string MediaPath => Directory.File("medio.mp4");
        public AgentEditContext Edit => new(Session.Project, Session.SequenceId, Settings, Ids);
        public AgentRunContext Run(bool confirmed = false) => new(Session, Settings, Paths, confirmed);
        public Clip Clip => Session.Sequence.FindClip("clip-a")!.Value.Clip;
        public Track Track => Session.Sequence.VideoTracks[0];

        public Harness(bool populated = false, IMediaProber? prober = null)
        {
            Session = new EditorSession(new FakePlayback(), prober ?? Prober, Dialogs, Ids);
            if (!populated)
            {
                return;
            }

            var media = new MediaRef { Id = "media-test", Path = MediaPath };
            MediaSamples.Video(MediaPath, 20, 320, 180, Rational.Fps30, false).ApplyTo(media);
            Assert.True(Session.Execute(new AddMediaCommand(media)));
            Assert.True(Session.Execute(Edits.InsertMedia(Session.SequenceId, media.Id, Time.FromSeconds(2), Time.FromSeconds(6),
                Track.Id, Time.Zero, ids: Ids)));
            Track.Clips[0].Id = "clip-a";
            Assert.True(Session.Execute(Edits.InsertMedia(Session.SequenceId, media.Id, Time.FromSeconds(6), Time.FromSeconds(10),
                Track.Id, Time.FromSeconds(4), ids: Ids)));
            Track.Clips[1].Id = "clip-b";
            Assert.True(Session.Execute(Edits.AddEffect(Session.SequenceId, "clip-a", BuiltInEffects.Transform, ids: Ids)));
            Clip.Effects.Single().Id = "effect-test";
        }

        public Task<JsonObject> Call(string name, string json = "{}", bool confirmed = false) =>
            Order(name).Run!(Run(confirmed), Args(json), CancellationToken.None);

        public AgentDispatcher Dispatcher(IAgentPaths? paths = null, Func<string, Task<bool>>? ask = null)
        {
            SynchronizationContext ui = SynchronizationContext.Current!;
            return new AgentDispatcher(Session, Settings, paths ?? Paths, a => ui.Post(_ => a(), null), AgentCatalog.Orders) { AskPerson = ask };
        }

        public Task<JsonObject> Execute(string name, string json = "{}", bool confirmed = false) =>
            Dispatcher().ExecuteAsync(name, Args(json), confirm: confirmed);

        public void Dispose() => Directory.Dispose();
    }

    public static TheoryData<string, string> EditCases => new()
    {
        { "clip.anadir", """{"medio":"media-test","entrada":1.01,"salida":3.01}""" },
        { "clip.cortar", """{"clip":"clip-a","t":2.01}""" },
        { "clip.recortar", """{"clip":"clip-a","inicio":1.01,"fin":3.01}""" },
        { "clip.mover", """{"clip":"clip-a","t":9.01}""" },
        { "clip.borrar", """{"clips":["clip-a"],"ripple":true}""" },
        { "transicion.poner", """{"clip":"clip-a","duracion":0.51}""" },
        { "efecto.anadir", """{"clip":"clip-a","efecto":"rodaje.blur"}""" },
        { "efecto.parametro", """{"clip":"clip-a","efecto":"effect-test","parametro":"scale","valor":2}""" },
        { "titulo.insertar", """{"texto":"Hola","t":1.01,"duracion":2.01,"estilo":{"size":72}}""" },
    };

    [Theory]
    [MemberData(nameof(EditCases))]
    public void Edicion_AplicaLoPedidoYDeshaceTodo(string name, string json) => UiThread.Run(() =>
    {
        using var h = new Harness(populated: true);
        string before = ProjectSerializer.Serialize(h.Session.Project);
        ICommand command = Order(name).Build!(h.Edit, Args(json));
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
        var history = new UndoStack(h.Session.Project);
        history.Execute(command);
        Assert.NotEqual(before, ProjectSerializer.Serialize(h.Session.Project));
        switch (name)
        {
            case "clip.anadir":
                Clip appended = h.Track.Clips[^1];
                Assert.Equal(Time.FromSeconds(8), appended.Start);
                Assert.Equal(Time.FromSeconds(1), appended.SourceIn);
                Assert.Equal(Time.FromSeconds(3), appended.SourceOut);
                break;
            case "clip.cortar":
                Assert.Equal(Time.FromSeconds(2), h.Clip.End);
                Assert.Equal(3, h.Track.Clips.Count);
                Assert.Single(Assert.IsType<SequenceEditCommand>(command).CreatedIds);
                break;
            case "clip.recortar":
                Assert.Equal(Time.FromSeconds(1), h.Clip.Start);
                Assert.Equal(Time.FromSeconds(3), h.Clip.End);
                break;
            case "clip.mover":
                Assert.Equal(Time.FromSeconds(9), h.Clip.Start);
                break;
            case "clip.borrar":
                Assert.Equal("clip-b", Assert.Single(h.Track.Clips).Id);
                Assert.Equal(Time.Zero, h.Track.Clips[0].Start);
                break;
            case "transicion.poner":
                TransitionInstance transition = Assert.Single(h.Track.Transitions);
                Assert.Equal(BuiltInTransitions.Crossfade, transition.Type);
                Assert.Equal(Time.FromSeconds(0.5), transition.Duration);
                break;
            case "efecto.anadir":
                Assert.Contains(h.Clip.Effects, e => e.Type == BuiltInEffects.Blur);
                break;
            case "efecto.parametro":
                Assert.Equal(2, h.Clip.Effects[0].Parameters["scale"].Value);
                break;
            case "titulo.insertar":
                Clip title = Assert.Single(h.Session.Sequence.AllTracks.SelectMany(t => t.Clips), c => c.Generator is not null);
                Assert.Equal("Hola", title.Generator!.Text);
                Assert.Equal(72, title.Generator.Style!.Size);
                Assert.Equal(Time.FromSeconds(1), title.Start);
                Assert.Equal(Time.FromSeconds(2), title.Duration);
                break;
        }

        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
        Assert.True(history.Redo());
        Assert.NotEqual(before, ProjectSerializer.Serialize(h.Session.Project));
    });

    public static IEnumerable<object[]> EditIdCases => EditCases.Where(c => (string)c[0] != "titulo.insertar");

    [Theory]
    [MemberData(nameof(EditIdCases))]
    public void Edicion_IdInexistente_NoCambiaProyecto(string name, string json) => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        var args = JsonNode.Parse(json)!.AsObject();
        if (name == "clip.anadir")
        {
            args["medio"] = "media-inexistente";
        }
        else if (name == "clip.borrar")
        {
            args["clips"] = new JsonArray("clip-a", "clip-inexistente");
        }
        else
        {
            args["clip"] = "clip-inexistente";
        }

        string before = ProjectSerializer.Serialize(h.Session.Project);
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Execute(name, args.ToJsonString()));
        Assert.Equal(AgentErrorCodes.Arguments, error.Code);
        Assert.Contains("No existe", error.Message, StringComparison.Ordinal);
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
    });

    [Fact]
    public void Estado_DescribeSesionSinCambiarla() => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        string before = ProjectSerializer.Serialize(h.Session.Project);
        JsonObject result = await h.Call("estado");
        Assert.Equal(1, result["apiVersion"]!.GetValue<int>());
        Assert.Equal(h.Session.SequenceId, result["secuencia"]!["id"]!.GetValue<string>());
        Assert.Equal(8, result["secuencia"]!["duracion"]!.GetValue<double>());
        Assert.True(result["puedeDeshacer"]!.GetValue<bool>());
        Assert.True(result["proyecto"]!["modificado"]!.GetValue<bool>());
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
    });

    [Fact]
    public void Secuencia_DescribePistasEfectosTransicionesYAutorizaRutas() => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        h.Session.History.Execute(Order("transicion.poner").Build!(h.Edit, Args("""{"clip":"clip-a"}""")));
        string before = ProjectSerializer.Serialize(h.Session.Project);
        string normalized = h.Directory.File("autorizado.mp4");
        h.Paths.Resolve = _ => normalized;
        JsonObject result = await h.Call("secuencia");
        JsonNode track = result["pistas"]!.AsArray().First(t => t!["id"]!.GetValue<string>() == h.Track.Id)!;
        Assert.Equal(2, track["clips"]!.AsArray().Count);
        Assert.Single(track["transiciones"]!.AsArray());
        Assert.Equal("effect-test", track["clips"]![0]!["efectos"]![0]!["id"]!.GetValue<string>());
        Assert.Equal(normalized, result["medios"]![0]!["ruta"]!.GetValue<string>());
        Assert.Contains(h.MediaPath, h.Paths.Seen);
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
    });

    [Fact]
    public void Efectos_ListaTiposYParametros_YSeSerializa() => UiThread.Run(async () =>
    {
        using var h = new Harness();
        JsonObject result = await h.Call("efectos");
        JsonArray effects = result["efectos"]!.AsArray();
        Assert.Equal(Rodaje.Core.Effects.EffectRegistry.All.Length, effects.Count);
        Assert.Contains(effects, e => e!["transicion"]!.GetValue<bool>());
        Assert.Contains(effects, e => e!["parametros"]!.AsArray().Count > 0);
        Assert.NotEmpty(result.ToJsonString()); // Un infinito sin tratar haría fallar la serialización.
    });

    [Fact]
    public void Ordenes_DevuelveTodoElCatalogo() => UiThread.Run(async () =>
    {
        using var h = new Harness();
        JsonObject result = await h.Call("ordenes");
        Assert.Equal(24, result["ordenes"]!.AsArray().Count);
        Assert.Equal(AgentCatalog.Orders.Select(o => o.Name), result["ordenes"]!.AsArray().Select(o => o!["nombre"]!.GetValue<string>()));
        Assert.False(h.Session.IsDirty);
    });

    [Fact]
    public void ProyectoNuevo_CreaConNombre() => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        h.Session.History.MarkClean();
        Project old = h.Session.Project;
        JsonObject result = await h.Call("proyecto.nuevo", """{"nombre":"Corto"}""");
        Assert.NotSame(old, h.Session.Project);
        Assert.Empty(h.Session.Project.Media);
        Assert.Equal("Corto", result["proyecto"]!["nombre"]!.GetValue<string>());
        Assert.Equal("Corto", h.Session.ProjectName);
        Assert.Equal(0, h.Dialogs.Asked);
    });

    [Fact]
    public void ProyectoAbrir_UsaRutaAutorizadaYAbreContenido() => UiThread.Run(async () =>
    {
        using var h = new Harness();
        Project project = h.Session.Project.Clone();
        project.Name = "Abierto";
        string file = h.Directory.File("abierto.rodaje");
        ProjectSerializer.Save(project, file);
        h.Paths.Resolve = _ => file;
        JsonObject result = await h.Call("proyecto.abrir", """{"ruta":"alias"}""");
        Assert.Equal("Abierto", h.Session.ProjectName);
        Assert.Equal(file, h.Session.FilePath);
        Assert.Equal(file, result["proyecto"]!["ruta"]!.GetValue<string>());
        Assert.Contains("alias", h.Paths.Seen);
        Assert.False(h.Session.IsDirty);
    });

    [Fact]
    public void ProyectoGuardar_UsaRutaAutorizadaYGuardaContenido() => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        string file = h.Directory.File("guardado.rodaje");
        h.Paths.Resolve = _ => file;
        JsonObject result = await h.Call("proyecto.guardar", """{"ruta":"alias"}""");
        Assert.Equal(file, result["ruta"]!.GetValue<string>());
        Assert.Equal(2, ProjectSerializer.Load(file).Sequences[0].VideoTracks[0].Clips.Count);
        Assert.False(h.Session.IsDirty);
        Assert.Equal(0, h.Dialogs.SavePicks);
        Assert.Equal(file, (await h.Call("proyecto.guardar"))["ruta"]!.GetValue<string>());
    });

    [Fact]
    public void MediosImportar_UsaRutaAutorizadaYDevuelveImportadosYOmitidos() => UiThread.Run(async () =>
    {
        using var h = new Harness();
        h.Prober.Video(h.MediaPath);
        h.Paths.Resolve = p => p == "alias" ? h.MediaPath : Path.GetFullPath(p);
        JsonObject result = await h.Call("medios.importar", """{"rutas":["alias","no-existe.mp4"]}""");
        Assert.Equal(h.MediaPath, Assert.Single(h.Session.Project.Media).Path);
        Assert.Single(result["medios"]!.AsArray());
        Assert.Single(result["omitidos"]!.AsArray());
        Assert.Contains("alias", h.Paths.Seen);
    });

    [Fact]
    public void MediosQuitar_ConfirmadoQuitaSoloDeLaBiblioteca() => UiThread.Run(async () =>
    {
        using var h = new Harness();
        h.Prober.Video(h.MediaPath);
        string id = Assert.Single((await h.Session.ImportMediaAsync([h.MediaPath])).MediaIds);
        await h.Call("medios.quitar", $$"""{"medio":"{{id}}"}""", confirmed: true);
        Assert.Empty(h.Session.Project.Media);
    });

    [Fact]
    public void MediosQuitar_SinConfirmarNoTocaNada() => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        string before = ProjectSerializer.Serialize(h.Session.Project);
        int steps = h.Session.History.Count;
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Execute("medios.quitar", """{"medio":"media-test"}"""));
        Assert.Equal(AgentErrorCodes.NeedsConfirmation, error.Code);
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
        Assert.Equal(steps, h.Session.History.Count);
    });

    [Fact]
    public void MediosImportar_RechazoDeRutaNoIniciaNingunAnalisis() => UiThread.Run(async () =>
    {
        using var h = new Harness();
        h.Paths.Resolve = p => p == "rechazado" ? throw new AgentException(AgentErrorCodes.OutsideFolder, "Fuera de la carpeta.") : h.MediaPath;
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Execute("medios.importar", """{"rutas":["permitido","rechazado"]}"""));
        Assert.Equal(AgentErrorCodes.OutsideFolder, error.Code);
        Assert.Equal(0, h.Prober.Calls);
        Assert.Empty(h.Session.Project.Media);
    });

    [Theory]
    [InlineData("deshacer")]
    [InlineData("rehacer")]
    public void Historial_UsaLaSesionYDevuelveDescripcion(string name) => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        string before = ProjectSerializer.Serialize(h.Session.Project);
        const string description = "Agente · Cortar clip";
        Assert.True(h.Session.Execute(new CompositeCommand(description,
            [Order("clip.cortar").Build!(h.Edit, Args("""{"clip":"clip-a","t":2}"""))])));
        string after = ProjectSerializer.Serialize(h.Session.Project);
        if (name == "rehacer")
        {
            Assert.True(h.Session.Undo());
        }

        JsonObject result = await h.Call(name);
        Assert.Equal(description, result["descripcion"]!.GetValue<string>());
        Assert.Equal(name == "deshacer" ? before : after, ProjectSerializer.Serialize(h.Session.Project));
    });

    [Fact]
    public void Deshacer_NoDeshaceElPasoDeLaPersona() => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        string before = ProjectSerializer.Serialize(h.Session.Project);
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Execute("deshacer"));
        Assert.Equal(AgentErrorCodes.NotPossible, error.Code);
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
    });

    [Fact]
    public void Catalogo_CoincideConTablasDeLaDocumentacion()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "docs", "api-agentes.md")))
        {
            root = Path.GetDirectoryName(root);
        }

        Assert.NotNull(root);
        string document = File.ReadAllText(Path.Combine(root, "docs", "api-agentes.md"));
        string orders = document.Split("## Órdenes", StringSplitOptions.None)[1].Split("## Errores", StringSplitOptions.None)[0];
        string errors = document.Split("## Errores", StringSplitOptions.None)[1].Split("## Guiones", StringSplitOptions.None)[0];
        string[][] rows = [.. orders.Split('\n').Where(l => l.StartsWith("| `", StringComparison.Ordinal))
            .Select(l => l.Split('|').Select(c => c.Trim()).ToArray())];
        Assert.Equal(24, AgentCatalog.Orders.Count);
        Assert.Equal(rows.Select(r => r[1].Trim('`')), AgentCatalog.Orders.Select(o => o.Name));
        foreach (string[] row in rows)
        {
            AgentOrder order = Order(row[1].Trim('`'));
            Assert.Equal(row[2].Split(',')[0], order.Kind switch
            {
                AgentOrderKind.Query => "consulta", AgentOrderKind.Edit => "edición", _ => "acción",
            });
            Assert.Equal(row[3], order.Arguments);
            Assert.Equal(order.Kind == AgentOrderKind.Edit, order.Build is not null);
            Assert.Equal(order.Kind != AgentOrderKind.Edit, order.Run is not null);
        }

        foreach (string code in AgentErrorCodes.All)
        {
            Assert.Contains($"| `{code}` |", errors, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void NombresYCodigos_SonIdentificadoresEstablesAscii()
    {
        foreach (string name in AgentCatalog.Orders.Select(o => o.Name).Concat(AgentErrorCodes.All))
        {
            Assert.Matches(IdentifierPattern(), name);
        }

        Assert.Equal(AgentCatalog.Orders.Count, AgentCatalog.Orders.Select(o => o.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(AgentErrorCodes.All.Count, AgentErrorCodes.All.Distinct(StringComparer.Ordinal).Count());
    }

    [GeneratedRegex("^[a-z0-9]+(?:[.-][a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex IdentifierPattern();
}

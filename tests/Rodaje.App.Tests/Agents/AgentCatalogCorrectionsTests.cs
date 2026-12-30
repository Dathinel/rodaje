using System.Text.Json.Nodes;
using Rodaje.App.Services;
using Rodaje.App.Services.Agents;
using Rodaje.App.Services.LongActions;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Commands;
using Rodaje.Core.Effects;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;
using Rodaje.Media.Export;
using static Rodaje.App.Tests.Agents.AgentCatalogTests;

namespace Rodaje.App.Tests.Agents;

public sealed class AgentCatalogCorrectionsTests
{
    [Fact]
    public void Guardar_CopiaConRutaNoAutorizadaNoModificaParcialmenteElProyecto() => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        string folder = System.IO.Directory.CreateDirectory(h.Directory.File("autorizada")).FullName;
        MediaRef allowed = h.Session.Project.Media[0];
        allowed.Path = Path.Combine(folder, "sub", "..", "medio.mp4");
        MediaRef outside = allowed.Clone();
        outside.Id = "fuera";
        outside.Path = h.MediaPath;
        h.Session.Project.Media.Add(outside);
        string before = ProjectSerializer.Serialize(h.Session.Project);
        ICommand[] undo = [.. h.Session.History.UndoCommands];
        bool dirty = h.Session.IsDirty;
        string copy = Path.Combine(folder, "copia.rodaje");

        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Dispatcher(new AgentPaths([folder]))
            .ExecuteAsync("proyecto.guardar", Args(new JsonObject { ["ruta"] = copy }.ToJsonString())));

        Assert.Equal(AgentErrorCodes.OutsideFolder, error.Code);
        Assert.False(File.Exists(copy));
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
        Assert.Equal(undo, h.Session.History.UndoCommands);
        Assert.Equal(dirty, h.Session.IsDirty);
    });

    [Fact]
    public void Transicion_SoloDuracion_ConservaTipoCurvaYAlineacion() => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        string type = EffectRegistry.All.First(e => e.IsTransition && e.Type != BuiltInTransitions.Crossfade && !BuiltInTransitions.IsAudio(e.Type)).Type;
        h.Settings.Transitions.Reference = type;
        h.Settings.Transitions.Curve = Interpolation.EaseIn;
        h.Settings.Transitions.Alignment = TransitionAlignment.Before;
        AgentDispatcher agent = h.Dispatcher();
        await agent.ExecuteAsync("transicion.poner", Args("""{"clip":"clip-a","duracion":0.5}"""));
        TransitionInstance original = Assert.Single(h.Track.Transitions).Clone();
        Assert.Equal(type, original.Type);
        Assert.Equal(Interpolation.EaseIn, original.Curve);
        Assert.Equal(TransitionAlignment.Before, original.Alignment);
        string before = ProjectSerializer.Serialize(h.Session.Project);
        h.Settings.Transitions.Reference = BuiltInTransitions.Crossfade;
        h.Settings.Transitions.Curve = null;
        h.Settings.Transitions.Alignment = TransitionAlignment.Center;

        JsonObject result = await agent.ExecuteAsync("transicion.poner", Args("""{"clip":"clip-a","duracion":1}"""));
        TransitionInstance changed = Assert.Single(h.Track.Transitions);
        Assert.Equal(original.Id, (string?)Assert.Single(result["creados"]!.AsArray()));
        Assert.Equal(Time.FromSeconds(1), changed.Duration);
        changed = changed.Clone();
        changed.Duration = original.Duration;
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(original), System.Text.Json.JsonSerializer.Serialize(changed));
        await agent.ExecuteAsync("deshacer");
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
    });

    [Fact]
    public void Anadir_TramoMenorQueUnCuadro_RechazaSinCambios() => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        string before = ProjectSerializer.Serialize(h.Session.Project);
        ICommand[] undo = [.. h.Session.History.UndoCommands];
        ICommand[] redo = [.. h.Session.History.RedoCommands];
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Execute("clip.anadir",
            """{"medio":"media-test","entrada":1,"salida":1.01}"""));
        Assert.Equal(AgentErrorCodes.Arguments, error.Code);
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
        Assert.Equal(undo, h.Session.History.UndoCommands);
        Assert.Equal(redo, h.Session.History.RedoCommands);
    });

    [Fact]
    public void Exportar_SalidaIgualADuracionFueraDeCuadro_SuperaValidacion() => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        h.Track.Clips[^1].SourceOut += Time.FromSeconds(0.019);
        AgentDispatcher agent = h.Dispatcher();
        double duration = (double)(await agent.ExecuteAsync("estado"))["secuencia"]!["duracion"]!;
        Assert.Equal(8.019, duration, precision: 6);
        string path = h.Directory.File("existente.mp4");
        await File.WriteAllTextAsync(path, "original");
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => agent.ExecuteAsync("exportar",
            Args(new JsonObject { ["ruta"] = path, ["salida"] = duration }.ToJsonString())));
        Assert.Equal(AgentErrorCodes.NeedsConfirmation, error.Code);
        Assert.Equal("original", await File.ReadAllTextAsync(path));
    });

    [Fact]
    public void Guardar_MedioFueraDeCarpeta_RechazaCopiaPeroPermiteArchivoAbierto() => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        string output = System.IO.Directory.CreateDirectory(h.Directory.File("autorizada")).FullName;
        string opened = Path.Combine(output, "abierto.rodaje");
        string copy = Path.Combine(output, "copia.rodaje");
        Assert.True(await h.Session.SaveAsAsync(opened));
        AgentDispatcher agent = h.Dispatcher(new AgentPaths([output]));
        string before = ProjectSerializer.Serialize(h.Session.Project);
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => agent.ExecuteAsync("proyecto.guardar",
            Args(new JsonObject { ["ruta"] = copy }.ToJsonString())));
        Assert.Equal(AgentErrorCodes.OutsideFolder, error.Code);
        Assert.False(File.Exists(copy));
        Assert.DoesNotContain(h.MediaPath, error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(opened, h.Session.FilePath);
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));

        Assert.True(h.Session.Execute(Edits.AddMarker(h.Session.SequenceId, Time.FromSeconds(1), ids: h.Ids)));
        await agent.ExecuteAsync("proyecto.guardar", Args(new JsonObject { ["ruta"] = opened }.ToJsonString()));
        Assert.False(h.Session.IsDirty);
        Project saved = ProjectSerializer.Load(opened);
        Assert.Single(saved.Sequences[0].Markers);
        Assert.Equal(h.MediaPath, Path.GetFullPath(Assert.Single(saved.Media).Path, output));
    });

    private sealed class FailedProber : IMediaProber
    {
        public MediaProbeResult Probe(string path) => new(path, null, @"Falta FFmpeg en C:\privado\herramientas.");
    }

    [Fact]
    public void Importar_OmitidosNoFiltranRutasDelDiagnostico() => UiThread.Run(async () =>
    {
        using var h = new Harness(prober: new FailedProber());
        JsonObject result = await h.Execute("medios.importar", new JsonObject { ["rutas"] = new JsonArray(h.MediaPath) }.ToJsonString());
        Assert.Empty(result["medios"]!.AsArray());
        JsonNode skipped = Assert.Single(result["omitidos"]!.AsArray())!;
        Assert.Equal(h.MediaPath, (string?)skipped["ruta"]);
        Assert.DoesNotContain("privado", (string?)skipped["motivo"], StringComparison.OrdinalIgnoreCase);
        Assert.False(h.Session.CanUndo);
    });

    [Fact]
    public void Guardar_ConfirmaOtroArchivoPeroNoElAbierto() => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        string path = h.Directory.File("otro.rodaje");
        await File.WriteAllTextAsync(path, "original");
        string json = new JsonObject { ["ruta"] = path }.ToJsonString();
        string before = ProjectSerializer.Serialize(h.Session.Project);
        int steps = h.Session.History.Count;
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Execute("proyecto.guardar", json));
        Assert.Equal(AgentErrorCodes.NeedsConfirmation, error.Code);
        Assert.Equal($"Reemplazar el archivo «{path}».", error.Message);
        Assert.Equal("original", await File.ReadAllTextAsync(path));
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
        Assert.Equal(steps, h.Session.History.Count);
        Assert.Null(h.Session.FilePath);

        await h.Execute("proyecto.guardar", json, confirmed: true);
        Assert.Equal(path, h.Session.FilePath);
        await h.Execute("proyecto.guardar", json);
        await h.Execute("proyecto.guardar");
        Assert.Equal(2, ProjectSerializer.Load(path).Sequences[0].VideoTracks[0].Clips.Count);
    });

    [Fact]
    public void Consultas_OcultanRutasSinFallarYGuardarNoFiltraLaDelProyecto() => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        string path = h.Directory.File("privado.rodaje");
        Assert.True(await h.Session.SaveAsAsync(path));
        AgentDispatcher agent = h.Dispatcher(new AgentPaths([]));
        JsonObject state = await agent.ExecuteAsync("estado");
        Assert.Null(state["proyecto"]!["ruta"]);
        Assert.Equal("privado.rodaje", (string?)state["proyecto"]!["nombre"]);
        JsonObject sequence = await agent.ExecuteAsync("secuencia");
        Assert.Null(sequence["medios"]![0]!["ruta"]);
        Assert.Equal("medio.mp4", (string?)sequence["medios"]![0]!["nombre"]);
        Assert.DoesNotContain(h.Directory.Path, state.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(h.Directory.Path, sequence.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => agent.ExecuteAsync("proyecto.guardar"));
        Assert.Equal(AgentErrorCodes.OutsideFolder, error.Code);
        Assert.DoesNotContain(path, error.Message, StringComparison.OrdinalIgnoreCase);

        AgentDispatcher allowed = h.Dispatcher(new AgentPaths([h.Directory.Path]));
        Assert.Equal(path, (string?)(await allowed.ExecuteAsync("estado"))["proyecto"]!["ruta"]);
        Assert.Equal(h.MediaPath, (string?)(await allowed.ExecuteAsync("secuencia"))["medios"]![0]!["ruta"]);
    });

    [Fact]
    public void Abrir_RutaInternaRechazadaNoApareceEnElError() => UiThread.Run(async () =>
    {
        using var h = new Harness();
        using var source = new Harness(populated: true);
        string path = h.Directory.File("con-medios.rodaje");
        ProjectSerializer.Save(source.Session.Project, path);
        Project before = h.Session.Project;
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Dispatcher(new AgentPaths([h.Directory.Path]))
            .ExecuteAsync("proyecto.abrir", Args(new JsonObject { ["ruta"] = path }.ToJsonString())));
        Assert.Equal(AgentErrorCodes.OutsideFolder, error.Code);
        Assert.DoesNotContain(source.Directory.Path, error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Same(before, h.Session.Project);
    });

    [Theory]
    [InlineData("proyecto.abrir")]
    [InlineData("proyecto.guardar")]
    [InlineData("medios.importar")]
    public void Respuestas_RutaDejaDeEstarAutorizadaNoHaceFallarLaAccion(string name) => UiThread.Run(async () =>
    {
        using var h = new Harness();
        string path = name == "medios.importar" ? h.MediaPath : h.Directory.File("proyecto.rodaje");
        if (name == "proyecto.abrir")
        {
            ProjectSerializer.Save(h.Session.Project, path);
        }

        h.Prober.Video(path);
        int count = 0;
        int checks = name == "proyecto.guardar" ? 2 : 1;
        h.Paths.Resolve = p => ++count <= checks ? p : throw new AgentException(AgentErrorCodes.OutsideFolder, p);
        string json = (name == "medios.importar" ? new JsonObject { ["rutas"] = new JsonArray(path) }
            : new JsonObject { ["ruta"] = path }).ToJsonString();
        JsonObject result = await h.Execute(name, json);
        JsonNode info = name == "medios.importar" ? result["medios"]![0]!
            : name == "proyecto.abrir" ? result["proyecto"]! : result;
        Assert.Null(info["ruta"]);
        Assert.Equal(Path.GetFileName(path), (string?)info["nombre"]);
    });

    [Theory]
    [InlineData(2.019)]
    [InlineData(2.03)]
    public void Anadir_DuracionNoMultiploDelCuadroConservaOrigenYRecortaExcesoMenor(double end) => UiThread.Run(async () =>
    {
        using var h = new Harness();
        h.Prober.Video(h.MediaPath, seconds: 2.019, audio: false);
        string id = Assert.Single((await h.Session.ImportMediaAsync([h.MediaPath])).MediaIds);
        string before = ProjectSerializer.Serialize(h.Session.Project);
        AgentDispatcher agent = h.Dispatcher();
        await agent.ExecuteAsync("clip.anadir", Args(new JsonObject { ["medio"] = id, ["entrada"] = 0.013, ["salida"] = end }.ToJsonString()));
        Clip clip = Assert.Single(h.Track.Clips);
        Assert.Equal(Time.FromSeconds(0.013).SnapToFrame(h.Session.Sequence.FrameRate), clip.SourceIn);
        Assert.Equal(Time.FromSeconds(2.019), clip.SourceOut);
        await agent.ExecuteAsync("deshacer");
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
    });

    [Theory]
    [InlineData("ultimo", false)]
    [InlineData("hueco", false)]
    [InlineData("ultimo", true)]
    [InlineData("hueco", true)]
    [InlineData("igual", false)]
    [InlineData("igual", true)]
    public void Transicion_SinCambioNoDejaPaso(string condition, bool explicitType) => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        if (condition == "hueco")
        {
            Assert.True(h.Session.Execute(Edits.Move(h.Session.SequenceId, "clip-b", Time.FromSeconds(5))));
        }
        else if (condition == "igual")
        {
            await h.Execute("transicion.poner", """{"clip":"clip-a"}""");
        }

        string before = ProjectSerializer.Serialize(h.Session.Project);
        int steps = h.Session.History.Count;
        var args = new JsonObject { ["clip"] = condition == "ultimo" ? "clip-b" : "clip-a" };
        if (explicitType)
        {
            args["tipo"] = BuiltInTransitions.Crossfade;
        }

        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Execute("transicion.poner", args.ToJsonString()));
        Assert.Equal(AgentErrorCodes.NotPossible, error.Code);
        Assert.Contains(condition == "igual" ? "valores pedidos" : "sin hueco", error.Message, StringComparison.Ordinal);
        Assert.Equal(steps, h.Session.History.Count);
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Transicion_ActualizaTipoYDuracionYDeshace(bool explicitType) => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        AgentDispatcher agent = h.Dispatcher();
        await agent.ExecuteAsync("transicion.poner", Args("""{"clip":"clip-a","duracion":0.5}"""));
        string before = ProjectSerializer.Serialize(h.Session.Project);
        string original = Assert.Single(h.Track.Transitions).Type;
        string type = EffectRegistry.All.First(e => e.IsTransition && e.Type != BuiltInTransitions.Crossfade && !BuiltInTransitions.IsAudio(e.Type)).Type;
        h.Settings.Transitions.Reference = type;
        var args = new JsonObject { ["clip"] = "clip-a", ["duracion"] = 1.0 };
        if (explicitType)
        {
            args["tipo"] = type;
        }

        await agent.ExecuteAsync("transicion.poner", Args(args.ToJsonString()));
        TransitionInstance transition = Assert.Single(h.Track.Transitions);
        Assert.Equal(explicitType ? type : original, transition.Type); // Sin «tipo» conserva el que tenía.
        Assert.Equal(Time.FromSeconds(1), transition.Duration);
        await agent.ExecuteAsync("deshacer");
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
    });

    [Fact]
    public void Importar_CanceladoPorLaPersonaNoDevuelveExito() => UiThread.Run(async () =>
    {
        using var h = new Harness();
        h.Prober.Video(h.MediaPath);
        var progress = new LongActionService(h.Session);
        h.Session.ProgressHost = progress;
        progress.Changed += (_, _) => progress.Cancel("medios.importar");
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Execute("medios.importar",
            new JsonObject { ["rutas"] = new JsonArray(h.MediaPath) }.ToJsonString()));
        Assert.Equal(AgentErrorCodes.NotPossible, error.Code);
        Assert.Empty(h.Session.Project.Media);
        Assert.False(h.Session.CanUndo);
    });

    [Fact]
    public void Importar_ProyectoCambiadoNoDevuelveExito() => UiThread.Run(async () =>
    {
        using var h = new Harness();
        h.Prober.Video(h.MediaPath);
        Project before = h.Session.Project;
        Task<bool>? replacement = null;
        h.Session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditorSession.IsBusy) && !h.Session.IsBusy && replacement is null)
            {
                replacement = h.Session.NewProjectAsync();
            }
        };
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Execute("medios.importar",
            new JsonObject { ["rutas"] = new JsonArray(h.MediaPath) }.ToJsonString()));
        Assert.NotNull(replacement);
        Assert.True(await replacement);
        Assert.NotSame(before, h.Session.Project);
        Assert.Equal(AgentErrorCodes.NotPossible, error.Code);
        Assert.Empty(h.Session.Project.Media);
        Assert.False(h.Session.CanUndo);
    });

    [Fact]
    public void Quitar_DevuelveMotivoSinAvisoYConfirmaElNombre() => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        MediaRef media = h.Session.Project.Media[0];
        int notices = 0;
        h.Session.Notified += (_, _) => notices++;
        int steps = h.Session.History.Count;
        string before = ProjectSerializer.Serialize(h.Session.Project);
        AgentException confirmation = await Assert.ThrowsAsync<AgentException>(() => h.Execute("medios.quitar", """{"medio":"media-test"}"""));
        Assert.Equal(AgentErrorCodes.NeedsConfirmation, confirmation.Code);
        Assert.Equal($"Quitar «{media.Name}» de la biblioteca.", confirmation.Message);
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Execute("medios.quitar", """{"medio":"media-test"}""", confirmed: true));
        Assert.Equal(AgentErrorCodes.NotPossible, error.Code);
        Assert.Equal($"El medio «{media.Name}» se usa en la secuencia «{h.Session.Sequence.Name}». Quita primero sus clips.", error.Message);
        Assert.Equal(0, notices);
        Assert.Equal(steps, h.Session.History.Count);
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
    });

    [Fact]
    public void Nuevo_RenombradoPasaPorLaSesionSinAviso() => UiThread.Run(async () =>
    {
        using var h = new Harness();
        int notices = 0;
        h.Session.Notified += (_, _) => notices++;
        await h.Execute("proyecto.nuevo", """{"nombre":"Corto"}""");
        Assert.Equal("Corto", h.Session.ProjectName);
        Assert.Equal("Renombrar proyecto", Assert.Single(h.Session.History.UndoCommands).Description);
        Assert.Equal(0, notices);
    });

    [Theory]
    [InlineData("proyecto.guardar", ".rodaje")]
    [InlineData("exportar", ".mp4")]
    public void ConfirmacionALaPersona_IdentificaElArchivoYNoLoToca(string name, string extension) => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        string path = h.Directory.File("existente" + extension);
        await File.WriteAllTextAsync(path, "original");
        string? asked = null;
        AgentDispatcher agent = h.Dispatcher(ask: message => { asked = message; return Task.FromResult(false); });
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => agent.ExecuteAsync(name,
            Args(new JsonObject { ["ruta"] = path }.ToJsonString()), confirm: true));
        Assert.Equal(AgentErrorCodes.NotPossible, error.Code);
        Assert.Equal($"Reemplazar el archivo «{path}».", asked);
        Assert.Equal("original", await File.ReadAllTextAsync(path));
    });

    [Fact]
    public void Exportar_SecuenciaVaciaEsNoSePudo() => UiThread.Run(async () =>
    {
        using var h = new Harness();
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Execute("exportar",
            new JsonObject { ["ruta"] = h.Directory.File("vacio.mp4") }.ToJsonString()));
        Assert.Equal(AgentErrorCodes.NotPossible, error.Code);
        Assert.Equal("La secuencia está vacía.", error.Message);
    });

    [Theory]
    [InlineData("ffv1")]
    [InlineData("mjpeg")]
    [InlineData("qtanimation")]
    public void Exportar_RechazaCodecsFueraDeLaTabla(string codec) => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Execute("exportar",
            new JsonObject { ["ruta"] = h.Directory.File("salida.mov"), ["codec"] = codec }.ToJsonString()));
        Assert.Equal(AgentErrorCodes.Arguments, error.Code);
    });

    [Theory]
    [InlineData("h264")]
    [InlineData("hevc")]
    [InlineData("av1")]
    [InlineData("vp9")]
    [InlineData("prores")]
    [InlineData("dnxhr")]
    [InlineData("cineform")]
    public void Exportar_AceptaCodecsDeLaTablaYLimitesDeDimensiones(string codec) => UiThread.Run(async () =>
    {
        using var h = new Harness();
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Execute("exportar", new JsonObject
        {
            ["ruta"] = h.Directory.File("salida.mov"), ["codec"] = codec,
            ["ancho"] = 16, ["alto"] = ExportVideoFormat.MaxDimension,
        }.ToJsonString()));
        Assert.Equal(AgentErrorCodes.NotPossible, error.Code);
        Assert.Equal("La secuencia está vacía.", error.Message);
    });

    [Theory]
    [InlineData("ancho", 17)]
    [InlineData("alto", 17)]
    [InlineData("ancho", 14)]
    [InlineData("alto", 14)]
    [InlineData("ancho", ExportVideoFormat.MaxDimension + 2)]
    [InlineData("alto", ExportVideoFormat.MaxDimension + 2)]
    public void Exportar_RechazaDimensionesInvalidas(string dimension, int value) => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Execute("exportar",
            new JsonObject { ["ruta"] = h.Directory.File("salida.mp4"), [dimension] = value }.ToJsonString()));
        Assert.Equal(AgentErrorCodes.Arguments, error.Code);
    });

    [Fact]
    public void Parametro_AcotaValorYAnimadoSinTiempoEscribeAlInicio() => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        AgentDispatcher agent = h.Dispatcher();
        await agent.ExecuteAsync("efecto.parametro", Args("""{"clip":"clip-a","efecto":"effect-test","parametro":"scale","valor":2,"t":1}"""));
        string before = ProjectSerializer.Serialize(h.Session.Project);
        await agent.ExecuteAsync("efecto.parametro", Args("""{"clip":"clip-a","efecto":"effect-test","parametro":"scale","valor":1e20}"""));
        Parameter parameter = h.Clip.Effects[0].Parameters["scale"];
        Assert.Equal(2, parameter.Keyframes.Count);
        Keyframe first = parameter.Keyframes[0];
        Assert.Equal(h.Clip.ToEffectTime(h.Clip.Start), first.Time);
        Assert.Equal(EffectRegistry.Find(BuiltInEffects.Transform)!.FindParameter("scale")!.Clamp(1e20), first.Value);
        Assert.Equal(2, parameter.Keyframes[1].Value);
        await agent.ExecuteAsync("deshacer");
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
    });

    [Theory]
    [InlineData("clip.borrar", "{\"clips\":[],\"ripple\":false}")]
    [InlineData("clip.borrar", "{\"clips\":[\"clip-a\",\"clip-a\"],\"ripple\":true}")]
    [InlineData("transicion.poner", "{\"clip\":\"clip-a\",\"duracion\":0}")]
    [InlineData("transicion.poner", "{\"clip\":\"clip-a\",\"duracion\":0.02}")]
    [InlineData("clip.anadir", "{\"medio\":\"media-test\",\"salida\":20.04}")]
    [InlineData("titulo.insertar", "{\"texto\":\"Hola\",\"t\":0,\"duracion\":1,\"clip\":\"inexistente\"}")]
    public void ArgumentosInvalidos_NoTocanProyectoNiHistorial(string name, string json) => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        string before = ProjectSerializer.Serialize(h.Session.Project);
        int steps = h.Session.History.Count;
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Execute(name, json));
        Assert.Equal(AgentErrorCodes.Arguments, error.Code);
        if (name == "titulo.insertar")
        {
            Assert.Contains("sobra", error.Message, StringComparison.Ordinal);
        }

        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
        Assert.Equal(steps, h.Session.History.Count);
    });
}

using System.Text.Json;
using Rodaje.App.Services.Agents;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Commands;
using Rodaje.Core.Effects;
using Rodaje.Core.Model;
using Rodaje.Core.Serialization;
using Rodaje.Core.Timing;
using static Rodaje.App.Tests.Agents.AgentCatalogTests;

namespace Rodaje.App.Tests.Agents;

public sealed class AgentArgumentsTests
{
    public static IEnumerable<object[]> Names => AgentCatalog.Orders.Select(o => new object[] { o.Name });

    [Theory]
    [MemberData(nameof(Names))]
    public void Todas_RechazanArgumentoSobranteSinMutar(string name) => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        await Reject(h, name, """{"sobrante":true}""");
        await Reject(h, name, "[]");
    });

    [Theory]
    [InlineData("proyecto.nuevo", "{\"nombre\":1}")]
    [InlineData("proyecto.nuevo", "{\"nombre\":\" \"}")]
    [InlineData("proyecto.abrir", "{}")]
    [InlineData("proyecto.guardar", "{\"ruta\":null}")]
    [InlineData("medios.importar", "{\"rutas\":[1]}")]
    [InlineData("medios.importar", "{\"rutas\":\"a\"}")]
    [InlineData("medios.quitar", "{\"medio\":false}")]
    [InlineData("medios.quitar", "{\"medio\":\"no-existe\"}")]
    [InlineData("clip.anadir", "{\"medio\":\"media-test\",\"entrada\":\"1\"}")]
    [InlineData("clip.anadir", "{\"medio\":\"media-test\",\"salida\":21}")]
    [InlineData("clip.cortar", "{\"clip\":\"clip-a\"}")]
    [InlineData("clip.cortar", "{\"clip\":\"clip-a\",\"t\":1e300}")]
    [InlineData("clip.cortar", "{\"clip\":\"clip-a\",\"t\":1e999}")]
    [InlineData("clip.cortar", "{\"clip\":\"clip-a\",\"t\":1,\"t\":2}")]
    [InlineData("clip.recortar", "{\"clip\":\"clip-a\"}")]
    [InlineData("clip.mover", "{\"clip\":\"clip-a\",\"t\":1,\"pista\":\"no-existe\"}")]
    [InlineData("clip.borrar", "{\"clips\":[\"clip-a\"]}")]
    [InlineData("clip.borrar", "{\"clips\":[\"clip-a\"],\"ripple\":0}")]
    [InlineData("transicion.poner", "{\"clip\":\"clip-a\",\"tipo\":\"no-existe\"}")]
    [InlineData("efecto.anadir", "{\"clip\":\"clip-a\",\"efecto\":\"no-existe\"}")]
    [InlineData("efecto.parametro", "{\"clip\":\"clip-a\",\"efecto\":\"no-existe\",\"parametro\":\"scale\",\"valor\":2}")]
    [InlineData("efecto.parametro", "{\"clip\":\"clip-a\",\"efecto\":\"effect-test\",\"parametro\":\"no-existe\",\"valor\":2}")]
    [InlineData("efecto.parametro", "{\"clip\":\"clip-a\",\"efecto\":\"effect-test\",\"parametro\":\"scale\",\"valor\":false}")]
    [InlineData("titulo.insertar", "{\"texto\":1,\"t\":0,\"duracion\":1}")]
    [InlineData("titulo.insertar", "{\"texto\":\"Hola\",\"t\":0,\"duracion\":1,\"estilo\":null}")]
    [InlineData("titulo.insertar", "{\"texto\":\"Hola\",\"t\":0,\"duracion\":1,\"estilo\":{\"size\":\"a\"}}")]
    [InlineData("exportar", "{\"ruta\":\"salida.mp4\",\"ancho\":1.5}")]
    [InlineData("exportar", "{\"ruta\":\"salida.mp4\",\"codec\":\"no-existe\"}")]
    [InlineData("exportar", "{\"ruta\":\"salida.mp4\",\"entrada\":5,\"salida\":4}")]
    public void ArgumentosInvalidos_NoCambianProyecto(string name, string json) => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        await Reject(h, name, json);
    });

    private static async Task Reject(Harness h, string name, string json)
    {
        AgentDispatcher agent = h.Dispatcher();
        if (name is "deshacer" or "rehacer")
        {
            await agent.ExecuteAsync("efecto.parametro", Args("""{"clip":"clip-a","efecto":"effect-test","parametro":"scale","valor":2}"""));
            if (name == "rehacer")
            {
                await agent.ExecuteAsync("deshacer");
            }
        }

        string before = ProjectSerializer.Serialize(h.Session.Project);
        int steps = h.Session.History.Count;
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => agent.ExecuteAsync(name, Args(json), confirm: true));
        Assert.Equal(AgentErrorCodes.Arguments, error.Code);
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
        Assert.Equal(steps, h.Session.History.Count);
    }

    [Fact]
    public void Parametro_ConTiempoPoneKeyframeEnTiempoDelOrigenYDeshace() => UiThread.Run(() =>
    {
        using var h = new Harness(populated: true);
        string before = ProjectSerializer.Serialize(h.Session.Project);
        var history = new UndoStack(h.Session.Project);
        history.Execute(Order("efecto.parametro").Build!(h.Edit,
            Args("""{"clip":"clip-a","efecto":"effect-test","parametro":"scale","valor":2,"t":1.01}""")));
        Keyframe key = Assert.Single(h.Clip.Effects[0].Parameters["scale"].Keyframes);
        Assert.Equal(Time.FromSeconds(3), key.Time);
        Assert.Equal(2, key.Value);
        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
    });

    [Fact]
    public void Borrar_SinRippleConservaHueco() => UiThread.Run(() =>
    {
        using var h = new Harness(populated: true);
        string before = ProjectSerializer.Serialize(h.Session.Project);
        var history = new UndoStack(h.Session.Project);
        history.Execute(Order("clip.borrar").Build!(h.Edit, Args("""{"clips":["clip-a"],"ripple":false}""")));
        Assert.Equal(Time.FromSeconds(4), Assert.Single(h.Track.Clips).Start);
        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
    });

    [Fact]
    public void Transicion_TipoExplicitoUsaFabricaYSinTipoRespetaPreferencias() => UiThread.Run(() =>
    {
        using var h = new Harness(populated: true);
        h.Settings.Transitions.Seconds = 1;
        h.Settings.Transitions.Alignment = TransitionAlignment.Before;
        var history = new UndoStack(h.Session.Project);
        history.Execute(Order("transicion.poner").Build!(h.Edit, Args("""{"clip":"clip-a"}""")));
        Assert.Equal(Time.FromSeconds(1), Assert.Single(h.Track.Transitions).Duration);
        Assert.Equal(TransitionAlignment.Before, h.Track.Transitions[0].Alignment);
        Assert.True(history.Undo());
        history.Execute(Order("transicion.poner").Build!(h.Edit,
            Args($$"""{"clip":"clip-a","tipo":"{{BuiltInTransitions.Crossfade}}","duracion":0.5}""")));
        Assert.Equal(Time.FromSeconds(0.5), Assert.Single(h.Track.Transitions).Duration);
        Assert.Equal(1, h.Settings.Transitions.Seconds);
    });

    [Fact]
    public void Build_SobreCopiaNoTocaSesion() => UiThread.Run(() =>
    {
        using var h = new Harness(populated: true);
        Project copy = h.Session.Project.Clone();
        string before = ProjectSerializer.Serialize(h.Session.Project);
        var context = h.Edit with { Project = copy };
        new UndoStack(copy).Execute(Order("clip.anadir").Build!(context, Args("""{"medio":"media-test"}""")));
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
        Assert.NotEqual(before, ProjectSerializer.Serialize(copy));
    });

    [Fact]
    public void AnadirFoto_UsaDuracionDelContexto() => UiThread.Run(() =>
    {
        using var h = new Harness();
        var photo = new MediaRef
        {
            Id = "foto", Path = h.Directory.File("foto.png"), Name = "Foto", IsStillImage = true,
            HasVideo = true, Width = 320, Height = 180,
        };
        Assert.True(h.Session.Execute(new AddMediaCommand(photo)));
        h.Settings.StillImageDurationSeconds = 7;
        string before = ProjectSerializer.Serialize(h.Session.Project);
        var history = new UndoStack(h.Session.Project);
        history.Execute(Order("clip.anadir").Build!(h.Edit, Args("""{"medio":"foto"}""")));
        Assert.Equal(Time.FromSeconds(7), Assert.Single(h.Track.Clips).Duration);
        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
    });

    [Theory]
    [InlineData("video")]
    [InlineData("audio")]
    [InlineData("video-sin-enlace")]
    public void AppendToTimeline_AgenteYInterfazEligenLasMismasPistas(string kind) => UiThread.Run(async () =>
    {
        using var h = new Harness();
        if (kind == "audio")
        {
            h.Prober.Audio(h.MediaPath);
        }
        else
        {
            h.Prober.Video(h.MediaPath);
        }

        if (kind == "video-sin-enlace")
        {
            h.Settings.LinkedAudioVideoTracks = [];
            h.Session.LinkedAudioTracks = h.Settings.LinkedAudioTracks;
        }

        string id = Assert.Single((await h.Session.ImportMediaAsync([h.MediaPath])).MediaIds);
        Project copy = h.Session.Project.Clone();
        string before = ProjectSerializer.Serialize(copy);
        var history = new UndoStack(copy);
        history.Execute(Order("clip.anadir").Build!(h.Edit with { Project = copy }, Args($$"""{"medio":"{{id}}"}""")));
        Assert.True(h.Session.AppendToTimeline(id));
        static IEnumerable<(string Track, string Media, Time Start, Time End, bool Linked)> Layout(Sequence sequence) =>
            sequence.AllTracks.SelectMany(t => t.Clips.Select(c => (t.Id, c.MediaId, c.Start, c.End, c.LinkId is not null)));
        Assert.Equal(Layout(h.Session.Sequence), Layout(copy.GetSequence(h.Session.SequenceId)));
        Assert.True(history.Undo());
        Assert.Equal(before, ProjectSerializer.Serialize(copy));
    });

    [Theory]
    [InlineData("proyecto.nuevo", "{}")]
    [InlineData("proyecto.abrir", "{\"ruta\":\"archivo.rodaje\"}")]
    public void ReemplazarProyecto_SucioNoAbreDialogos(string name, string json) => UiThread.Run(async () =>
    {
        using var h = new Harness(populated: true);
        Project before = h.Session.Project;
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Execute(name, json));
        Assert.Equal(AgentErrorCodes.NotPossible, error.Code);
        Assert.Same(before, h.Session.Project);
        Assert.Equal(0, h.Dialogs.Asked);
    });

    [Fact]
    public void Abrir_RutaInternaRechazadaNoReemplazaProyecto() => UiThread.Run(async () =>
    {
        using var source = new Harness(populated: true);
        using var h = new Harness();
        string file = h.Directory.File("con-medios.rodaje");
        ProjectSerializer.Save(source.Session.Project, file);
        Project before = h.Session.Project;
        h.Paths.Resolve = p => p == file ? p : throw new AgentException(AgentErrorCodes.OutsideFolder, "Medio fuera de carpeta.");
        AgentException error = await Assert.ThrowsAsync<AgentException>(() => h.Execute("proyecto.abrir",
            new System.Text.Json.Nodes.JsonObject { ["ruta"] = file }.ToJsonString()));
        Assert.Equal(AgentErrorCodes.OutsideFolder, error.Code);
        Assert.Same(before, h.Session.Project);
    });
}

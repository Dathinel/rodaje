using System.Text.Json.Nodes;
using Rodaje.App.Services;
using Rodaje.App.Services.Agents;
using Rodaje.App.Services.Settings;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Commands;
using Rodaje.Core.Model;
using Rodaje.Core.Timing;

namespace Rodaje.App.Tests.Agents;

public sealed class AgentScriptTests
{
    [Fact]
    public void Titulo_TextoConDolarYEspacios_LlegaLiteral() => UiThread.Run(async () =>
    {
        using var h = new AgentCatalogTests.Harness();
        using var reader = new StringReader("""{"orden":"titulo.insertar","args":{"texto":"$5 de descuento","t":0,"duracion":1}}""");
        AgentScriptReport report = await new AgentScript(h.Dispatcher(), h.Directory.Path, h.Directory.Path).RunAsync(reader);
        Assert.Equal(0, report.ExitCode);
        Assert.True(Assert.Single(report.Steps).Passed);
        Clip title = Assert.Single(h.Session.Sequence.AllTracks.SelectMany(t => t.Clips));
        Assert.Equal("$5 de descuento", title.Generator!.Text);
        Assert.Equal(1, h.Session.History.Count);
    });

    [Theory]
    [InlineData("{\"orden\":\"titulo.insertar\",\"args\":{\"texto\":\"Hola\",\"t\":0,\"duracion\":1},\"como\":\"titulo\",\"simular\":true}", "«como» no vale con «simular»")]
    [InlineData("{\"orden\":\"titulo.insertar\",\"args\":{\"texto\":\"$noexiste\",\"t\":0,\"duracion\":1}}", "No existe el alias «$noexiste»")]
    public void GuionInvalido_ComoConSimularOAliasAusente_FallaSinCambios(string line, string message) => UiThread.Run(async () =>
    {
        using var h = new AgentCatalogTests.Harness();
        string before = Rodaje.Core.Serialization.ProjectSerializer.Serialize(h.Session.Project);
        using var reader = new StringReader(line);
        AgentScriptReport report = await new AgentScript(h.Dispatcher(), h.Directory.Path, h.Directory.Path).RunAsync(reader);
        Assert.Equal(1, report.ExitCode);
        AgentScriptStep step = Assert.Single(report.Steps);
        Assert.Equal(AgentErrorCodes.Arguments, step.Code);
        Assert.Contains(message, step.Message, StringComparison.Ordinal);
        Assert.Equal(before, Rodaje.Core.Serialization.ProjectSerializer.Serialize(h.Session.Project));
        Assert.False(h.Session.CanUndo);
    });

    private static readonly IReadOnlyList<AgentOrder> Orders =
    [
        new("importar", AgentOrderKind.Action, "", "")
        {
            Run = (_, _, _) => Task.FromResult(JsonNode.Parse("""{"medios":[{"id":"media-abc"}]}""")!.AsObject()),
        },
        new("crear", AgentOrderKind.Action, "", "")
        {
            Run = (_, _, _) => Task.FromResult(JsonNode.Parse("""{"creados":["clip-xyz","clip-otro"]}""")!.AsObject()),
        },
        new("eco", AgentOrderKind.Query, "", "")
        {
            Run = (_, args, _) => args.GetProperty("medio").GetString() == "media-abc" && args.GetProperty("clip").GetString() == "clip-xyz"
                && args.GetProperty("rutas")[0].GetString() == "C:/medios/a.mp4" && args.GetProperty("rutas")[1].GetString() == "C:/salida/b.mov"
                ? Task.FromResult(new JsonObject()) : throw new AgentException(AgentErrorCodes.Arguments, "Sustitución incorrecta."),
        },
        new("borra", AgentOrderKind.Action, "", "")
        {
            Run = (ctx, _, _) => ctx.Confirmed ? Task.FromResult(new JsonObject()) : throw new AgentException(AgentErrorCodes.NeedsConfirmation, "Confirma."),
        },
        new("marca", AgentOrderKind.Edit, "", "")
        {
            Build = (ctx, _) => Edits.AddMarker(ctx.SequenceId, Time.Zero, ids: ctx.Ids),
        },
        new("secuencia", AgentOrderKind.Query, "", "")
        {
            Run = (_, _, _) => Task.FromResult(JsonNode.Parse("""{"pistas":[{"clips":[{"efectos":[{}]}],"transiciones":[{}]}]}""")!.AsObject()),
        },
        new("estado", AgentOrderKind.Query, "", "")
        {
            Run = (_, _, _) => Task.FromResult(JsonNode.Parse("""{"secuencia":{"duracion":2.002,"fps":23.976}}""")!.AsObject()),
        },
        new("explota", AgentOrderKind.Query, "", "")
        {
            Run = (_, _, _) => throw new InvalidOperationException("Fallo inesperado."),
        },
    ];

    private static AgentScript Script(EditorSession session)
    {
        SynchronizationContext ui = SynchronizationContext.Current!;
        return new AgentScript(new AgentDispatcher(session, new AppSettings(), new AgentPaths([]), a => ui.Post(_ => a(), null), Orders), "C:/medios", "C:/salida");
    }

    private static EditorSession Session() => new(new FakePlayback(), new FakeProber(), new FakeDialogs(), new SequentialIdGenerator());

    [Fact]
    public void Sustituye_alias_y_carpetas_en_objetos_y_listas() => UiThread.Run(async () =>
    {
        using var reader = new StringReader("""
            # comentario

            {"orden":"importar","como":"m"}
            {"orden":"crear","como":"a"}
            {"orden":"eco","args":{"medio":"$m","clip":"$a","rutas":["$MEDIOS/a.mp4","$SALIDA/b.mov"]}}
            """);
        AgentScriptReport report = await Script(Session()).RunAsync(reader);
        Assert.Equal(0, report.ExitCode);
        Assert.Equal([1, 2, 3], report.Steps.Select(s => s.Number));
    });

    [Theory]
    [InlineData("{\"orden\":\"no-existe\",\"falla\":\"orden-desconocida\"}", 0)]
    [InlineData("{\"orden\":\"no-existe\",\"falla\":\"argumentos\"}", 1)]
    [InlineData("{\"orden\":\"crear\",\"falla\":\"argumentos\"}", 1)]
    [InlineData("{\"orden\":\"crear\",\"args\":{\"x\":\"$ausente\"},\"falla\":\"argumentos\"}", 1)]
    [InlineData("{\"orden\":\"crear\",\"como\":\"MEDIOS\"}", 1)]
    [InlineData("{\"orden\":\"borra\",\"confirmar\":true}", 0)]
    [InlineData("{\"orden\":\"borra\",\"falla\":\"requiere-confirmacion\"}", 0)]
    [InlineData("{\"orden\":\"crear\",\"confirmar\":1}", 1)]
    [InlineData("{\"espera\":{\"clips\":1,\"pistas\":1,\"transiciones\":1,\"efectos\":1,\"duracion\":2}}", 0)]
    [InlineData("{\"espera\":{\"clips\":2}}", 1)]
    [InlineData("{\"espera\":{\"duracion\":3}}", 1)]
    [InlineData("{\"espera\":{\"inventado\":1}}", 1)]
    [InlineData("{\"espera\":{\"clips\":\"uno\"}}", 1)]
    [InlineData("{\"orden\":\"crear\",\"espera\":{\"clips\":1}}", 0)]
    [InlineData("[]", 1)]
    [InlineData("{rota", 1)]
    [InlineData("{\"orden\":\"explota\"}", 2)]
    public void Comprueba_cada_paso_y_continua(string line, int code) => UiThread.Run(async () =>
    {
        using var reader = new StringReader(line + "\n{\"orden\":\"crear\"}");
        var recorded = new List<AgentScriptStep>();
        AgentScriptReport report = await Script(Session()).RunAsync(reader, recorded.Add);
        Assert.Equal(code, report.ExitCode);
        Assert.Equal(2, report.Steps.Count);
        Assert.True(report.Steps[1].Passed);
        Assert.Equal(report.Steps, recorded);
    });

    [Fact]
    public void Simular_no_cambia_la_sesion() => UiThread.Run(async () =>
    {
        EditorSession session = Session();
        using var reader = new StringReader("""{"orden":"marca","simular":true}""");
        AgentScriptReport report = await Script(session).RunAsync(reader);
        Assert.Equal(0, report.ExitCode);
        Assert.False(session.History.CanUndo);
    });

    [Fact]
    public void Normaliza_ids_y_referencias_por_clase_sin_cambiar_rutas_o_el_original()
    {
        const string original = """
            {"pistas":[{"id":"track-99","clips":[{"id":"clip-z","medio":"media-q","efectos":[{"id":"effect-f","tipo":"color"}]},{"id":"clip-a","medio":"media-q"}],"transiciones":[{"id":"transition-h","desde":"clip-z","hasta":"clip-a"}]}],"medios":[{"id":"media-q","ruta":"C:/media-q.mp4"}]}
            """;
        JsonObject source = JsonNode.Parse(original)!.AsObject();
        JsonObject normalized = AgentScript.NormalizeIds(source);
        Assert.Equal("track-1", normalized["pistas"]![0]!["id"]!.GetValue<string>());
        Assert.Equal("clip-2", normalized["pistas"]![0]!["transiciones"]![0]!["hasta"]!.GetValue<string>());
        Assert.Equal("media-1", normalized["medios"]![0]!["id"]!.GetValue<string>());
        Assert.Equal("media-1", normalized["pistas"]![0]!["clips"]![1]!["medio"]!.GetValue<string>());
        Assert.Equal("effect-1", normalized["pistas"]![0]!["clips"]![0]!["efectos"]![0]!["id"]!.GetValue<string>());
        Assert.Equal("C:/media-q.mp4", normalized["medios"]![0]!["ruta"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(source, JsonNode.Parse(original)));
        Assert.True(JsonNode.DeepEquals(normalized, AgentScript.NormalizeIds(normalized)));
    }

    [Fact]
    public void El_informe_conserva_una_linea_y_cuatro_columnas_por_paso()
    {
        string line = new AgentScriptStep(1, "orden\nrota", "argumentos", "error\r\ncon\ttabulador").ToString();
        Assert.DoesNotContain('\n', line);
        Assert.DoesNotContain('\r', line);
        Assert.Equal(4, line.Split('\t').Length);
    }

    [Fact]
    public void El_titulo_sin_medio_conserva_la_referencia_vacia()
    {
        JsonObject source = JsonNode.Parse("""{"pistas":[{"clips":[{"id":"clip-titulo","medio":""}]}]}""")!.AsObject();
        Assert.Equal("", AgentScript.NormalizeIds(source)["pistas"]![0]!["clips"]![0]!["medio"]!.GetValue<string>());
    }

    [Fact]
    public void Guion_va_de_fondo_y_no_confunde_escenario_de_medicion()
    {
        AppOptions options = AppOptions.Parse(["--guion", "corte.jsonl", "--escenario", "efectos"]);
        Assert.Equal(Path.GetFullPath("corte.jsonl"), options.ScriptPath);
        Assert.True(options.IsAutomated);
        Assert.True(options.RunsInBackground);
        Assert.Equal("efectos", options.Scenario);
        Assert.Empty(options.Files);
        Assert.Throws<ArgumentException>(() => AppOptions.Parse(["--guion"]));
    }
}

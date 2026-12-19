using System.Text.Json.Nodes;
using Rodaje.App.Services.Agents;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Serialization;

namespace Rodaje.App.Tests.Agents;

public sealed class AgentMcpTests
{
    private const string Init = """{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"prueba","version":"1"}}}""";
    private const string List = """{"jsonrpc":"2.0","id":"lista","method":"tools/list"}""";
    private const string Ping = """{"jsonrpc":"2.0","id":"eco","method":"ping"}""";

    private static string Call(int id, string tool, string arguments = "{}") => new JsonObject
    {
        ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = "tools/call",
        ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = JsonNode.Parse(arguments) },
    }.ToJsonString();

    private static async Task<JsonNode[]> Run(string input, AgentDispatcher? dispatcher = null)
    {
        using TempDirectory root = new();
        using StringReader reader = new(input);
        using StringWriter output = new();
        using StringWriter error = new();
        AgentCli.Options? options = null;
        string[] args = dispatcher is null ? ["--mcp"] : ["--MCP", "--carpeta", root.Path];
        int code = await AgentCli.RunAsync(args, reader, output, error, root.Path, background: o => options = o);
        Assert.Equal(0, code);
        if (dispatcher is not null)
        {
            Assert.NotNull(options);
            Assert.True(options.InBackground && options.Mcp);
            Assert.Equal(0, await AgentCli.RunLocalAsync(dispatcher, new(options, reader, output, error)));
        }

        Assert.Empty(error.ToString());
        return [.. output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)!)];
    }

    [Theory]
    [InlineData("--cli", "estado")]
    [InlineData("--lote")]
    [InlineData("--seguir")]
    [InlineData("--instancias")]
    [InlineData("--instancia", "42", "--carpeta", ".")]
    [InlineData("--mcp")]
    [InlineData("--confirmar")]
    [InlineData("--simular")]
    [InlineData("--args", "{}")]
    [InlineData("estado")]
    public async Task No_admite_opciones_de_cli_y_stdout_sigue_reservado_para_mcp(params string[] args)
    {
        using StringWriter output = new();
        using StringWriter error = new();
        bool started = false;
        int code = await AgentCli.RunAsync(["--mcp", .. args], TextReader.Null, output, error, background: _ => started = true);
        Assert.Equal(2, code);
        Assert.False(started);
        Assert.Empty(output.ToString());
        Assert.Contains("--mcp", error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("2024-11-05", "2024-11-05")]
    [InlineData("2025-03-26", "2025-03-26")]
    [InlineData("2025-06-18", "2025-06-18")]
    [InlineData("2025-11-25", "2025-11-25")]
    [InlineData("2099-01-01", "2025-11-25")]
    public async Task Negocia_antes_de_abrir_rodaje(string requested, string expected)
    {
        string stream = string.Join('\n', Init.Replace("2025-11-25", requested, StringComparison.Ordinal),
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""", List, Call(1, "estado"));
        var lines = await Run(stream);
        Assert.Equal(3, lines.Length);
        Assert.Equal(expected, (string?)lines[0]["result"]?["protocolVersion"]);
        Assert.Equal("rodaje", (string?)lines[0]["result"]?["serverInfo"]?["name"]);
        Assert.IsType<JsonObject>(lines[0]["result"]?["capabilities"]?["tools"]);
        Assert.Equal("lista", (string?)lines[1]["id"]);
        Assert.Equal("sin-puerta", (string?)lines[2]["result"]?["structuredContent"]?["codigo"]);
    }

    [Fact]
    public async Task Descubrimiento_y_consultas_modernas_validan_metadatos_por_peticion()
    {
        var lines = await Run("""
            {"jsonrpc":"2.0","id":1,"method":"server/discover","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientCapabilities":{}}}}
            {"jsonrpc":"2.0","id":2,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientCapabilities":{}}}}
            {"jsonrpc":"2.0","id":3,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2030-01-01","io.modelcontextprotocol/clientCapabilities":{}}}}
            {"jsonrpc":"2.0","id":4,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28"}}}
            {"jsonrpc":"2.0","id":5,"method":"tools/list"}
            {"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"estado","_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientCapabilities":{}}}}
            """);
        Assert.Equal(6, lines.Length);
        Assert.Equal("2026-07-28", (string?)lines[0]["result"]?["supportedVersions"]?[0]);
        Assert.Equal("complete", (string?)lines[1]["result"]?["resultType"]);
        Assert.Equal(-32022, (int?)lines[2]["error"]?["code"]);
        Assert.Equal("2030-01-01", (string?)lines[2]["error"]?["data"]?["requested"]);
        Assert.Equal(-32602, (int?)lines[3]["error"]?["code"]);
        Assert.Equal(-32602, (int?)lines[4]["error"]?["code"]);
        Assert.True((bool)lines[5]["result"]!["isError"]!);
    }

    [Fact]
    public void Una_herramienta_por_orden_con_tipos_y_banderas_segun_modo() => UiThread.Run(async () =>
    {
        using var h = new AgentCatalogTests.Harness();
        foreach (bool background in new[] { false, true })
        {
            var lines = await Run(Init + "\n" + List, background ? h.Dispatcher() : null);
            var tools = lines[1]["result"]!["tools"]!.AsArray();
            Assert.Equal(AgentCatalog.Orders.Select(o => o.Name.Replace('.', '_')), tools.Select(t => (string?)t?["name"]));
            foreach (var (order, tool) in AgentCatalog.Orders.Zip(tools))
            {
                Assert.Equal(order.Kind == AgentOrderKind.Query, (bool?)tool!["annotations"]?["readOnlyHint"]);
                var schema = tool["inputSchema"]!;
                var properties = schema["properties"]!.AsObject();
                var required = schema["required"]!.AsArray().Select(t => (string)t!).ToArray();
                Assert.False((bool)schema["additionalProperties"]!);
                Assert.Equal(order.Kind == AgentOrderKind.Edit, properties.ContainsKey("simular"));
                Assert.Equal(order.Kind != AgentOrderKind.Query, properties.ContainsKey("proyectoId"));
                Assert.Equal(background && order.Name is "proyecto.guardar" or "exportar" or "medios.quitar", properties.ContainsKey("confirmar"));
                foreach (var (key, property) in properties)
                {
                    Assert.NotNull(property?["type"]);
                    if (key is "simular" or "confirmar" or "proyectoId") continue;
                    string suffix = !required.Contains(key, StringComparer.Ordinal) ? "?" : (string?)property["type"] == "array" ? "[]" : "";
                    Assert.Contains("`" + key + suffix + "`", order.Arguments, StringComparison.Ordinal);
                }
            }
        }
    });

    [Fact]
    public void Un_mensaje_que_llena_el_buffer_no_espera_al_siguiente()
    {
        // La tubería solo da un bloque completo. Si se intenta leer más antes de devolver el
        // mensaje, esta prueba falla sin necesidad de bloquear un hilo a la espera de otro.
        using var stream = new OneBlockStream(System.Text.Encoding.UTF8.GetBytes(Ping.PadRight(1023) + "\n"));
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, false, 1024);
        Assert.Equal(Ping, AgentCli.ReadLines(reader).First()?.TrimEnd());
    }

    private sealed class OneBlockStream(byte[] message) : MemoryStream(message)
    {
        public override int Read(byte[] buffer, int offset, int count) => Position < Length
            ? base.Read(buffer, offset, count) : throw new InvalidOperationException("Esperó otro mensaje.");
    }

    [Fact]
    public async Task Errores_de_protocolo_y_lineas_excesivas_no_detienen_la_lectura()
    {
        var lines = await Run(string.Join("\r\n", Init, "{", "[]",
            """{"jsonrpc":"2.0","id":1,"method":"\udc00"}""",
            """{"jsonrpc":"2.0","method":"tools/list","id":null}""",
            """{"jsonrpc":"2.0","method":"tools/list","id":1.5}""",
            """{"jsonrpc":"2.0","method":"inexistente","id":"x"}""",
            """{"jsonrpc":"2.0","method":"tools/list","id":2,"params":[]}""",
            """{"jsonrpc":"2.0","method":"tools/call","id":3,"params":{"name":"estado","arguments":{"simular":1,"simular":true}}}""",
            Call(4, "orden_inexistente"), Call(5, "estado", "[]"),
            new string('ñ', 524289), new string('x', 3000000), Ping));
        Assert.Equal(new[] { -32700, -32600, -32700, -32600, -32600, -32601, -32602, -32700, -32602, -32602, -32600, -32600 },
            lines.Skip(1).SkipLast(1).Select(line => (int)line["error"]!["code"]!));
        Assert.Equal("eco", (string?)lines[^1]["id"]);
        Assert.Empty(lines[^1]["result"]!.AsObject());
    }

    [Fact]
    public void El_id_del_proyecto_protege_de_editar_otra_ventana_o_proyecto() => UiThread.Run(async () =>
    {
        using var h = new AgentCatalogTests.Harness(populated: true);
        AgentDispatcher dispatcher = h.Dispatcher();
        var state = await Run(Init + "\n" + Call(1, "estado"), dispatcher);
        string id = (string)state[1]["result"]!["structuredContent"]!["proyecto"]!["id"]!;
        Assert.Equal(h.Session.Project.Id, id);
        var arguments = new JsonObject { ["clip"] = "clip-a", ["t"] = 2, ["proyectoId"] = "otro" };
        string before = ProjectSerializer.Serialize(h.Session.Project);
        var rejected = await Run(Init + "\n" + Call(2, "clip_cortar", arguments.ToJsonString()), dispatcher);
        Assert.Equal("proyecto-cambiado", (string?)rejected[1]["result"]?["structuredContent"]?["codigo"]);
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
        arguments["proyectoId"] = id;
        var applied = await Run(Init + "\n" + Call(3, "clip_cortar", arguments.ToJsonString()), dispatcher);
        Assert.False((bool)applied[1]["result"]!["isError"]!);
        Assert.NotEqual(before, ProjectSerializer.Serialize(h.Session.Project));
    });

    [Fact]
    public void Banderas_fuera_de_arguments_se_rechazan_antes_de_editar() => UiThread.Run(async () =>
    {
        using var h = new AgentCatalogTests.Harness(populated: true);
        string before = ProjectSerializer.Serialize(h.Session.Project);
        var lines = await Run(string.Join('\n', Init,
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"clip_cortar","simular":true,"arguments":{"clip":"clip-a","t":2}}}""",
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","proyectoId":"otro","params":{"name":"clip_cortar","arguments":{"clip":"clip-a","t":2}}}"""),
            h.Dispatcher());
        Assert.Equal(3, lines.Length);
        Assert.All(lines.Skip(1), line => Assert.Equal(-32602, (int?)line["error"]?["code"]));
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
    });

    [Fact]
    public void Una_notificacion_o_simulacion_mal_formada_no_puede_aplicar_una_edicion() => UiThread.Run(async () =>
    {
        using var h = new AgentCatalogTests.Harness(populated: true);
        string before = ProjectSerializer.Serialize(h.Session.Project);
        var lines = await Run(string.Join('\n', Init,
            """{"jsonrpc":"2.0","method":"tools/call","params":{"name":"clip_cortar","arguments":{"clip":"clip-a","t":2}}}""",
            Call(1, "clip_cortar", """{"clip":"clip-a","t":2,"simular":"true"}"""),
            Call(2, "clip_cortar", """{"clip":"clip-a","t":2,"confirmar":true}"""),
            Call(3, "clip_cortar", """{"clip":"clip-a","t":2,"simular":null}""")), h.Dispatcher());
        Assert.Equal(4, lines.Length);
        Assert.All(lines.Skip(1), line => Assert.Equal("argumentos", (string?)line["result"]?["structuredContent"]?["codigo"]));
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
    });

    [Theory]
    [MemberData(nameof(AgentCatalogTests.EditCases), MemberType = typeof(AgentCatalogTests))]
    public void Cada_edicion_se_simula_aplica_deshace_y_rehace(string name, string json) => UiThread.Run(async () =>
    {
        using var h = new AgentCatalogTests.Harness(populated: true);
        string tool = name.Replace('.', '_');
        var simulated = JsonNode.Parse(json)!;
        simulated["simular"] = true;
        string before = ProjectSerializer.Serialize(h.Session.Project);
        var stream = string.Join('\n', Init, Call(1, tool, simulated.ToJsonString()), Call(2, tool, json),
            Call(3, "deshacer"), Call(4, "rehacer"), Call(5, "deshacer"));
        var lines = await Run(stream, h.Dispatcher());
        Assert.Equal(6, lines.Length);
        Assert.True((bool)lines[1]["result"]!["structuredContent"]!["simulado"]!);
        Assert.All(lines.Skip(1), line =>
        {
            var result = line["result"]!;
            Assert.False((bool)result["isError"]!, result.ToJsonString());
            Assert.Equal(result["structuredContent"]!.ToJsonString(), (string?)result["content"]?[0]?["text"]);
        });
        Assert.Equal(before, ProjectSerializer.Serialize(h.Session.Project));
    });

    [Fact]
    public async Task Acepta_ping_y_cancelacion_mientras_una_orden_espera()
    {
        using StringWriter output = new();
        using StringReader input = new(string.Join('\n', Init, Call(1, "estado"), Call(2, "secuencia"), Ping,
            """{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":2}}""",
            """{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":1}}"""));
        int count = 0;
        int code = await AgentMcp.RunAsync(input, output, async (_, ct) =>
        {
            count++;
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return new JsonObject();
        }, false).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(0, code);
        Assert.Equal(1, count);
        string[] lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal("eco", (string?)JsonNode.Parse(lines[1])?["id"]);
    }

    [Fact]
    public async Task Las_llamadas_canceladas_en_cola_no_ocupan_sitio()
    {
        static string Cancel(int id) => """{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":""" + id + "}}";
        // La 1 se queda corriendo; las 2 a 16 llenan la cola y se cancelan antes de que llegue la 17.
        string[] stream = [Init, .. Enumerable.Range(1, 16).Select(i => Call(i, "estado")), .. Enumerable.Range(2, 15).Select(Cancel), Call(17, "estado"), Cancel(1)];
        using StringWriter output = new();
        using StringReader input = new(string.Join('\n', stream));
        int count = 0;
        int code = await AgentMcp.RunAsync(input, output, async (_, ct) =>
        {
            if (Interlocked.Increment(ref count) == 1) await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return new JsonObject();
        }, false).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(0, code);
        Assert.Equal(2, count);
        string[] lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        JsonNode last = JsonNode.Parse(lines[1])!;
        Assert.Equal(17, (int)last["id"]!);
        Assert.Null(last["error"]);
    }
}

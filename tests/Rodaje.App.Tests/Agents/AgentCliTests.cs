using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using Rodaje.App.Services;
using Rodaje.App.Services.Agents;
using Rodaje.App.Services.Settings;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Model;

namespace Rodaje.App.Tests.Agents;

// Abren puertas reales en este proceso: una detrás de otra, para que «sin interruptor no hay tubería» no vea las ajenas.
[Collection("Puerta de agentes")]
public sealed class AgentCliTests : IDisposable
{
    private readonly ProcessIdentity _identity = new();

    public void Dispose() => _identity.Dispose();

    [Fact]
    public void Ejecuta_una_accion_y_una_consulta_y_conserva_el_error() => UiThread.Run(async () =>
    {
        using TempDirectory data = new();
        await using AgentGate gate = Open(data.Path);
        var created = await Run(data.Path, ["--cli", "proyecto.nuevo", "--args", """{"nombre":"corte ñandú"}"""], token: gate.Token);
        Assert.Equal(0, created.Code);
        Assert.Equal("corte ñandú", (string?)created.Lines[0]["resultado"]?["proyecto"]?["nombre"]);
        var state = await Run(data.Path, ["--cli", "estado"], token: gate.Token);
        Assert.Equal(0, state.Code);
        Assert.True((bool)state.Lines[0]["ok"]!);
        var failed = await Run(data.Path, ["--cli", "orden-inexistente"], token: gate.Token);
        AssertError(failed, 1, "orden-desconocida");
    });

    [Theory]
    [InlineData(false, false, 3, 0)]
    [InlineData(true, false, 2, 1)]
    [InlineData(true, true, 3, 1)]
    public void Lote_de_tres_ordenes_respeta_seguir(bool fail, bool keepGoing, int lines, int exit) => UiThread.Run(async () =>
    {
        using TempDirectory data = new();
        await using AgentGate gate = Open(data.Path);
        string middle = fail ? "desconocida" : "estado";
        string input = "\n{\"orden\":\"proyecto.nuevo\"}\n" + "{\"orden\":\"" + middle + "\"}\n{\"orden\":\"secuencia\"}\n";
        string[] args = keepGoing ? ["--cli", "--lote", "--seguir"] : ["--cli", "--lote"];
        var result = await Run(data.Path, args, input, gate.Token);
        Assert.Equal(exit, result.Code);
        Assert.Equal(lines, result.Lines.Length);
        if (fail)
        {
            Assert.Equal("orden-desconocida", (string?)result.Lines[1]["error"]?["codigo"]);
        }
    });

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{\"orden\":\"estado\",\"como\":\"x\"}")]
    [InlineData("{\"orden\":\"estado\",\"args\":[]}")]
    [InlineData("{\"orden\":\"estado\",\"simular\":\"si\"}")]
    [InlineData("{\"orden\":\"estado\",\"orden\":\"secuencia\"}")]
    public void Json_invalido_es_uso_y_seguir_permite_la_linea_siguiente(string invalid) => UiThread.Run(async () =>
    {
        using TempDirectory data = new();
        await using AgentGate gate = Open(data.Path);
        var result = await Run(data.Path, ["--cli", "--lote", "--seguir"], invalid + "\n{\"orden\":\"estado\"}", gate.Token);
        Assert.Equal(2, result.Code);
        Assert.Equal(2, result.Lines.Length);
        Assert.Equal("uso", (string?)result.Lines[0]["error"]?["codigo"]);
        Assert.True((bool)result.Lines[1]["ok"]!);
    });

    [Theory]
    [InlineData("--args", "{")]
    [InlineData("--args", "[]")]
    [InlineData("--instancia", "0")]
    [InlineData("--instancia", "no-pid")]
    [InlineData("--seguir", "")]
    [InlineData("--lote", "")]
    [InlineData("--instancias", "")]
    public async Task Mal_uso_se_detecta_antes_de_buscar_puerta(string option, string value)
    {
        using TempDirectory data = new();
        string[] args = value.Length == 0 ? ["--cli", "estado", option] : ["--cli", "estado", option, value];
        AssertError(await Run(data.Path, args), 2, "uso");
    }

    [Fact]
    public async Task Sin_puerta_lista_vacia_y_pid_muerto_ignorado()
    {
        using TempDirectory data = new();
        Directory.CreateDirectory(data.File("agentes"));
        await File.WriteAllTextAsync(data.File("agentes/puerta-2147483647.json"),
            """{"pid":2147483647,"apiVersion":1,"tuberia":"muerta","token":"secreto-muerto"}""");
        AssertError(await Run(data.Path, ["--cli", "estado"], token: "secreto-muerto"), 3, "sin-puerta");
        var list = await Run(data.Path, ["--cli", "--instancias"], token: "secreto-muerto");
        Assert.Equal(0, list.Code);
        Assert.Empty(list.Lines[0]["resultado"]!["instancias"]!.AsArray());
        AssertError(await Run(data.Path, ["--cli", "estado", "--instancia", "2147483647"]), 4, "elige-instancia");
    }

    [Fact]
    public async Task Un_archivo_que_apunta_a_otra_tuberia_se_ignora()
    {
        using TempDirectory data = new();
        string name = "otra-cosa-" + Guid.NewGuid().ToString("N");
        Advertise(data.Path, _identity.Id, name, "secreto");
        await using NamedPipeServerStream pipe = new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        using CancellationTokenSource stop = new();
        Task connected = pipe.WaitForConnectionAsync(stop.Token);
        Stopwatch clock = Stopwatch.StartNew();
        try
        {
            AssertError(await Run(data.Path, ["--cli", "estado"], token: "secreto").WaitAsync(TimeSpan.FromSeconds(2)), 3, "sin-puerta");
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2));
            Assert.False(connected.IsCompletedSuccessfully);
            Assert.False(pipe.IsConnected);
        }
        finally
        {
            await stop.CancelAsync();
            try { await connected; } catch (OperationCanceledException) { }
        }
    }

    [Fact]
    public async Task Una_puerta_que_no_saluda_agota_el_plazo_y_no_expone_el_token()
    {
        using TempDirectory data = new();
        Directory.CreateDirectory(data.File("agentes"));
        string pipeName = AgentGate.PipePrefix + "prueba-" + Guid.NewGuid().ToString("N");
        const string token = "secreto-del-servidor-mudo";
        Advertise(data.Path, _identity.Id, pipeName, token);
        await using NamedPipeServerStream pipe = new(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(20));
        Task connected = pipe.WaitForConnectionAsync(limit.Token);
        Task<(int Code, JsonNode[] Lines)> call = Run(data.Path, ["--cli", "estado"], token: token, connectTimeout: TimeSpan.FromSeconds(1));
        await connected;
        AssertError(await call.WaitAsync(limit.Token), 3, "sin-puerta");
    }

    [Fact]
    public void Confirmar_llega_a_la_puerta() => UiThread.Run(async () =>
    {
        using TempDirectory data = new();
        SynchronizationContext ui = SynchronizationContext.Current!;
        EditorSession session = new(new FakePlayback(), new FakeProber(), new FakeDialogs(), new SequentialIdGenerator());
        AgentOrder order = new("confirmacion", AgentOrderKind.Action, "Prueba confirmar", "")
        {
            Run = (ctx, _, _) => ctx.Confirmed ? Task.FromResult(new JsonObject { ["confirmado"] = true })
                : throw new AgentException(AgentErrorCodes.NeedsConfirmation, "Falta confirmar."),
        };
        await using AgentGate gate = AgentGate.Open(new AppSettings { AgentGate = true }, session, a => ui.Post(_ => a(), null), data.Path, orders: [order])!;
        AdvertiseGate(data.Path, gate);
        AssertError(await Run(data.Path, ["--cli", "confirmacion"], token: gate.Token), 1, "requiere-confirmacion");
        Assert.Equal(0, (await Run(data.Path, ["--cli", "confirmacion", "--confirmar"], token: gate.Token)).Code);
        Assert.Equal(0, (await Run(data.Path, ["--cli", "--lote"], """{"orden":"confirmacion","confirmar":true}""", gate.Token)).Code);
    });

    [Fact]
    public void Dos_puertas_exigen_elegir_y_las_dos_se_pueden_usar() => UiThread.Run(async () =>
    {
        using TempDirectory data = new();
        using TempDirectory other = new();
        await using AgentGate first = Open(data.Path);
        await using AgentGate second = Open(other.Path);
        // Las puertas de prueba viven en el mismo proceso. Otro proceso vivo da identidad al segundo anuncio.
        using ProcessIdentity identity = new();
        Advertise(data.Path, identity.Id, second.PipeName, second.Token);
        AssertError(await Run(data.Path, ["--cli", "estado"], token: first.Token), 4, "elige-instancia");
        var list = await Run(data.Path, ["--cli", "--instancias"], token: second.Token);
        Assert.Equal(2, list.Lines[0]["resultado"]!["instancias"]!.AsArray().Count);
        foreach (int pid in new[] { _identity.Id, identity.Id })
        {
            Assert.Equal(0, (await Run(data.Path, ["--cli", "estado", "--instancia", pid.ToString(CultureInfo.InvariantCulture)], token: second.Token)).Code);
        }
    });

    [Fact]
    public void El_token_no_sale_ni_cuando_la_orden_lo_devuelve_o_lo_cita_en_un_error() => UiThread.Run(async () =>
    {
        using TempDirectory data = new();
        await using AgentGate gate = Open(data.Path);
        var success = await Run(data.Path, ["--cli", "proyecto.nuevo", "--args", new JsonObject { ["nombre"] = gate.Token }.ToJsonString()], token: gate.Token);
        Assert.Equal(0, success.Code);
        AssertError(await Run(data.Path, ["--cli", gate.Token], token: gate.Token), 1, "orden-desconocida");
        AssertError(await Run(data.Path, ["--cli", "estado", "--args", gate.Token], token: gate.Token), 2, "uso");
        var list = await Run(data.Path, ["--cli", "--instancias"], token: gate.Token);
        Assert.Equal(0, list.Code);
    });

    [Fact]
    public void Simular_una_edicion_no_la_aplica() => UiThread.Run(async () =>
    {
        using TempDirectory data = new();
        await using AgentGate gate = Open(data.Path);
        var simulated = await Run(data.Path, ["--cli", "titulo.insertar", "--args", """{"texto":"hola","t":0,"duracion":2}""", "--simular"], token: gate.Token);
        Assert.Equal(0, simulated.Code);
        Assert.True((bool)simulated.Lines[0]["resultado"]!["simulado"]!);
        var state = await Run(data.Path, ["--cli", "estado"]);
        Assert.False((bool)state.Lines[0]["resultado"]!["puedeDeshacer"]!);
        AssertError(await Run(data.Path, ["--cli", "estado", "--simular"]), 1, "no-simulable");
    });

    [Fact]
    public void El_id_de_proyecto_llega_a_la_puerta_en_orden_y_lote() => UiThread.Run(async () =>
    {
        using TempDirectory data = new();
        await using AgentGate gate = Open(data.Path);
        var state = await Run(data.Path, ["--cli", "estado"]);
        string id = (string)state.Lines[0]["resultado"]!["proyecto"]!["id"]!;
        Assert.Equal(0, (await Run(data.Path, ["--cli", "secuencia", "--proyecto-id", id])).Code);
        AssertError(await Run(data.Path, ["--cli", "secuencia", "--proyecto-id", "otro"]), 1, "proyecto-cambiado");
        AssertError(await Run(data.Path, ["--cli", "--lote"], """{"orden":"proyecto.nuevo","proyectoId":"otro"}"""), 1, "proyecto-cambiado");
    });

    [Fact]
    public void Mcp_por_la_puerta_real_simula_edita_y_deshace_sin_exponer_el_token() => UiThread.Run(async () =>
    {
        using TempDirectory data = new();
        // Fuera de las carpetas autorizadas, pero en una temporal: si la autorización fallara, no quedaría nada en C:\.
        using TempDirectory outside = new();
        await using AgentGate gate = Open(data.Path);
        string stream = """
            {"jsonrpc":"2.0","id":"inicio","method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"prueba","version":"1"}}}
            {"jsonrpc":"2.0","method":"notifications/initialized"}
            {"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"proyecto_nuevo","arguments":{"nombre":"TOKEN"}}}
            {"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"titulo_insertar","arguments":{"texto":"áéñ","t":0,"duracion":2,"simular":true}}}
            {"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"estado"}}
            {"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"titulo_insertar","arguments":{"texto":"áéñ","t":0,"duracion":2}}}
            {"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"estado"}}
            {"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"deshacer"}}
            {"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"estado"}}
            {"jsonrpc":"2.0","id":8,"method":"tools/call","params":{"name":"proyecto_guardar","arguments":{"ruta":"FUERA"}}}
            """.Replace("TOKEN", gate.Token, StringComparison.Ordinal).Replace("FUERA", outside.Path.Replace('\\', '/') + "/ejemplo.rodaje", StringComparison.Ordinal);
        var result = await Run(data.Path, ["--mcp", "--instancia", _identity.Id.ToString(CultureInfo.InvariantCulture)], stream, gate.Token);
        Assert.Equal(0, result.Code);
        Assert.Equal(9, result.Lines.Length);
        Assert.Equal("inicio", (string?)result.Lines[0]["id"]);
        JsonNode Data(int id) => result.Lines[id]["result"]!["structuredContent"]!;
        Assert.Equal("[token oculto]", (string?)Data(1)["proyecto"]?["nombre"]);
        Assert.True((bool)Data(2)["simulado"]!);
        Assert.Equal(0, (double)Data(3)["secuencia"]!["duracion"]!);
        Assert.Single(Data(4)["creados"]!.AsArray());
        Assert.Equal(2, (double)Data(5)["secuencia"]!["duracion"]!);
        Assert.Equal(0, (double)Data(7)["secuencia"]!["duracion"]!);
        Assert.True((bool)result.Lines[8]["result"]!["isError"]!);
        Assert.Equal("fuera-de-carpeta", (string?)Data(8)["codigo"]);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Una_orden_sin_respuesta_o_con_corte_pierde_la_conexion_y_termina_el_lote(bool disconnect)
    {
        using TempDirectory data = new();
        await using TestServer server = new(data.Path, _identity.Id, disconnect ? "corte" : "silencio");
        Stopwatch clock = Stopwatch.StartNew();
        var result = await Run(data.Path, ["--cli", "--lote", "--seguir"],
            "{\"orden\":\"estado\"}\n{\"orden\":\"estado\"}", TestServer.Token).WaitAsync(TimeSpan.FromSeconds(4));
        AssertError(result, 3, "conexion-perdida");
        Assert.Contains("no se sabe si se aplicó", (string?)result.Lines[0]["error"]?["mensaje"], StringComparison.Ordinal);
        Assert.Equal(1, server.Orders);
        if (!disconnect) Assert.True(server.Pings > 0);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(4));
    }

    [Fact]
    public async Task Una_orden_larga_que_responde_al_ping_no_tiene_plazo_total()
    {
        using TempDirectory data = new();
        await using TestServer server = new(data.Path, _identity.Id, "vivo");
        Stopwatch clock = Stopwatch.StartNew();
        var result = await Run(data.Path, ["--cli", "estado"]).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, result.Code);
        Assert.True(clock.Elapsed > TimeSpan.FromSeconds(1));
        Assert.Equal(6, server.Pings);
    }

    [Fact]
    public async Task Una_orden_de_mas_de_un_mib_utf8_es_uso_antes_de_buscar_puerta()
    {
        using TempDirectory data = new();
        string arguments = "{\"nombre\":\"" + new string('ñ', 524288) + "\"}";
        Assert.True(arguments.Length < 1048576);
        AssertError(await Run(data.Path, ["--cli", "proyecto.nuevo", "--args", arguments]), 2, "uso");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Una_linea_grande_o_un_marco_grande_es_uso_y_seguir_continua(bool frameOnly) => UiThread.Run(async () =>
    {
        using TempDirectory data = new();
        await using AgentGate gate = Open(data.Path);
        string large = frameOnly
            ? new JsonObject { ["orden"] = "proyecto.nuevo", ["args"] = new JsonObject { ["nombre"] = new string('a', 1048500) } }.ToJsonString()
            : "{\"orden\":\"proyecto.nuevo\",\"args\":{\"nombre\":\"" + new string('ñ', 524288) + "\"}}";
        var result = await Run(data.Path, ["--cli", "--lote", "--seguir"], large + "\n{\"orden\":\"estado\"}");
        Assert.Equal(2, result.Code);
        Assert.Equal(2, result.Lines.Length);
        Assert.Equal("uso", (string?)result.Lines[0]["error"]?["codigo"]);
        Assert.True((bool)result.Lines[1]["ok"]!);
    });

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"ordenes\":{}}")]
    [InlineData("{\"ordenes\":[null]}")]
    [InlineData("{\"ordenes\":[{\"clase\":4,\"nombre\":\"estado\"}]}")]
    [InlineData("{\"ordenes\":[{\"clase\":\"consulta\"}]}")]
    public async Task Un_catalogo_inesperado_es_interno(string catalog)
    {
        using TempDirectory data = new();
        await using TestServer server = new(data.Path, _identity.Id, "catalogo", catalog);
        AssertError(await Run(data.Path, ["--cli", "estado"], token: TestServer.Token), 3, "interno");
        Assert.Equal(0, server.Orders);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Una_salida_cerrada_no_deja_escapar_excepciones(bool bothClosed)
    {
        using TempDirectory data = new();
        using StreamWriter output = new(new MemoryStream());
        output.Dispose();
        using StringWriter error = new();
        if (bothClosed) error.Dispose();
        Assert.Equal(3, await AgentCli.RunAsync(["--cli", "--instancias"], TextReader.Null, output, error, data.Path));
        Assert.Equal(3, await AgentCli.RunAsync(["--cli", "estado"], TextReader.Null, output, error, data.Path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Un_pid_de_otro_proceso_o_distinto_del_archivo_no_es_instancia(bool wrongFile)
    {
        using TempDirectory data = new();
        int pid = wrongFile ? _identity.Id : Environment.ProcessId;
        Advertise(data.Path, pid, AgentCli.PipePrefix + "vieja", "secreto", wrongFile ? int.MaxValue : pid);
        var result = await Run(data.Path, ["--cli", "--instancias"], token: "secreto");
        Assert.Equal(0, result.Code);
        Assert.Empty(result.Lines[0]["resultado"]!["instancias"]!.AsArray());
        AssertError(await Run(data.Path, ["--cli", "estado"]), 3, "sin-puerta");
    }

    [Fact]
    public async Task Un_archivo_de_puerta_anterior_al_proceso_no_es_instancia()
    {
        using TempDirectory data = new();
        Advertise(data.Path, _identity.Id, AgentCli.PipePrefix + "vieja", "secreto");
        File.SetLastWriteTimeUtc(Path.Combine(data.Path, "agentes", $"puerta-{_identity.Id}.json"), DateTime.UtcNow.AddDays(-1));

        var result = await Run(data.Path, ["--cli", "--instancias"], token: "secreto");

        Assert.Empty(result.Lines[0]["resultado"]!["instancias"]!.AsArray());
    }

    private AgentGate Open(string root)
    {
        SynchronizationContext ui = SynchronizationContext.Current!;
        EditorSession session = new(new FakePlayback(), new FakeProber(), new FakeDialogs(), new SequentialIdGenerator());
        AgentGate gate = AgentGate.Open(new AppSettings { AgentGate = true }, session, action => ui.Post(_ => action(), null), root)!;
        AdvertiseGate(root, gate);
        return gate;
    }

    private void AdvertiseGate(string root, AgentGate gate)
    {
        File.Delete(Path.Combine(root, "agentes", $"puerta-{Environment.ProcessId}.json"));
        Advertise(root, _identity.Id, gate.PipeName, gate.Token);
    }

    private static void Advertise(string root, int pid, string pipe, string token, int? filePid = null)
    {
        Directory.CreateDirectory(Path.Combine(root, "agentes"));
        JsonObject discovery = new() { ["pid"] = pid, ["apiVersion"] = 1, ["tuberia"] = pipe, ["token"] = token };
        File.WriteAllText(Path.Combine(root, "agentes", $"puerta-{filePid ?? pid}.json"), discovery.ToJsonString());
    }

    private static async Task<(int Code, JsonNode[] Lines)> Run(string root, string[] args, string input = "", string? token = null,
        TimeSpan? connectTimeout = null)
    {
        using StringWriter output = new(CultureInfo.InvariantCulture);
        using StringWriter error = new(CultureInfo.InvariantCulture);
        using StringReader reader = new(input);
        int code = await AgentCli.RunAsync(args, reader, output, error, root,
            pingInterval: TimeSpan.FromMilliseconds(250), silenceTimeout: TimeSpan.FromSeconds(1), connectTimeout: connectTimeout);
        if (token is not null)
        {
            Assert.DoesNotContain(token, output.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain(token, error.ToString(), StringComparison.Ordinal);
        }

        return (code, output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)!).ToArray());
    }

    private static void AssertError((int Code, JsonNode[] Lines) result, int exit, string code)
    {
        Assert.Equal(exit, result.Code);
        JsonNode line = Assert.Single(result.Lines);
        Assert.False((bool)line["ok"]!);
        Assert.Equal(code, (string?)line["error"]?["codigo"]);
    }

    private sealed class TestServer : IAsyncDisposable
    {
        public const string Token = "secreto-del-servidor";
        private readonly NamedPipeServerStream _pipe;
        private readonly CancellationTokenSource _stop = new(TimeSpan.FromSeconds(10));
        private readonly Task _run;

        public TestServer(string root, int pid, string mode, string catalog = "{\"ordenes\":[{\"nombre\":\"estado\",\"clase\":\"consulta\"}]}")
        {
            string name = AgentCli.PipePrefix + Guid.NewGuid().ToString("N");
            _pipe = new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            Advertise(root, pid, name, Token);
            _run = Serve(mode, catalog);
        }

        public int Orders { get; private set; }
        public int Pings { get; private set; }

        private async Task Serve(string mode, string catalog)
        {
            try
            {
                await _pipe.WaitForConnectionAsync(_stop.Token);
                Assert.Equal("hello", (string?)(await Read())["type"]);
                await Send(JsonNode.Parse("""{"type":"welcome","protocol":1,"module":{"id":"prueba","version":"1","name":"Prueba","functions":[]}}""")!.AsObject());
                JsonObject auth = await Read();
                Assert.Equal("autenticar", (string?)auth["function"]);
                Assert.Equal(Token, (string?)auth["parameters"]?["token"]);
                await Send(Result((long)auth["id"]!, new JsonObject()));
                JsonObject list = await Read();
                Assert.Equal("ordenes", (string?)list["function"]);
                await Send(Result((long)list["id"]!, JsonNode.Parse(catalog)));
                long orderId = 0;
                while (true)
                {
                    JsonObject message = await Read();
                    switch ((string?)message["type"])
                    {
                        case "shutdown": return;
                        case "invoke":
                            Orders++;
                            orderId = (long)message["id"]!;
                            if (mode == "corte") return;
                            break;
                        case "ping":
                            Pings++;
                            if (mode == "vivo")
                            {
                                await Send(new JsonObject { ["type"] = "pong", ["id"] = (long)message["id"]! });
                                if (Pings == 6) await Send(Result(orderId, new JsonObject()));
                            }
                            break;
                    }
                }
            }
            catch (IOException) { }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            finally { _pipe.Dispose(); }
        }

        private static JsonObject Result(long id, JsonNode? value) => new() { ["type"] = "result", ["id"] = id, ["value"] = value };

        private async Task<JsonObject> Read()
        {
            byte[] header = new byte[4];
            await _pipe.ReadExactlyAsync(header, _stop.Token);
            int length = BinaryPrimitives.ReadInt32LittleEndian(header);
            Assert.InRange(length, 1, 1048576);
            byte[] body = new byte[length];
            await _pipe.ReadExactlyAsync(body, _stop.Token);
            return JsonNode.Parse(body)!.AsObject();
        }

        private async Task Send(JsonObject message)
        {
            byte[] body = Encoding.UTF8.GetBytes(message.ToJsonString());
            byte[] frame = new byte[body.Length + 4];
            BinaryPrimitives.WriteInt32LittleEndian(frame, body.Length);
            body.CopyTo(frame, 4);
            await _pipe.WriteAsync(frame, _stop.Token);
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            await _run;
            _stop.Dispose();
        }
    }

    private sealed class ProcessIdentity : IDisposable
    {
        private readonly TempDirectory _folder = new();
        private readonly Process _process;

        public ProcessIdentity()
        {
            // Un proceso real llamado Rodaje: no se relaja la validación de producción para testhost.
            string executable = _folder.File("Rodaje.exe");
            File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), executable);
            _process = Process.Start(new ProcessStartInfo(executable, "/d /q")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            })!;
            Assert.Equal("Rodaje", _process.ProcessName);
        }

        public int Id => _process.Id;

        public void Dispose()
        {
            _process.StandardInput.Close();
            if (!_process.WaitForExit(5000))
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit();
            }
            _process.Dispose();
            _folder.Dispose();
        }
    }
}

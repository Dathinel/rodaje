using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text.Json.Nodes;
using Rodaje.App.Services;
using Rodaje.App.Services.Agents;
using Rodaje.App.Services.Settings;
using Rodaje.App.Tests.Support;
using Rodaje.Core.Model;

namespace Rodaje.App.Tests.Agents;

public sealed class AgentCliTests
{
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
        Directory.CreateDirectory(data.File("agentes"));
        JsonObject discovery = new() { ["pid"] = Environment.ProcessId, ["apiVersion"] = 1, ["tuberia"] = "otra-cosa", ["token"] = "secreto" };
        await File.WriteAllTextAsync(data.File($"agentes/puerta-{Environment.ProcessId}.json"), discovery.ToJsonString());
        using StringWriter output = new();
        using StringWriter error = new();

        int code = await AgentCli.RunAsync(["--cli", "estado"], TextReader.Null, output, error, data.Path);

        Assert.Equal(3, code);
        Assert.DoesNotContain("secreto", output.ToString() + error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Una_puerta_que_no_saluda_agota_el_plazo_y_no_expone_el_token()
    {
        using TempDirectory data = new();
        Directory.CreateDirectory(data.File("agentes"));
        string pipeName = AgentGate.PipePrefix + "prueba-" + Guid.NewGuid().ToString("N");
        const string token = "secreto-del-servidor-mudo";
        JsonObject discovery = new() { ["pid"] = Environment.ProcessId, ["apiVersion"] = 1, ["tuberia"] = pipeName, ["token"] = token };
        await File.WriteAllTextAsync(data.File($"agentes/puerta-{Environment.ProcessId}.json"), discovery.ToJsonString());
        await using NamedPipeServerStream pipe = new(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(20));
        Task connected = pipe.WaitForConnectionAsync(limit.Token);
        Task<(int Code, JsonNode[] Lines)> call = Run(data.Path, ["--cli", "estado"], token: token);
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
        using Process identity = Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -Command \"[Console]::ReadLine()\"")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
        })!;
        try
        {
            JsonObject discovery = new() { ["pid"] = identity.Id, ["apiVersion"] = 1, ["tuberia"] = second.PipeName, ["token"] = second.Token };
            await File.WriteAllTextAsync(data.File($"agentes/puerta-{identity.Id}.json"), discovery.ToJsonString());
            AssertError(await Run(data.Path, ["--cli", "estado"], token: first.Token), 4, "elige-instancia");
            var list = await Run(data.Path, ["--cli", "--instancias"], token: second.Token);
            Assert.Equal(2, list.Lines[0]["resultado"]!["instancias"]!.AsArray().Count);
            foreach (int pid in new[] { Environment.ProcessId, identity.Id })
            {
                Assert.Equal(0, (await Run(data.Path, ["--cli", "estado", "--instancia", pid.ToString(CultureInfo.InvariantCulture)], token: second.Token)).Code);
            }
        }
        finally
        {
            identity.StandardInput.Close();
            if (!identity.WaitForExit(5000))
            {
                identity.Kill(entireProcessTree: true);
                await identity.WaitForExitAsync();
            }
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

    private static AgentGate Open(string root)
    {
        SynchronizationContext ui = SynchronizationContext.Current!;
        EditorSession session = new(new FakePlayback(), new FakeProber(), new FakeDialogs(), new SequentialIdGenerator());
        return AgentGate.Open(new AppSettings { AgentGate = true }, session, action => ui.Post(_ => action(), null), root)!;
    }

    private static async Task<(int Code, JsonNode[] Lines)> Run(string root, string[] args, string input = "", string? token = null)
    {
        using StringWriter output = new(CultureInfo.InvariantCulture);
        using StringWriter error = new(CultureInfo.InvariantCulture);
        using StringReader reader = new(input);
        int code = await AgentCli.RunAsync(args, reader, output, error, root);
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
}

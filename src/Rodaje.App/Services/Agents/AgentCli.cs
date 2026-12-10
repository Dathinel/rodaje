using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rodaje.Modules.Protocol;

namespace Rodaje.App.Services.Agents;

/// <summary>Cliente de la puerta: no inicializa la interfaz ni el motor.</summary>
internal static class AgentCli
{
    internal const string PipePrefix = "Rodaje.Agentes.";

    public static async Task<int> RunAsync(string[] args, TextReader input, TextWriter output, TextWriter error, string? dataRoot = null,
        TimeSpan? pingInterval = null, TimeSpan? silenceTimeout = null, TimeSpan? connectTimeout = null,
        Action<Options>? background = null)
    {
        List<Instance> instances = [];
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                return Fail(2, "uso", "--cli no disponible en este sistema.");
            }

            Options options = Parse(args);
            if (!options.Batch && !options.List)
            {
                CheckSize(options.Order!.ToJsonString());
            }
            if (options.InBackground)
            {
                if (background is null) return InternalFailure(output, error);
                background(options);
                return 0;
            }
            instances = Discover(dataRoot ?? AppDataPaths.Root);
            if (options.List)
            {
                JsonArray list = [];
                foreach (Instance instance in instances)
                {
                    list.Add((JsonNode)new JsonObject { ["pid"] = instance.Pid, ["apiVersion"] = instance.ApiVersion });
                }

                Write(new JsonObject { ["ok"] = true, ["resultado"] = new JsonObject { ["instancias"] = list } });
                return 0;
            }

            Instance? selected = options.Pid is { } pid ? instances.Find(i => i.Pid == pid) : instances.FirstOrDefault();
            if ((options.Pid is not null && selected is null) || (options.Pid is null && instances.Count > 1))
            {
                return Fail(4, "elige-instancia", "Elige un pid de --instancias con --instancia.");
            }

            if (selected is null)
            {
                return Fail(3, "sin-puerta", "No hay ningún Rodaje con la puerta activa.");
            }

            await using NamedPipeClientStream pipe = new(".", selected.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            using CancellationTokenSource connect = new(connectTimeout ?? TimeSpan.FromSeconds(10));
            await pipe.ConnectAsync(connect.Token).ConfigureAwait(false);
            await using ModuleClient client = await ModuleClient.ConnectAsync(pipe, cancellationToken: connect.Token).ConfigureAwait(false);
            await client.InvokeAsync("autenticar", Element(new JsonObject { ["token"] = selected.Token }))
                .WaitAsync(connect.Token).ConfigureAwait(false);
            ModuleResult catalog = await client.InvokeAsync("ordenes").WaitAsync(connect.Token).ConfigureAwait(false);
            HashSet<string> queries = new(StringComparer.Ordinal);
            if (catalog.Value is not { ValueKind: JsonValueKind.Object } value ||
                !value.TryGetProperty("ordenes", out JsonElement orders) || orders.ValueKind != JsonValueKind.Array)
            {
                throw new ClientException();
            }

            foreach (JsonElement order in orders.EnumerateArray())
            {
                if (order.ValueKind != JsonValueKind.Object ||
                    !order.TryGetProperty("clase", out JsonElement kind) || kind.ValueKind != JsonValueKind.String ||
                    !order.TryGetProperty("nombre", out JsonElement name) || name.ValueKind != JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(name.GetString()))
                {
                    throw new ClientException();
                }

                if (kind.GetString() == "consulta")
                {
                    queries.Add(name.GetString()!);
                }
            }

            return await RunOrdersAsync(options, input, Execute, Fail).ConfigureAwait(false);

            async Task<int> Execute(JsonObject order)
            {
                string name = order["orden"]!.GetValue<string>();
                bool query = queries.Contains(name);
                // Consultar no admite banderas; simular una consulta sigue siendo un error del contrato.
                if (query && order["simular"]?.GetValue<bool>() == true)
                {
                    return Fail(1, "no-simulable", "Solo se pueden simular órdenes de edición.");
                }

                JsonObject parameters = Parameters(order, query);
                string function = query ? "consultar" : "ejecutar";
                if (client.Completion.IsCompleted)
                {
                    return Fail(3, "sin-puerta", "La puerta se cerró antes de enviar la orden.");
                }

                ModuleResult result;
                try
                {
                    Task<ModuleResult> call = client.InvokeAsync(function, Element(parameters));
                    try
                    {
                        result = await AwaitResponse(client, call, pingInterval ?? TimeSpan.FromSeconds(5),
                            silenceTimeout ?? TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                    }
                    catch (ModuleCallException)
                    {
                        throw;
                    }
                    catch
                    {
                        // Cerrar también desbloquea una escritura o una llamada que sigue pendiente.
                        pipe.Dispose();
                        try { await call.ConfigureAwait(false); } catch (Exception) { }
                        throw;
                    }
                }
                catch (ModuleCallException ex)
                {
                    return Fail(1, ex.Code, ex.Message);
                }
                catch (Exception ex) when (ex is IOException or ModuleException or OperationCanceledException or TimeoutException)
                {
                    return Fail(3, "conexion-perdida", "Se perdió la conexión con Rodaje; no se sabe si se aplicó la orden. Consulta estado antes de repetirla.");
                }

                Write(new JsonObject { ["ok"] = true, ["resultado"] = result.Value is { } response ? JsonNode.Parse(response.GetRawText()) : new JsonObject() });
                return 0;
            }
        }
        catch (Exception ex) when (ex is JsonException or UsageException)
        {
            return Fail(2, "uso", (ex is UsageException { Message: var why } ? why + " " : "") + "Uso: --cli <orden> [--args <objeto JSON>] [--simular] [--confirmar] [--instancia <pid>], --cli --lote [--seguir] [--instancia <pid>], o --cli --instancias; sin Rodaje abierto, añade --proyecto <archivo.rodaje> o --carpeta <dir>.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ModuleException or OperationCanceledException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            // Ni los mensajes de transporte ni las rutas de descubrimiento deben revelar el token.
            return Fail(3, "sin-puerta", "No se pudo comunicar con la puerta de Rodaje.");
        }
        catch (Exception)
        {
            return InternalFailure(output, error);
        }

        int Fail(int code, string name, string message)
        {
            try
            {
                Write(new JsonObject { ["ok"] = false, ["error"] = new JsonObject { ["codigo"] = name, ["mensaje"] = message } });
                error.WriteLine(Redact(message));
                return code;
            }
            catch (Exception)
            {
                return InternalFailure(output, error);
            }
        }

        string Redact(string text)
        {
            foreach (Instance instance in instances)
            {
                text = text.Replace(instance.Token, "[token oculto]", StringComparison.Ordinal);
            }

            return text;
        }

        void Write(JsonObject value)
        {
            try
            {
                output.WriteLine(Redact(value.ToJsonString()));
                output.Flush();
            }
            catch (Exception)
            {
                throw new ClientException();
            }
        }
    }

    internal static async Task<int> RunOrdersAsync(Options options, TextReader input, Func<JsonObject, Task<int>> execute,
        Func<int, string, string, int> fail)
    {
        if (!options.Batch) return await Execute(options.Order!).ConfigureAwait(false);
        int exit = 0;
        while (await input.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            int code;
            try { code = await Execute(ParseOrder(line)).ConfigureAwait(false); }
            catch (Exception ex) when (ex is JsonException or UsageException)
            {
                code = fail(2, "uso", "La línea del lote no es una orden JSON válida." + (ex is UsageException { Message: var why } ? " " + why : ""));
            }
            exit = Math.Max(exit, code);
            if (code == 3 || (code != 0 && !options.Continue)) break;
        }
        return exit;

        async Task<int> Execute(JsonObject order)
        {
            try { return await execute(order).ConfigureAwait(false); }
            catch (UsageException) { return fail(2, "uso", "La orden supera 1 MiB."); }
        }
    }

    private static JsonObject Parameters(JsonObject order, bool query)
    {
        JsonObject parameters = new() { [query ? "que" : "orden"] = order["orden"]!.DeepClone(), ["args"] = order["args"]?.DeepClone() ?? new JsonObject() };
        if (!query)
        {
            parameters["simular"] = order["simular"]?.DeepClone();
            parameters["confirmar"] = order["confirmar"]?.DeepClone();
        }
        // También en el proceso local se reserva el mismo marco que en la puerta.
        CheckSize(new JsonObject { ["type"] = "invoke", ["id"] = long.MaxValue,
            ["function"] = query ? "consultar" : "ejecutar", ["parameters"] = parameters.DeepClone() }.ToJsonString());
        return parameters;
    }

    internal static async Task<int> ExecuteLocalAsync(AgentDispatcher dispatcher, JsonObject order, TextWriter output, TextWriter error)
    {
        string name = order["orden"]!.GetValue<string>();
        bool query = dispatcher.Orders.Any(o => o.Name == name && o.Kind == AgentOrderKind.Query);
        JsonObject parameters = Parameters(order, query);
        try
        {
            JsonObject result = await dispatcher.ExecuteAsync(name, Element(parameters["args"]!.AsObject()),
                order["simular"]?.GetValue<bool>() == true, order["confirmar"]?.GetValue<bool>() == true).ConfigureAwait(false);
            output.WriteLine(new JsonObject { ["ok"] = true, ["resultado"] = result }.ToJsonString());
            output.Flush();
            return 0;
        }
        catch (AgentException ex) { return Failure(output, error, 1, ex.Code, ex.Message); }
    }

    internal static int Failure(TextWriter output, TextWriter error, int code, string name, string message)
    {
        output.WriteLine(new JsonObject { ["ok"] = false, ["error"] = new JsonObject { ["codigo"] = name, ["mensaje"] = message } }.ToJsonString());
        output.Flush();
        error.WriteLine(message);
        return code;
    }

    internal static int InternalFailure(TextWriter output, TextWriter error)
    {
        const string message = "Fallo inesperado del cliente --cli.";
        try
        {
            output.WriteLine("{\"ok\":false,\"error\":{\"codigo\":\"interno\",\"mensaje\":\"" + message + "\"}}");
            output.Flush();
        }
        catch (Exception) { }
        try { error.WriteLine(message); } catch (Exception) { }
        return 3;
    }

    private static async Task<ModuleResult> AwaitResponse(ModuleClient client, Task<ModuleResult> call, TimeSpan interval, TimeSpan timeout)
    {
        using CancellationTokenSource stop = new();
        List<Task> pings = [];
        long received = client.ReceivedMessages;
        long lastResponse = Stopwatch.GetTimestamp();
        try
        {
            while (!call.IsCompleted)
            {
                TimeSpan remaining = timeout - Stopwatch.GetElapsedTime(lastResponse);
                Task tick = Task.Delay(remaining <= TimeSpan.Zero ? TimeSpan.Zero : remaining < interval ? remaining : interval, stop.Token);
                await Task.WhenAny(call, client.Completion, tick).ConfigureAwait(false);
                if (call.IsCompleted) break;
                if (client.Completion.IsCompleted)
                {
                    // Al cortarse, el cliente termina la llamada: con su respuesta si llegó antes del corte, o con el fallo.
                    return await call.ConfigureAwait(false);
                }

                if (client.ReceivedMessages != received)
                {
                    received = client.ReceivedMessages;
                    lastResponse = Stopwatch.GetTimestamp();
                }
                else if (Stopwatch.GetElapsedTime(lastResponse) >= timeout)
                {
                    throw new TimeoutException();
                }

                try
                {
                    foreach (Task ping in pings.Where(p => p.IsCompleted)) await ping.ConfigureAwait(false);
                }
                catch (ModuleException)
                {
                    continue; // La respuesta pudo llegar justo antes del corte: lo decide la vuelta siguiente.
                }

                pings.RemoveAll(p => p.IsCompleted);
                pings.Add(client.PingAsync(stop.Token));
            }

            return await call.ConfigureAwait(false);
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            try { await Task.WhenAll(pings).ConfigureAwait(false); } catch (Exception) { }
        }
    }

    private static void CheckSize(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) > ProtocolVersion.MaxFrameBytes) throw new UsageException();
    }

    private static JsonElement Element(JsonObject value)
    {
        using JsonDocument document = JsonDocument.Parse(value.ToJsonString());
        return document.RootElement.Clone();
    }

    private static Options Parse(string[] args)
    {
        bool cli = false, batch = false, list = false, keepGoing = false;
        int? pid = null;
        string? project = null;
        List<string> folders = [];
        JsonObject order = new();
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg.StartsWith("--", StringComparison.Ordinal) && !seen.Add(arg) && !arg.Equals("--carpeta", StringComparison.OrdinalIgnoreCase))
            {
                throw new UsageException($"La opción «{arg}» está repetida.");
            }

            switch (arg.ToLowerInvariant())
            {
                case "--cli": cli = true; break;
                case "--lote": batch = true; break;
                case "--instancias": list = true; break;
                case "--seguir": keepGoing = true; break;
                case "--simular": order["simular"] = true; break;
                case "--confirmar": order["confirmar"] = true; break;
                case "--proyecto":
                case "--carpeta":
                    if (++i == args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith('-')) throw new UsageException($"Falta la ruta de {arg}.");
                    string path;
                    try { path = Path.GetFullPath(args[i]); }
                    catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { throw new UsageException($"La ruta de {arg} no es válida."); }
                    if (arg.Equals("--proyecto", StringComparison.OrdinalIgnoreCase)) project = path;
                    else
                    {
                        if (!Directory.Exists(path)) throw new UsageException("No existe la carpeta de --carpeta.");
                        folders.Add(path);
                    }
                    break;
                case "--args":
                    if (++i == args.Length) throw new UsageException("Falta el objeto JSON de --args.");
                    CheckSize(args[i]);
                    // El texto de --args no se repite en el mensaje: puede llevar rutas.
                    JsonNode? parsed;
                    try { parsed = JsonNode.Parse(args[i]); }
                    catch (JsonException) { parsed = null; }
                    if (parsed is not JsonObject arguments)
                    {
                        throw new UsageException("--args no es un objeto JSON válido; si el shell se come las comillas, manda la orden por --lote.");
                    }

                    order["args"] = arguments;
                    break;
                case "--instancia":
                    if (++i == args.Length || !int.TryParse(args[i], NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value <= 0)
                    {
                        throw new UsageException("--instancia pide el número de proceso de un Rodaje abierto.");
                    }

                    pid = value;
                    break;
                default:
                    if (arg.StartsWith('-') || string.IsNullOrWhiteSpace(arg) || order.ContainsKey("orden"))
                    {
                        throw new UsageException(arg.StartsWith('-') ? $"Opción desconocida «{arg}»." : "Solo se admite una orden por llamada; para varias, --lote.");
                    }

                    order["orden"] = arg;
                    break;
            }
        }

        if (!cli || (list && (batch || keepGoing || pid is not null || order.Count != 0)) ||
            (batch && order.Count != 0) || (!batch && keepGoing) || (!batch && !list && !order.ContainsKey("orden")))
        {
            throw new UsageException(!cli || batch || list || keepGoing ? "Esas opciones no van juntas." : "Falta la orden.");
        }

        if ((project is not null || folders.Count > 0) && (pid is not null || list)) throw new UsageException("--proyecto y --carpeta trabajan sin Rodaje abierto: no van con --instancia ni --instancias.");
        return new(batch, list, keepGoing, pid, order, project, folders);
    }

    private static JsonObject ParseOrder(string text)
    {
        CheckSize(text);
        using JsonDocument document = JsonDocument.Parse(text);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new UsageException();
        }

        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            bool valid = property.Name switch
            {
                "orden" => property.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(property.Value.GetString()),
                "args" => property.Value.ValueKind == JsonValueKind.Object,
                "simular" or "confirmar" => property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                _ => false,
            };
            if (!valid || !seen.Add(property.Name))
            {
                throw new UsageException($"El campo «{property.Name}» no se admite, está repetido o no tiene el tipo esperado.");
            }
        }

        return seen.Contains("orden") ? JsonNode.Parse(text)!.AsObject() : throw new UsageException("Falta el campo «orden».");
    }

    private static List<Instance> Discover(string root)
    {
        string folder = Path.Combine(root, "agentes");
        List<Instance> instances = [];
        if (!Directory.Exists(folder))
        {
            return instances;
        }

        foreach (string path in Directory.EnumerateFiles(folder, "puerta-*.json"))
        {
            try
            {
                using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using JsonDocument document = JsonDocument.Parse(file);
                JsonElement data = document.RootElement;
                int pid = data.GetProperty("pid").GetInt32();
                if (pid <= 0 || !int.TryParse(Path.GetFileNameWithoutExtension(path).AsSpan("puerta-".Length),
                    NumberStyles.None, CultureInfo.InvariantCulture, out int filePid) || filePid != pid)
                {
                    continue;
                }

                using Process process = Process.GetProcessById(pid);
                // Un archivo anterior al proceso es de otro Rodaje que murió sin borrarlo y cuyo pid se reutilizó.
                if (!process.HasExited && File.GetLastWriteTimeUtc(path) >= process.StartTime.ToUniversalTime().AddSeconds(-2) &&
                    string.Equals(process.ProcessName, "Rodaje", StringComparison.OrdinalIgnoreCase) &&
                    data.GetProperty("tuberia").GetString() is { Length: > 0 } pipe &&
                    pipe.StartsWith(PipePrefix, StringComparison.Ordinal) &&
                    data.GetProperty("token").GetString() is { Length: > 0 } token)
                {
                    instances.Add(new(pid, data.GetProperty("apiVersion").GetInt32(), pipe, token));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException or FormatException or System.ComponentModel.Win32Exception)
            {
                // Una puerta cerrándose, incompleta o de un proceso muerto no es una instancia disponible.
            }
        }

        return instances.OrderBy(i => i.Pid).ToList();
    }

    private sealed record Instance(int Pid, int ApiVersion, string Pipe, string Token);
    internal sealed record Options(bool Batch, bool List, bool Continue, int? Pid, JsonObject? Order, string? Project, IReadOnlyList<string> Folders)
    {
        public bool InBackground => Project is not null || Folders.Count > 0;
    }
    internal sealed record BackgroundRun(Options Options, TextReader Input, TextWriter Output, TextWriter Error);
    private sealed class UsageException(string message = "") : Exception(message);
    private sealed class ClientException : Exception;
}

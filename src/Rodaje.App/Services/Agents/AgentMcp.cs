using System.Text.Json;
using System.Text.Json.Nodes;

namespace Rodaje.App.Services.Agents;

/// <summary>MCP por stdio, sin servidor de red. La única entrada al editor es la misma que en --cli.</summary>
internal sealed partial class AgentMcp(TextWriter output, Func<JsonObject, CancellationToken, Task<JsonObject>> invoke, bool background)
{
    private const string ModernVersion = "2026-07-28";
    private const string LegacyVersion = "2025-11-25";
    private const string Prefix = "io.modelcontextprotocol/";
    private const string Instructions = "Consulta estado y secuencia para obtener los ids. Usa segundos. Prueba cada edición con simular antes de aplicarla. Para exportar sin bloquear usa esperar=false, luego trabajo_estado. Pide permiso antes de borrar o sobrescribir.";
    private readonly Lock _sync = new();
    private readonly Dictionary<string, PendingCall> _pending = new(StringComparer.Ordinal);
    private readonly LinkedList<PendingCall> _queue = new();
    private Task _last = Task.CompletedTask;
    private bool _initialized;
    private bool _draining;

    private sealed class PendingCall(string key, JsonNode id, bool modern, AgentOrder order, JsonObject arguments)
    {
        public string Key { get; } = key;
        public JsonNode Id { get; } = id;
        public bool Modern { get; } = modern;
        public AgentOrder Order { get; } = order;
        public JsonObject Arguments { get; } = arguments;
        public CancellationTokenSource Stop { get; } = new();
        public LinkedListNode<PendingCall>? Node { get; set; }
    }

    public static async Task<int> RunAsync(TextReader input, TextWriter output, Func<JsonObject, CancellationToken, Task<JsonObject>> invoke, bool background)
    {
        var server = new AgentMcp(output, invoke, background);
        try
        {
            foreach (string? line in AgentCli.ReadLines(input))
            {
                if (line is null) server.Error(null, -32600, "El mensaje supera 1 MiB.");
                else if (!string.IsNullOrWhiteSpace(line)) server.Receive(line);
            }
        }
        finally
        {
            await server._last.ConfigureAwait(false);
        }
        return 0;
    }

    private void Receive(string line)
    {
        try
        {
            Handle(JsonNode.Parse(line, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            // JsonNode decodifica los textos al acceder a ellos. Un sustituto UTF-16 suelto
            // puede fallar al leer method o id, aunque Parse haya aceptado la sintaxis.
            Error(null, -32700, "JSON inválido o con campos repetidos.");
        }
    }

    private void Handle(JsonNode? value)
    {
        if (value is not JsonObject request || Text(request["jsonrpc"]) != "2.0" ||
            Text(request["method"]) is not { Length: > 0 } method)
        {
            Error(null, -32600, "Petición JSON-RPC inválida.");
            return;
        }

        if (!request.TryGetPropertyValue("id", out JsonNode? id))
        {
            // Una notificación no recibe respuesta y nunca puede cambiar el proyecto.
            if (method == "notifications/cancelled" && request["params"] is JsonObject note && note["requestId"] is { } cancelled)
            {
                lock (_sync)
                {
                    if (_pending.Remove(cancelled.ToJsonString(), out var call))
                    {
                        call.Stop.Cancel();
                        if (call.Node is { } node)
                        {
                            _queue.Remove(node);
                            call.Node = null;
                            call.Stop.Dispose();
                        }
                    }
                }
            }
            return;
        }

        if (id is not JsonValue key || !(key.TryGetValue<string>(out _) || key.TryGetValue<long>(out _)))
        {
            Error(null, -32600, "El id debe ser un número entero o un texto.");
            return;
        }

        if (request.ContainsKey("params") && request["params"] is not JsonObject)
        {
            Error(id, -32602, "Los parámetros deben ser un objeto.");
            return;
        }

        JsonObject parameters = request["params"]?.AsObject() ?? [];
        JsonObject? meta = parameters["_meta"] as JsonObject;
        bool modern = meta?.ContainsKey(Prefix + "protocolVersion") == true;
        if (modern)
        {
            if (Text(meta![Prefix + "protocolVersion"]) is not { } version || meta[Prefix + "clientCapabilities"] is not JsonObject)
            {
                Error(id, -32602, "Faltan la versión y las capacidades del cliente en _meta.");
                return;
            }
            if (version != ModernVersion)
            {
                Error(id, -32022, "Versión MCP no admitida.", new JsonObject { ["supported"] = Versions(), ["requested"] = version });
                return;
            }
        }
        else if (method == "initialize")
        {
            if (Text(parameters["protocolVersion"]) is not { Length: > 0 } requested)
            {
                Error(id, -32602, "Falta protocolVersion.");
                return;
            }

            _initialized = true;
            var handshake = Capabilities();
            handshake["protocolVersion"] = requested is "2024-11-05" or "2025-03-26" or "2025-06-18" ? requested : LegacyVersion;
            handshake["serverInfo"] = Info();
            Result(id, handshake, false);
            return;
        }
        else if ((!_initialized && method != "ping") || method == "server/discover")
        {
            Error(id, -32602, "Faltan los metadatos MCP o el saludo initialize.");
            return;
        }

        switch (method)
        {
            case "server/discover":
                var discovery = Capabilities();
                discovery["supportedVersions"] = Versions();
                Result(id, discovery, true);
                break;
            case "ping":
                Result(id, new JsonObject(), modern);
                break;
            case "tools/list":
                if (parameters["cursor"] is not null) Error(id, -32602, "El catálogo solo tiene una página.");
                else Result(id, ListTools(), modern);
                break;
            case "tools/call":
                // Una bandera como «simular» al lado de arguments no puede pasar inadvertida.
                if (request.Any(p => p.Key is not ("jsonrpc" or "method" or "params" or "id")) ||
                    parameters.Any(p => p.Key is not ("name" or "arguments" or "_meta")))
                {
                    Error(id, -32602, "Coloca todos los argumentos de la herramienta dentro de params.arguments.");
                    return;
                }

                string? name = Text(parameters["name"]);
                AgentOrder? order = AgentCatalog.Orders.FirstOrDefault(o => ToolName(o) == name);
                if (order is null || (parameters.ContainsKey("arguments") && parameters["arguments"] is not JsonObject))
                {
                    Error(id, -32602, "Herramienta desconocida o argumentos inválidos. Consulta tools/list.");
                    return;
                }

                parameters.Remove("arguments", out JsonNode? arguments);
                Queue(id, modern, order, arguments?.AsObject() ?? []);
                break;
            default:
                Error(id, -32601, "Método no disponible.");
                break;
        }
    }

    // Solo se ejecuta una orden a la vez. Seguimos leyendo cancelaciones y ping durante las
    // exportaciones, y limitamos los mensajes pendientes de un cliente que no espere respuesta.
    private void Queue(JsonNode id, bool modern, AgentOrder order, JsonObject arguments)
    {
        string key = id.ToJsonString();
        lock (_sync)
        {
            if (_pending.Count >= 16 || _pending.ContainsKey(key))
            {
                Error(id, -32600, "Hay demasiadas llamadas pendientes o el id ya está en uso.");
                return;
            }

            var call = new PendingCall(key, id, modern, order, arguments);
            _pending.Add(key, call);
            call.Node = _queue.AddLast(call);
            if (!_draining)
            {
                _draining = true;
                _last = DrainAsync();
            }
        }
    }

    private async Task DrainAsync()
    {
        while (true)
        {
            PendingCall call;
            lock (_sync)
            {
                if (_queue.First is not { } node)
                {
                    _draining = false;
                    return;
                }
                call = node.Value;
                _queue.RemoveFirst();
                call.Node = null;
            }
            try
            {
                JsonObject? result;
                try
                {
                    result = await CallAsync(call.Order, call.Arguments, call.Stop.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // El mensaje de una excepción de transporte puede incluir datos privados.
                    result = null;
                }

                lock (_sync)
                {
                    // Antes de responder: el cliente puede reutilizar el id en cuanto lea la respuesta.
                    Forget();
                    if (!call.Stop.IsCancellationRequested)
                    {
                        if (result is null) Error(call.Id, -32603, "Fallo interno. Consulta estado antes de repetir la orden.");
                        else Result(call.Id, result, call.Modern);
                    }
                }
            }
            finally
            {
                lock (_sync) Forget();
                call.Stop.Dispose();
            }

            // Solo la entrada propia: con el id ya libre, otra llamada pudo ocuparlo.
            void Forget()
            {
                if (_pending.TryGetValue(call.Key, out var current) && current == call) _pending.Remove(call.Key);
            }
        }
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private static JsonArray Versions() => new(ModernVersion, LegacyVersion, "2025-06-18", "2025-03-26", "2024-11-05");
    private static JsonObject Info() => new() { ["name"] = "rodaje", ["version"] = typeof(AgentMcp).Assembly.GetName().Version?.ToString(3) ?? "1.0.0" };
    private static JsonObject Capabilities() => new() { ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() }, ["instructions"] = Instructions };

    private void Result(JsonNode id, JsonObject result, bool modern)
    {
        if (modern)
        {
            result["resultType"] = "complete";
            result["_meta"] = new JsonObject { [Prefix + "serverInfo"] = Info() };
        }
        Write(id, "result", result);
    }

    private void Error(JsonNode? id, int code, string message, JsonObject? data = null)
    {
        var error = new JsonObject { ["code"] = code, ["message"] = message };
        if (data is not null) error["data"] = data;
        Write(id, "error", error);
    }

    private void Write(JsonNode? id, string field, JsonObject value)
    {
        var message = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), [field] = value };
        lock (_sync)
        {
            output.WriteLine(message.ToJsonString());
            output.Flush();
        }
    }
}

using System.Text.Json.Nodes;

namespace Rodaje.App.Services.Agents;

internal sealed partial class AgentMcp
{
    // Algunos clientes de IA solo admiten letras, cifras, guiones y guiones bajos.
    private static string ToolName(AgentOrder order) => order.Name.Replace('.', '_');

    private static bool MayConfirm(AgentOrder order) => order.Name is "proyecto.guardar" or "medios.quitar" or "exportar";

    private JsonObject ListTools()
    {
        JsonArray tools = [];
        foreach (AgentOrder order in AgentCatalog.Orders)
        {
            JsonObject properties = [];
            JsonArray required = [];
            foreach (string field in Fields(order.Name))
            {
                string key = field.TrimEnd('?');
                if (key == field) required.Add((JsonNode?)JsonValue.Create(key));
                properties[key] = Property(key);
            }

            if (order.Kind != AgentOrderKind.Query)
            {
                properties["proyectoId"] = new JsonObject { ["type"] = "string", ["description"] = "Id de proyecto devuelto por estado. Rechaza el cambio si ahora hay otro proyecto abierto." };
            }
            if (order.Kind == AgentOrderKind.Edit)
            {
                properties["simular"] = new JsonObject { ["type"] = "boolean", ["description"] = "Prueba la edición sobre una copia, sin modificar el proyecto." };
            }
            if (background && MayConfirm(order))
            {
                properties["confirmar"] = new JsonObject { ["type"] = "boolean", ["description"] = "Solo con permiso explícito de la persona para quitar el medio o sobrescribir ese archivo." };
            }

            tools.Add((JsonNode)new JsonObject
            {
                ["name"] = ToolName(order),
                ["description"] = order.Arguments == "—" ? order.Summary : $"{order.Summary} {order.Arguments}.",
                ["inputSchema"] = new JsonObject
                {
                    ["type"] = "object", ["properties"] = properties, ["required"] = required, ["additionalProperties"] = false,
                },
                ["annotations"] = new JsonObject { ["readOnlyHint"] = order.Kind == AgentOrderKind.Query, ["openWorldHint"] = false },
            });
        }
        return new JsonObject { ["tools"] = tools };
    }

    // No se deducen tipos ni obligatoriedad de la descripción en español del catálogo.
    private static string[] Fields(string order) => order switch
    {
        "estado" or "secuencia" or "ordenes" or "efectos" or "trabajos" or "deshacer" or "rehacer" => [],
        "proyecto.nuevo" => ["nombre?"],
        "proyecto.abrir" => ["ruta"],
        "proyecto.guardar" => ["ruta?"],
        "medios.importar" => ["rutas"],
        "medios.quitar" => ["medio"],
        "clip.anadir" => ["medio", "entrada?", "salida?"],
        "clip.cortar" => ["clip", "t"],
        "clip.recortar" => ["clip", "inicio?", "fin?"],
        "clip.mover" => ["clip", "t", "pista?"],
        "clip.borrar" => ["clips", "ripple"],
        "transicion.poner" => ["clip", "duracion?", "tipo?"],
        "efecto.anadir" => ["clip", "efecto"],
        "efecto.parametro" => ["clip", "efecto", "parametro", "valor", "t?"],
        "titulo.insertar" => ["texto", "t", "duracion", "estilo?"],
        "exportar" => ["ruta", "codec?", "ancho?", "alto?", "entrada?", "salida?", "esperar?"],
        "trabajo.estado" or "trabajo.cancelar" => ["id"],
        _ => throw new InvalidOperationException($"Falta el esquema MCP de {order}."),
    };

    private static JsonObject Property(string key) => key switch
    {
        "ruta" => new() { ["type"] = "string", ["description"] = "Ruta absoluta dentro de una carpeta autorizada." },
        "rutas" => new() { ["type"] = "array", ["items"] = Property("ruta"), ["minItems"] = 1 },
        "clips" => new() { ["type"] = "array", ["items"] = Property("clip"), ["minItems"] = 1, ["uniqueItems"] = true },
        "t" or "inicio" or "fin" or "entrada" or "salida" or "duracion" =>
            new() { ["type"] = "number", ["minimum"] = 0, ["description"] = "Tiempo en segundos." },
        "ancho" or "alto" => new() { ["type"] = "integer", ["minimum"] = 16, ["maximum"] = 16384, ["multipleOf"] = 2 },
        "ripple" or "esperar" => new() { ["type"] = "boolean" },
        "estilo" => new() { ["type"] = "object" },
        "valor" => new() { ["type"] = "number" },
        "codec" => new() { ["type"] = "string", ["enum"] = new JsonArray("h264", "hevc", "av1", "vp9", "prores", "dnxhr", "cineform") },
        _ => new() { ["type"] = "string" },
    };

    private async Task<JsonObject> CallAsync(AgentOrder order, JsonObject arguments, CancellationToken token)
    {
        JsonObject reply;
        bool failed = false;
        try
        {
            // Las banderas viajan fuera de args en la API. Nunca convertir un «simular» mal
            // formado en false: ejecutaría una edición real por error.
            JsonObject command = new() { ["orden"] = order.Name };
            if (arguments.Remove("proyectoId", out JsonNode? project))
            {
                if (order.Kind == AgentOrderKind.Query || string.IsNullOrWhiteSpace(Text(project)))
                    throw new AgentException(AgentErrorCodes.Arguments, "«proyectoId» debe ser el id del proyecto para una acción o edición.");
                command["proyectoId"] = project;
            }
            Flag("simular", order.Kind == AgentOrderKind.Edit);
            Flag("confirmar", background && MayConfirm(order));
            command["args"] = arguments;
            reply = await invoke(command, token).ConfigureAwait(false);

            void Flag(string key, bool allowed)
            {
                if (!arguments.Remove(key, out JsonNode? value)) return;
                if (!allowed || value is not JsonValue flag || !flag.TryGetValue(out bool enabled))
                {
                    throw new AgentException(AgentErrorCodes.Arguments, $"«{key}» no se admite aquí o no es booleano.");
                }
                command[key] = enabled;
            }
        }
        catch (AgentException ex)
        {
            failed = true;
            reply = new JsonObject { ["codigo"] = ex.Code, ["mensaje"] = ex.Message };
        }
        catch (AgentCli.UsageException)
        {
            failed = true;
            reply = new JsonObject { ["codigo"] = "uso", ["mensaje"] = "La orden supera 1 MiB." };
        }

        return new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = reply.ToJsonString() }),
            ["structuredContent"] = reply,
            ["isError"] = failed,
        };
    }
}

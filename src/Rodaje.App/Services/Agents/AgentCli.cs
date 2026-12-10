using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rodaje.Modules.Protocol;

namespace Rodaje.App.Services.Agents;

/// <summary>Cliente de la puerta: no inicializa la interfaz ni el motor.</summary>
internal static class AgentCli
{
    public static async Task<int> RunAsync(string[] args, TextReader input, TextWriter output, TextWriter error, string? dataRoot = null)
    {
        List<Instance> instances = [];
        try
        {
            Options options = Parse(args);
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
            using CancellationTokenSource connect = new(TimeSpan.FromSeconds(10));
            await pipe.ConnectAsync(connect.Token).ConfigureAwait(false);
            await using ModuleClient client = await ModuleClient.ConnectAsync(pipe, cancellationToken: connect.Token).ConfigureAwait(false);
            await client.InvokeAsync("autenticar", Element(new JsonObject { ["token"] = selected.Token }))
                .WaitAsync(connect.Token).ConfigureAwait(false);
            ModuleResult catalog = await client.InvokeAsync("ordenes").WaitAsync(connect.Token).ConfigureAwait(false);
            HashSet<string> queries = new(StringComparer.Ordinal);
            foreach (JsonElement order in catalog.Value!.Value.GetProperty("ordenes").EnumerateArray())
            {
                if (order.GetProperty("clase").GetString() == "consulta")
                {
                    queries.Add(order.GetProperty("nombre").GetString()!);
                }
            }

            if (!options.Batch)
            {
                return await Execute(options.Order!).ConfigureAwait(false);
            }

            int exit = 0;
            while (await input.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                int code;
                try
                {
                    code = await Execute(ParseOrder(line)).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is JsonException or UsageException)
                {
                    code = Fail(2, "uso", "La línea del lote no es una orden JSON válida.");
                }

                exit = Math.Max(exit, code);
                if (code != 0 && !options.Continue)
                {
                    break;
                }
            }

            return exit;

            async Task<int> Execute(JsonObject order)
            {
                string name = order["orden"]!.GetValue<string>();
                bool query = queries.Contains(name);
                // Consultar no admite banderas; simular una consulta sigue siendo un error del contrato.
                if (query && order["simular"]?.GetValue<bool>() == true)
                {
                    return Fail(1, "no-simulable", "Solo se pueden simular órdenes de edición.");
                }

                JsonObject parameters = new() { [query ? "que" : "orden"] = name, ["args"] = order["args"]?.DeepClone() ?? new JsonObject() };
                if (!query)
                {
                    parameters["simular"] = order["simular"]?.DeepClone();
                    parameters["confirmar"] = order["confirmar"]?.DeepClone();
                }

                try
                {
                    ModuleResult result = await client.InvokeAsync(query ? "consultar" : "ejecutar", Element(parameters)).ConfigureAwait(false);
                    Write(new JsonObject { ["ok"] = true, ["resultado"] = result.Value is { } value ? JsonNode.Parse(value.GetRawText()) : new JsonObject() });
                    return 0;
                }
                catch (ModuleCallException ex)
                {
                    return Fail(1, ex.Code, ex.Message);
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or UsageException)
        {
            return Fail(2, "uso", "Uso: --cli <orden> [--args <objeto JSON>] [--simular] [--confirmar] [--instancia <pid>], --cli --lote [--seguir] [--instancia <pid>], o --cli --instancias.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ModuleException or OperationCanceledException or TimeoutException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
        {
            // Ni los mensajes de transporte ni las rutas de descubrimiento deben revelar el token.
            return Fail(3, "sin-puerta", "No se pudo comunicar con la puerta de Rodaje.");
        }

        int Fail(int code, string name, string message)
        {
            Write(new JsonObject { ["ok"] = false, ["error"] = new JsonObject { ["codigo"] = name, ["mensaje"] = message } });
            error.WriteLine(Redact(message));
            return code;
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
            output.WriteLine(Redact(value.ToJsonString()));
            output.Flush();
        }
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
        JsonObject order = new();
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg.StartsWith("--", StringComparison.Ordinal) && !seen.Add(arg))
            {
                throw new UsageException();
            }

            switch (arg.ToLowerInvariant())
            {
                case "--cli": cli = true; break;
                case "--lote": batch = true; break;
                case "--instancias": list = true; break;
                case "--seguir": keepGoing = true; break;
                case "--simular": order["simular"] = true; break;
                case "--confirmar": order["confirmar"] = true; break;
                case "--args":
                    if (++i == args.Length || JsonNode.Parse(args[i]) is not JsonObject arguments)
                    {
                        throw new UsageException();
                    }

                    order["args"] = arguments;
                    break;
                case "--instancia":
                    if (++i == args.Length || !int.TryParse(args[i], NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value <= 0)
                    {
                        throw new UsageException();
                    }

                    pid = value;
                    break;
                default:
                    if (arg.StartsWith('-') || string.IsNullOrWhiteSpace(arg) || order.ContainsKey("orden"))
                    {
                        throw new UsageException();
                    }

                    order["orden"] = arg;
                    break;
            }
        }

        if (!cli || (list && (batch || keepGoing || pid is not null || order.Count != 0)) ||
            (batch && order.Count != 0) || (!batch && keepGoing) || (!batch && !list && !order.ContainsKey("orden")))
        {
            throw new UsageException();
        }

        return new(batch, list, keepGoing, pid, order);
    }

    private static JsonObject ParseOrder(string text)
    {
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
                throw new UsageException();
            }
        }

        return seen.Contains("orden") ? JsonNode.Parse(text)!.AsObject() : throw new UsageException();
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
                if (pid <= 0)
                {
                    continue;
                }

                using Process process = Process.GetProcessById(pid);
                if (!process.HasExited && data.GetProperty("tuberia").GetString() is { Length: > 0 } pipe &&
                    pipe.StartsWith(AgentGate.PipePrefix, StringComparison.Ordinal) &&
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
    private sealed record Options(bool Batch, bool List, bool Continue, int? Pid, JsonObject? Order);
    private sealed class UsageException : Exception;
}

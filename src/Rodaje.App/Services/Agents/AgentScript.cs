using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Rodaje.App.Services.Agents;

internal sealed record AgentScriptStep(int Number, string Order, string Code, string Message)
{
    public bool Passed => Code == "ok";

    public override string ToString() => $"{Number}\t{OneLine(Order)}\t{Code}\t{OneLine(Message)}";

    private static string OneLine(string value) => value.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
}

internal sealed record AgentScriptReport(IReadOnlyList<AgentScriptStep> Steps, int ExitCode);

/// <summary>El JSONL de docs/api-agentes.md, sin dependencia de la interfaz ni del catálogo concreto.</summary>
internal sealed class AgentScript(AgentDispatcher dispatcher, string mediaFolder, string outputFolder)
{
    public async Task<AgentScriptReport> RunAsync(TextReader reader, Action<AgentScriptStep>? onStep = null, CancellationToken cancellationToken = default)
    {
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        var steps = new List<AgentScriptStep>();
        int exitCode = 0;
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#'))
            {
                continue;
            }

            string order = "(línea)";
            string code = "ok";
            string message = "";
            try
            {
                JsonObject step = JsonNode.Parse(line) as JsonObject ?? throw Invalid("Cada línea debe ser un objeto JSON.");
                foreach (string key in step.Select(p => p.Key))
                {
                    if (key is not ("orden" or "args" or "como" or "falla" or "espera" or "simular" or "confirmar"))
                    {
                        throw Invalid($"Campo desconocido: {key}.");
                    }
                }

                if (step.ContainsKey("orden"))
                {
                    order = Text(step["orden"], "orden");
                    string? alias = step.ContainsKey("como") ? Text(step["como"], "como") : null;
                    if (alias is "MEDIOS" or "SALIDA" || alias?.StartsWith('$') == true)
                    {
                        throw Invalid("El alias no puede ser MEDIOS, SALIDA ni empezar por $.");
                    }

                    string? expected = step.ContainsKey("falla") ? Text(step["falla"], "falla") : null;
                    JsonNode args = step["args"]?.DeepClone() ?? new JsonObject();
                    args = Substitute(args, aliases)!;
                    bool simulate = Flag(step, "simular");
                    if (simulate && alias is not null)
                    {
                        throw Invalid("«como» no vale con «simular»: una simulación no crea nada.");
                    }

                    bool confirm = Flag(step, "confirmar");
                    JsonObject? response = null;
                    string? actual = null;
                    try
                    {
                        using JsonDocument document = JsonDocument.Parse(args.ToJsonString());
                        response = await dispatcher.ExecuteAsync(order, document.RootElement, simulate, confirm, cancellationToken: cancellationToken).ConfigureAwait(false);
                    }
                    catch (AgentException ex) when (ex.Code != AgentErrorCodes.Internal)
                    {
                        actual = ex.Code;
                        message = ex.Message;
                    }

                    if (actual != expected)
                    {
                        throw new AgentException(actual ?? AgentErrorCodes.NotPossible, $"Se esperaba {expected ?? "ok"}; llegó {actual ?? "ok"}. {message}");
                    }

                    if (expected is not null)
                    {
                        message = $"Fallo esperado: {expected}. {message}";
                    }
                    else if (alias is not null)
                    {
                        JsonNode? first = (response?["creados"] as JsonArray)?.FirstOrDefault()
                            ?? (response?["medios"] as JsonArray)?.FirstOrDefault()?["id"];
                        aliases[alias] = Text(first, "primer id devuelto para «" + alias + "»");
                    }
                }
                else if (step.Count != 1 || !step.ContainsKey("espera"))
                {
                    throw Invalid("Falta orden o espera.");
                }
                else
                {
                    order = "espera";
                }

                if (step.ContainsKey("espera"))
                {
                    await CheckAsync(step["espera"] as JsonObject ?? throw Invalid("espera debe ser un objeto."), cancellationToken).ConfigureAwait(false);
                }
            }
            catch (JsonException ex)
            {
                code = AgentErrorCodes.Arguments;
                message = ex.Message;
            }
            catch (AgentException ex)
            {
                code = ex.Code;
                message = ex.Message;
                if (code == AgentErrorCodes.Internal)
                {
                    exitCode = 2;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException && ex is not OperationCanceledException)
            {
                code = AgentErrorCodes.Internal;
                message = ex.Message;
                exitCode = 2;
            }

            var result = new AgentScriptStep(steps.Count + 1, order, code, message);
            steps.Add(result);
            onStep?.Invoke(result);
            if (!result.Passed && exitCode == 0)
            {
                exitCode = 1;
            }
        }

        return new AgentScriptReport(steps, exitCode);
    }

    private JsonNode? Substitute(JsonNode? node, Dictionary<string, string> aliases)
    {
        if (node is JsonObject obj)
        {
            foreach (string key in obj.Select(p => p.Key).ToArray())
            {
                obj[key] = Substitute(obj[key]?.DeepClone(), aliases);
            }
        }
        else if (node is JsonArray array)
        {
            for (int i = 0; i < array.Count; i++)
            {
                array[i] = Substitute(array[i]?.DeepClone(), aliases);
            }
        }
        else if (node is JsonValue value && value.TryGetValue(out string? text) && text.StartsWith('$'))
        {
            foreach ((string variable, string folder) in new[] { ("$MEDIOS", mediaFolder), ("$SALIDA", outputFolder) })
            {
                if (text == variable || text.StartsWith(variable + "/", StringComparison.Ordinal) || text.StartsWith(variable + "\\", StringComparison.Ordinal))
                {
                    return JsonValue.Create(folder + text[variable.Length..]);
                }
            }

            // Solo «$nombre» es un alias; «$5 de descuento» es texto.
            if (text.Length > 1 && text.Skip(1).All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
            {
                return JsonValue.Create(aliases.TryGetValue(text[1..], out string? id) ? id : throw Invalid($"No existe el alias «{text}»."));
            }
        }

        return node;
    }

    private async Task CheckAsync(JsonObject expected, CancellationToken cancellationToken)
    {
        JsonObject sequence = await dispatcher.ExecuteAsync("secuencia", cancellationToken: cancellationToken).ConfigureAwait(false);
        JsonArray tracks = sequence["pistas"]!.AsArray();
        JsonNode?[] clips = [.. tracks.SelectMany(t => t!["clips"]!.AsArray())];
        foreach ((string key, JsonNode? value) in expected)
        {
            if (value is not JsonValue number || !number.TryGetValue(out double wanted) || !double.IsFinite(wanted) || wanted < 0)
            {
                throw Invalid($"espera.{key} debe ser un número no negativo.");
            }

            double actual;
            double tolerance = 0;
            switch (key)
            {
                case "clips": actual = clips.Length; break;
                case "pistas": actual = tracks.Count; break;
                case "transiciones": actual = tracks.Sum(t => t!["transiciones"]!.AsArray().Count); break;
                case "efectos": actual = clips.Sum(c => c!["efectos"]!.AsArray().Count); break;
                case "duracion":
                    JsonObject state = await dispatcher.ExecuteAsync("estado", cancellationToken: cancellationToken).ConfigureAwait(false);
                    actual = state["secuencia"]!["duracion"]!.GetValue<double>();
                    tolerance = 0.5 / state["secuencia"]!["fps"]!.GetValue<double>() + 1e-9;
                    break;
                default: throw Invalid($"No existe espera.{key}.");
            }

            if (Math.Abs(actual - wanted) > tolerance)
            {
                throw new AgentException(AgentErrorCodes.NotPossible, string.Create(CultureInfo.InvariantCulture, $"espera.{key}: se esperaba {wanted}; llegó {actual}."));
            }
        }
    }

    /// <summary>Normaliza definiciones y referencias; conserva rutas, tipos y el resto de los valores.</summary>
    public static JsonObject NormalizeIds(JsonObject sequence)
    {
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        JsonObject copy = (JsonObject)sequence.DeepClone();
        Visit(copy);
        return copy;

        void Visit(JsonNode? node)
        {
            if (node is JsonObject obj)
            {
                foreach ((string key, JsonNode? value) in obj.ToArray())
                {
                    if (key is "id" or "medio" or "desde" or "hasta" && value is JsonValue scalar && scalar.TryGetValue(out string? id) && id.Length > 0)
                    {
                        if (!ids.TryGetValue(id, out string? normalized))
                        {
                            int dash = id.IndexOf('-', StringComparison.Ordinal);
                            string kind = dash > 0 ? id[..dash] : "id";
                            int count = counts.GetValueOrDefault(kind) + 1;
                            counts[kind] = count;
                            normalized = kind + "-" + count.ToString(CultureInfo.InvariantCulture);
                            ids[id] = normalized;
                        }

                        obj[key] = normalized;
                    }
                    else
                    {
                        Visit(value);
                    }
                }
            }
            else if (node is JsonArray array)
            {
                foreach (JsonNode? child in array)
                {
                    Visit(child);
                }
            }
        }
    }

    private static string Text(JsonNode? node, string field) => node is JsonValue value && value.TryGetValue(out string? text) && !string.IsNullOrWhiteSpace(text)
        ? text : throw Invalid($"{field} debe ser un texto no vacío.");

    private static bool Flag(JsonObject step, string field) => !step.ContainsKey(field) ? false
        : step[field] is JsonValue value && value.TryGetValue(out bool flag) ? flag : throw Invalid($"{field} debe ser booleano.");

    private static AgentException Invalid(string message) => new(AgentErrorCodes.Arguments, message);
}
